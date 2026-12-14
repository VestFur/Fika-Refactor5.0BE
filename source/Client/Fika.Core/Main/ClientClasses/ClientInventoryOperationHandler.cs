using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Comfort.Common;
using EFT;
using EFT.Communications;
using EFT.Interactive;
using EFT.InventoryLogic;
using EFT.InventoryLogic.Operations;
using Fika.Core.Main.Components;
using Fika.Core.Main.Utils;

namespace Fika.Core.Main.ClientClasses;

public sealed class ClientInventoryOperationHandler : IDisposable
{
	public ClientInventoryController InventoryController;

	public EFT.InventoryLogic.Operations.AbstractOperation Operation;

	public Callback Callback;

	public IResult OperationResult;

	public ClientInventoryController.ServerOperationStatus ServerStatus;

	public Callback ExecuteResultDelegate;

	public Callback HandleResultDelegate;

	public Action<ClientInventoryController.ServerOperationStatus> ServerStatusDelegate;

	private bool _awaitingInventoryResync;

	private bool _inventoryResyncApplied;

	private Inventory _pendingAuthoritativeInventory;

	private uint _generation;

	private bool _active;

	private bool _receivedServerStatus;

	private bool _completed;

	private bool _awaitingLocalCompletion;

	private const int LocalCompletionGraceMs = 1500;

	private long _localCompletionDeadlineMs;

	private const int MaxBookkeepingLines = 40;

	private static int _bookkeepingLines;

	private static int _bookkeepingSuppressed;

	public ushort CallbackId { get; private set; }

	internal bool IsActive => _active;

	internal bool ReceivedServerStatus => _receivedServerStatus;

	internal void FailWithoutServerStatus(string reason)
	{
		FailLocally(reason);
	}

	public void Set(ClientInventoryController inventoryController, EFT.InventoryLogic.Operations.AbstractOperation operation, Callback callback)
	{
		InventoryController = inventoryController;
		Operation = operation;
		Callback = callback;
		CallbackId = operation.Id;
		_active = true;
		_receivedServerStatus = false;
		_completed = false;
		_awaitingLocalCompletion = false;
		uint generation = ++_generation;
		ExecuteResultDelegate = (Action<IResult>)((IResult result) =>
		{
			ExecuteResult(generation, result);
		});
		HandleResultDelegate = (Action<IResult>)((IResult result) =>
		{
			HandleResult(generation, result);
		});
		ServerStatusDelegate = (ClientInventoryController.ServerOperationStatus status) =>
		{
			ReceiveStatusFromServer(generation, status);
		};
	}

	public static ClientInventoryOperationHandler CreateInstance()
	{
		return new ClientInventoryOperationHandler();
	}

	private ClientInventoryOperationHandler()
	{
	}

	private void ReceiveStatusFromServer(uint generation, ClientInventoryController.ServerOperationStatus serverStatus)
	{
		if (!_active || generation != _generation)
		{
			return;
		}
		if (_receivedServerStatus)
		{
			EOperationStatus status = ServerStatus.Status;
			bool flag = (uint)(status - 2) <= 1u;
			if (flag || (serverStatus.Status == EOperationStatus.Started && ServerStatus.Status == EOperationStatus.Started))
			{
				return;
			}
		}
		_receivedServerStatus = true;
		ServerStatus = serverStatus;
		switch (serverStatus.Status)
		{
		case EOperationStatus.Started:
			try
			{
				Operation.ExecuteWithoutDispose(ExecuteResultDelegate);
				break;
			}
			catch (Exception ex)
			{
				FikaGlobals.LogError($"{InventoryController?.ID} - Client operation threw during local execution: {Operation?.Id} - {Operation}\r\nError: {ex}", "ReceiveStatusFromServer");
				FailLocally(ex.Message);
				break;
			}
		case EOperationStatus.Succeeded:
		{
			TransferExfiltrationPaymentOperation transferExfiltrationPaymentOperation2 = Operation.TryCast<TransferExfiltrationPaymentOperation>();
			if ((object)transferExfiltrationPaymentOperation2 != null)
			{
				ConfirmCarExtractPayment(transferExfiltrationPaymentOperation2);
			}
			if (QuestOperations.TryDescribe(Operation, out var detail2))
			{
				FikaGlobals.LogInfo($"[QuestOp] host applied {Operation.GetIl2CppType().Name} ({detail2})", "ReceiveStatusFromServer");
			}
			InventoryController?.SyncInventoryToProfile();
			if (InventoryController != null)
			{
				ReportRelayedOperationBookkeeping(InventoryController.ApplyRelayedOperationBookkeeping(Operation));
			}
			HandleResultDelegate.Invoke(SuccessfulResult.New);
			break;
		}
		case EOperationStatus.Failed:
		{
			FikaGlobals.LogError($"{InventoryController.ID} - Client operation rejected by server: {Operation.Id} - {LogSafe.Ref(Operation)}\r\nReason: {serverStatus.Error}", "ReceiveStatusFromServer");
			TransferExfiltrationPaymentOperation transferExfiltrationPaymentOperation = Operation.TryCast<TransferExfiltrationPaymentOperation>();
			if ((object)transferExfiltrationPaymentOperation != null)
			{
				string text = transferExfiltrationPaymentOperation._result?.PointName;
				FikaGlobals.LogError($"[CarExtract] the host rejected the payment for '{text}' (operation {Operation.Id}): {serverStatus.Error}", "ReceiveStatusFromServer");
				FikaNotifications.DisplayMessageNotification("[CarExtract] The host rejected the payment for '" + text + "': " + serverStatus.Error, ENotificationDurationType.Default, ENotificationIconType.Alert);
			}
			if (QuestOperations.TryDescribe(Operation, out var detail))
			{
				FikaGlobals.LogError($"[QuestOp] host rejected {Operation.GetIl2CppType().Name} ({detail}): {serverStatus.Error}", "ReceiveStatusFromServer");
			}
			ServerStatus = serverStatus;
			_awaitingInventoryResync = true;
			if (Operation.Status.InProgress())
			{
				Operation.TryCast<IServerDependentOperation>()?.Terminate();
			}
			if (_pendingAuthoritativeInventory != null)
			{
				Inventory pendingAuthoritativeInventory = _pendingAuthoritativeInventory;
				_pendingAuthoritativeInventory = null;
				ApplyAuthoritativeInventory(pendingAuthoritativeInventory);
			}
			break;
		}
		default:
			FikaGlobals.LogError("ReceiveStatusFromServer: Status was missing?", "ReceiveStatusFromServer");
			break;
		}
	}

	private void ConfirmCarExtractPayment(TransferExfiltrationPaymentOperation payment)
	{
		try
		{
			string text = payment._result?.PointName;
			Player player = InventoryController?.Player;
			if (string.IsNullOrEmpty(text) || player == null)
			{
				return;
			}
			ExfiltrationPoint exfiltrationPoint = FikaExfilManager.FindExfiltrationPoint(text);
			if (exfiltrationPoint == null)
			{
				FikaGlobals.LogError("[CarExtract] the host confirmed a payment for '" + text + "' but this client has no such exfiltration point", "ConfirmCarExtractPayment");
				return;
			}
			EOperationStatus status = payment.Status;
			if (status.Finished() && status != EOperationStatus.Succeeded)
			{
				FikaGlobals.LogError($"[CarExtract] the local execution of the payment for '{text}' ended as {status} while the host succeeded; the money stack stays out of sync until the next resync", "ConfirmCarExtractPayment");
			}
			if (FikaExfilManager.HasPlayerPaid(exfiltrationPoint, player))
			{
				FikaGlobals.LogInfo($"[CarExtract] payment confirmed by the host: point '{text}' status {exfiltrationPoint.Status}, queued {exfiltrationPoint.QueuedPlayers?.Count ?? 0}", "ConfirmCarExtractPayment");
				return;
			}
			FikaGlobals.LogWarning($"[CarExtract] the host confirmed the payment for '{text}' but the local point had not queued {player.ProfileId}; applying the handover locally", "ConfirmCarExtractPayment");
			exfiltrationPoint.OnItemTransferred(player);
			FikaGlobals.LogInfo($"[CarExtract] local point '{text}' is now status {exfiltrationPoint.Status}, queued {exfiltrationPoint.QueuedPlayers?.Count ?? 0}", "ConfirmCarExtractPayment");
		}
		catch (Exception value)
		{
			FikaGlobals.LogError($"[CarExtract] failed to confirm the payment locally: {value}", "ConfirmCarExtractPayment");
		}
	}

	private async void WaitForLocalCompletion(uint generation)
	{
		try
		{
			await Task.Delay(1500);
			if (_active && !_completed && generation == _generation && !(Operation == null) && Operation.Status.InProgress() && _receivedServerStatus && ServerStatus.Status.Finished())
			{
				FikaGlobals.LogError($"{InventoryController?.ID} - Operation {Operation.Id} is still in progress {1500} ms after the server reported {ServerStatus.Status}, failing it locally " + "to release the interaction state", "WaitForLocalCompletion");
				FailLocally($"The host reported {ServerStatus.Status} and the local operation did not finish within " + 1500 + " ms.");
			}
		}
		catch (Exception value)
		{
			FikaGlobals.LogError($"{InventoryController?.ID} - waiting for the local operation to finish failed: {value}", "WaitForLocalCompletion");
		}
	}

	private void FailLocally(string error)
	{
		if (!_active || _completed)
		{
			return;
		}
		_completed = true;
		try
		{
			if (Operation != null && Operation.Status.InProgress())
			{
				Operation.TryCast<IServerDependentOperation>()?.Terminate();
			}
		}
		catch (Exception ex)
		{
			FikaGlobals.LogWarning($"[InvDiag] terminate-on-failure threw {ex.GetType().Name}: {ex.Message} " + "- continuing with the local failure so the interaction state is still released", "ClientInventoryOperationHandler");
		}
		ServerStatus = new ClientInventoryController.ServerOperationStatus(EOperationStatus.Failed, error);
		OperationResult = new FailedResult(error ?? "The inventory operation failed locally.");
		NativeInteractionRelease.Release(InventoryController?.Player, "inventory-operation-failed");
		if (_receivedServerStatus && _awaitingInventoryResync)
		{
			FikaGlobals.LogError($"{InventoryController?.ID} - [SyncDiag] op={CallbackId} resync-timeout: the host " + "rejected this operation but its authoritative snapshot never arrived; local changes are NOT rolled back and the next full resync has to fix them (" + error + ")", "FailLocally");
		}
		if (!_receivedServerStatus && InventoryController != null)
		{
			try
			{
				InventoryController.SyncInventoryToProfile();
				ReportRelayedOperationBookkeeping(InventoryController.ApplyRelayedOperationBookkeeping(Operation));
			}
			catch (Exception value)
			{
				FikaGlobals.LogError($"{InventoryController.ID} - bookkeeping after a local failure threw: {value}", "FailLocally");
			}
		}
		try
		{
			Operation?.Dispose();
		}
		catch (Exception value2)
		{
			FikaGlobals.LogError($"{InventoryController?.ID} - Failed to dispose the failed operation: {value2}", "FailLocally");
		}
		try
		{
			Callback?.Invoke(OperationResult);
		}
		catch (Exception value3)
		{
			FikaGlobals.LogError($"{InventoryController?.ID} - Client operation callback threw: {value3}", "FailLocally");
		}
		finally
		{
			InventoryController?.ReturnHandler(this);
		}
	}

	private void ExecuteResult(uint generation, IResult executeResult)
	{
		if (_active && generation == _generation)
		{
			if (!executeResult.Succeed)
			{
				FikaGlobals.LogError($"{InventoryController.ID} - Client operation critical failure: {Operation.Id} server status:  - {LogSafe.Ref(Operation)}\r\nError: {executeResult.Error}", "ExecuteResult");
			}
			HandleResultDelegate.Invoke(executeResult);
		}
	}

	private void HandleResult(uint generation, IResult result)
	{
		if (!_active || _completed || generation != _generation)
		{
			return;
		}
		IResult operationResult = OperationResult;
		if (operationResult == null || !operationResult.Failed)
		{
			OperationResult = result;
		}
		EOperationStatus status = ServerStatus.Status;
		if (!status.Finished() || _awaitingInventoryResync)
		{
			return;
		}
		EOperationStatus status2 = Operation.Status;
		if (status2.InProgress())
		{
			if (Operation.TryCast<ThrowOperation>() != null)
			{
				FikaGlobals.LogWarning($"{InventoryController.ID} - The host reported {status} while the local discard {Operation.Id} is still running; letting it finish so the ground item is created", "HandleResult");
				return;
			}
			IServerDependentOperation serverDependentOperation = Operation.TryCast<IServerDependentOperation>();
			if (serverDependentOperation != null && _awaitingLocalCompletion)
			{
				serverDependentOperation.Terminate();
			}
			if (!_completed && Operation.Status.InProgress())
			{
				if (!_awaitingLocalCompletion)
				{
					_awaitingLocalCompletion = true;
					_localCompletionDeadlineMs = Environment.TickCount64 + 1500;
					FikaGlobals.LogWarning($"{InventoryController?.ID} - Operation {Operation.Id}: the host reported {status} while the local execution is still running; giving it {1500} ms to " + "finish before failing it locally (terminating it now leaves the hands switch in Scheduled and blocks every interaction)", "HandleResult");
					WaitForLocalCompletion(generation);
				}
				else if (Environment.TickCount64 >= _localCompletionDeadlineMs)
				{
					FikaGlobals.LogError($"{InventoryController.ID} - Operation {Operation.Id} is still in progress after the server reported {status}, completing it locally to release the interaction state", "HandleResult");
					FailLocally($"The host reported {status} before the local operation finished.");
				}
			}
			return;
		}
		_completed = true;
		if (status != status2 && status2.Finished())
		{
			FikaGlobals.LogError($"{InventoryController.ID} - Operation critical failure - status mismatch: {Operation.Id} server status: {status} client status: {status2} - {LogSafe.Ref(Operation)}", "HandleResult");
		}
		try
		{
			Operation.Dispose();
		}
		catch (Exception value)
		{
			FikaGlobals.LogError($"{InventoryController.ID} - Failed to dispose the completed operation: {value}", "HandleResult");
		}
		try
		{
			Callback?.Invoke(OperationResult);
		}
		catch (Exception value2)
		{
			FikaGlobals.LogError($"{InventoryController.ID} - Client operation callback threw: {value2}", "HandleResult");
		}
		finally
		{
			InventoryController.ReturnHandler(this);
		}
	}

	public void Dispose()
	{
		_active = false;
		_receivedServerStatus = false;
		_completed = false;
		_awaitingLocalCompletion = false;
		Operation = null;
		Callback = null;
		InventoryController = null;
		OperationResult = null;
		ServerStatus = default;
		CallbackId = 0;
		_awaitingInventoryResync = false;
		_inventoryResyncApplied = false;
		_pendingAuthoritativeInventory = null;
		ExecuteResultDelegate = null;
		HandleResultDelegate = null;
		ServerStatusDelegate = null;
	}

	internal void ReceiveAuthoritativeInventory(Inventory inventory)
	{
		if (!_awaitingInventoryResync)
		{
			_pendingAuthoritativeInventory = inventory;
		}
		else
		{
			ApplyAuthoritativeInventory(inventory);
		}
	}

	private void ApplyAuthoritativeInventory(Inventory inventory)
	{
		NativeInteractionRelease.Release(InventoryController?.Player, "authoritative-inventory");
		if (_inventoryResyncApplied)
		{
			return;
		}
		_inventoryResyncApplied = true;
		try
		{
			if (inventory == null)
			{
				FikaGlobals.LogError(InventoryController?.ID + " - The authoritative inventory snapshot was empty; keeping the local inventory", "ApplyAuthoritativeInventory");
				OperationResult = new FailedResult(ServerStatus.Error ?? "The host sent no inventory snapshot.");
				Callback?.Invoke(OperationResult);
				return;
			}
			List<ClientInventoryController.ResyncItemSnapshot> list = InventoryController.CaptureResyncItems(Operation);
			bool flag = InventoryController.TryKeepLocalInstances(inventory, Operation, out var reason);
			FikaGlobals.LogInfo($"[SyncDiag] op={CallbackId} resync-begin items={list.Count} snapshotItems={ClientInventoryController.CountSnapshotItems(inventory)} keepLocal={flag} reason={reason}", "ApplyAuthoritativeInventory");
			Operation?.Dispose();
			FikaGlobals.LogWarning(InventoryController.ID + " - Applying the authoritative inventory (an open screen may need a refresh)", "ApplyAuthoritativeInventory");
			bool flag2 = !flag && !string.IsNullOrEmpty(reason) && reason.StartsWith("keep-check-failed:", StringComparison.Ordinal);
			bool flag3 = Operation != null && (Operation.TryCast<LoadMagOperation>() != null || Operation.TryCast<UnloadMagOperation>() != null);
			if (flag | flag2 | flag3)
			{
				FikaGlobals.LogInfo($"[SyncDiag] op={CallbackId} resync-kept-local reason={reason}" + (flag2 ? " (keep-check failed: skipping the wholesale replacement)" : string.Empty) + (flag3 ? " (magazine operation: skipping the wholesale replacement)" : string.Empty), "ApplyAuthoritativeInventory");
				InventoryController.SyncInventoryToProfile();
			}
			else
			{
				InventoryController.ReplaceInventoryFromNetwork(inventory);
			}
			InventoryController.RestoreOperationItemsAfterResync(list, flag, CallbackId);
			OperationResult = new FailedResult(ServerStatus.Error ?? "The server rejected the inventory operation.");
			Callback?.Invoke(OperationResult);
		}
		catch (Exception ex)
		{
			FikaGlobals.LogError($"{InventoryController.ID} - Failed to apply authoritative inventory: {ex}", "ApplyAuthoritativeInventory");
			Callback?.Fail(ex.Message);
		}
		finally
		{
			InventoryController.ReturnHandler(this);
		}
	}

	private void ReportRelayedOperationBookkeeping(string detail)
	{
		try
		{
			if (string.IsNullOrEmpty(detail))
			{
				return;
			}
			if (_bookkeepingLines < 40)
			{
				_bookkeepingLines++;
				FikaGlobals.LogInfo($"[SyncDiag] op={CallbackId} bookkeeping {detail}", "ClientInventoryOperationHandler");
				return;
			}
			_bookkeepingSuppressed++;
			if (_bookkeepingSuppressed % 32 == 0)
			{
				FikaGlobals.LogInfo($"[SyncDiag] bookkeeping lines suppressed after {40}: {_bookkeepingSuppressed} more operation(s) applied", "ClientInventoryOperationHandler");
			}
		}
		catch (Exception)
		{
		}
	}

	internal static void ResetBookkeepingReport()
	{
		_bookkeepingLines = 0;
		_bookkeepingSuppressed = 0;
	}

	private string FindOperationItemId()
	{
		try
		{
			MoveOperation moveOperation = Operation.TryCast<MoveOperation>();
			if ((object)moveOperation != null)
			{
				return moveOperation.Item?.Id;
			}
			RemoveOperation removeOperation = Operation.TryCast<RemoveOperation>();
			if ((object)removeOperation != null)
			{
				return removeOperation.Item?.Id;
			}
		}
		catch
		{
		}
		return null;
	}
}
