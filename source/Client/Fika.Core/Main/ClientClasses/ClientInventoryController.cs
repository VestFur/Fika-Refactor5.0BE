using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Comfort.Common;
using EFT;
using EFT.Communications;
using EFT.Interactive;
using EFT.InventoryLogic;
using EFT.InventoryLogic.Operations;
using EFT.Settings;
using EFT.UI;
using Fika.Core.Main.BaseClasses;
using Fika.Core.Main.Components;
using Fika.Core.Main.Players;
using Fika.Core.Main.Utils;
using Fika.Core.Networking;
using Fika.Core.Networking.LiteNetLib;
using Fika.Core.Networking.Packets;
using Fika.Core.Networking.Packets.Communication;
using Fika.Core.Networking.Packets.Generic;
using Fika.Core.Networking.Packets.Generic.SubPackets;
using Fika.Core.Networking.Packets.World;
using Fika.Core.Networking.Pooling;
using Il2CppInterop.Runtime.Injection;
using Il2CppSystem.Collections.Generic;

namespace Fika.Core.Main.ClientClasses;

public sealed class ClientInventoryController : BaseInventoryController
{
	public readonly struct ServerOperationStatus(EOperationStatus status, string error)
	{
		public readonly EOperationStatus Status = status;

		public readonly string Error = error;
	}

	internal readonly struct ResyncItemSnapshot
	{
		public readonly string Id;

		public readonly nint Pointer;

		public readonly bool KnownBefore;

		public readonly bool SearchedBefore;

		internal ResyncItemSnapshot(string id, nint pointer, bool knownBefore, bool searchedBefore)
		{
			Id = id;
			Pointer = pointer;
			KnownBefore = knownBefore;
			SearchedBefore = searchedBefore;
		}
	}

	private const int OperationAcknowledgementTimeoutMs = 30000;

	private const int OperationCompletionTimeoutMs = 20000;

	private readonly Player _player;

	private readonly ClientInventoryOperationHandlerPool _clientInventoryOperationHandlerPool;

	private readonly System.Collections.Generic.Dictionary<ushort, ClientInventoryOperationHandler> _activeOperationHandlers = new System.Collections.Generic.Dictionary<ushort, ClientInventoryOperationHandler>();

	private readonly System.Collections.Generic.Dictionary<string, ushort> _carExtractPayments = new System.Collections.Generic.Dictionary<string, ushort>();

	private readonly System.Collections.Generic.HashSet<string> _markedKnownItemIds = new System.Collections.Generic.HashSet<string>();

	private const int MaxMarkedKnownItemIds = 40000;

	private const float InventoryRecoveryRequestInterval = 10f;

	private const float InventoryRecoverySlowRequestInterval = 30f;

	private bool _inventoryRecoveryPending;

	private ushort _inventoryRecoveryRequestId;

	private ushort _inventoryRecoveryMinRequestId;

	private float _inventoryRecoveryLastRequestAt;

	private int _inventoryRecoveryAttempts;

	internal bool InventoryRecoveryPending => _inventoryRecoveryPending;

	public FikaPlayer FikaPlayer { get; }

	public override bool HasDiscardLimits => false;

	public override IPlayerSearchController PlayerSearchController { get; }

	internal override int PendingOperationCount => _activeOperationHandlers.Count;

	public ClientInventoryController(nint pointer)
		: base(pointer)
	{
	}

	public ClientInventoryController(Player player, Profile profile, bool examined, bool strictSync)
		: base(ClassInjector.DerivedConstructorPointer<ClientInventoryController>(), player, profile, examined, strictSync)
	{
		_player = player;
		FikaPlayer = player.TryCast<FikaPlayer>() ?? throw new InvalidOperationException("Client inventory controller received a non-Fika player");
		IdSource = MongoID.Generate();
		PlayerSearchController = new ActiveSearchController(profile, this);
		_clientInventoryOperationHandlerPool = new ClientInventoryOperationHandlerPool(8, ClientInventoryOperationHandler.CreateInstance);
	}

	public override void GetTraderServicesDataFromServer(string traderId)
	{
		if (FikaBackendUtils.IsClient)
		{
			RequestPacket packet = new RequestPacket
			{
				Type = ERequestSubPacketType.TraderServices,
				RequestSubPacket = new RequestSubPackets.TraderServicesRequest
				{
					NetId = FikaPlayer.NetId,
					TraderId = traderId
				}
			};
			FikaSingleton<IFikaNetworkManager>.Instance.SendData(ref packet, DeliveryMethod.ReliableOrdered);
		}
		else
		{
			FikaPlayer.UpdateTradersServiceData(traderId).HandleExceptions();
		}
	}

	public override void CallMalfunctionRepaired(Weapon weapon)
	{
		if ((bool)Singleton<SettingsManager>.Instance.Game.Settings.MalfunctionVisability)
		{
			MonoBehaviourSingleton<PreloaderUI>.Instance.MalfunctionGlow.ShowGlow(BattleUIMalfunctionGlow.EGlowType.Repaired, force: true, GetGlowAlphaMultiplier());
		}
	}

	public override void ExecuteStationaryOperation(StationaryWeapon stationaryWeapon, Callback callback = null)
	{
		FikaPlayer.OperationStationaryCallbackId = NextOperationId;
		NativeBaseCalls.Call2(this, stationaryWeapon, callback);
	}

	public override void Execute(EFT.InventoryLogic.Operations.AbstractOperation operation, Callback callback)
	{
		MainThreadDispatcher.RunAsync(() => HandleOperation(operation, callback)).Forget();
	}

	private async Task HandleOperation(EFT.InventoryLogic.Operations.AbstractOperation operation, Callback callback)
	{
		try
		{
			if (_player.HealthController.IsAlive)
			{
				await Task.Yield();
			}
			RunClientOperation(operation, callback);
		}
		catch (Exception ex)
		{
			try
			{
				FikaGlobals.LogError($"{ID} - client inventory operation threw class={operation?.GetIl2CppType().Name} id={operation?.Id}: {ex}", "HandleOperation");
			}
			catch
			{
				FikaGlobals.LogError($"{ID} - client inventory operation threw: {ex}", "HandleOperation");
			}
			try
			{
				NativeInteractionRelease.Release(FikaPlayer, "client-operation-exception");
			}
			catch (Exception value)
			{
				FikaGlobals.LogError($"{ID} - Failed to release the interaction state for the failed operation: {value}", "HandleOperation");
			}
			try
			{
				operation?.Dispose();
			}
			catch (Exception value2)
			{
				FikaGlobals.LogError($"[InventoryRepair] {ID} - disposing the failed operation threw, its item events may stay registered: {value2}", "HandleOperation");
			}
			try
			{
				callback?.Fail("client inventory operation failed: " + ex.Message, 1);
			}
			catch (Exception value3)
			{
				FikaGlobals.LogError($"{ID} - Failed to fail the client inventory operation locally: {value3}", "HandleOperation");
			}
		}
	}

	public ClientInventoryOperationHandler GetHandler()
	{
		return _clientInventoryOperationHandlerPool.Get();
	}

	public void ReturnHandler(ClientInventoryOperationHandler handler)
	{
		if (_activeOperationHandlers.TryGetValue(handler.CallbackId, out var value) && value == handler)
		{
			_activeOperationHandlers.Remove(handler.CallbackId);
			FikaPlayer.OperationCallbacks.Remove(handler.CallbackId);
		}
		_clientInventoryOperationHandlerPool.ReturnHandler(handler);
	}

	internal void ReceiveInventoryResync(InventoryResyncPacket packet)
	{
		if (!_activeOperationHandlers.TryGetValue(packet.CallbackId, out var value))
		{
			return;
		}
		try
		{
			Inventory inventory = packet.Descriptor.ToInventory();
			if (inventory == null)
			{
				FikaGlobals.LogError($"{ID} - The host's authoritative inventory snapshot for operation {packet.CallbackId} decoded to nothing", "ReceiveInventoryResync");
				value.FailWithoutServerStatus("The host's authoritative inventory snapshot was empty.");
			}
			else
			{
				FikaGlobals.LogInfo($"[SyncDiag] op={packet.CallbackId} resync-descriptor items={CountSnapshotItems(inventory)}", "ReceiveInventoryResync");
				value.ReceiveAuthoritativeInventory(inventory);
			}
		}
		catch (Exception value2)
		{
			FikaGlobals.LogError($"{ID} - Failed to decode the authoritative inventory for operation {packet.CallbackId}: {value2}", "ReceiveInventoryResync");
			try
			{
				value.FailWithoutServerStatus("The host's authoritative inventory snapshot could not be applied.");
			}
			catch (Exception value3)
			{
				FikaGlobals.LogError($"{ID} - Failed to release operation {packet.CallbackId}: {value3}", "ReceiveInventoryResync");
			}
		}
	}

	private void RunClientOperation(EFT.InventoryLogic.Operations.AbstractOperation operation, Callback callback)
	{
		if (_inventoryRecoveryPending)
		{
			FikaGlobals.LogWarning($"{ID} - refusing inventory operation {operation.Id} ({operation.GetIl2CppType().Name}) while an authoritative inventory resync is pending", "RunClientOperation");
			NativeInteractionRelease.Release(FikaPlayer, "inventory-recovery-pending");
			try
			{
				operation.Dispose();
			}
			catch (Exception value)
			{
				FikaGlobals.LogError($"[InventoryRepair] {ID} - disposing the refused operation {operation.Id} threw: {value}", "RunClientOperation");
			}
			try
			{
				callback?.Fail("The inventory is being resynchronized with the host.", 1);
			}
			catch (Exception value2)
			{
				FikaGlobals.LogWarning(ID + " - reporting the recovery-refused operation failed: " + value2.Message, "RunClientOperation");
			}
			return;
		}

		if (!CanExecute(operation))
		{
			try
			{
				string text = operation.TryCast<MoveOperation>()?.Item?.Id?.ToString();
				FikaGlobals.LogWarning($"{ID} - Cannot execute local operation {operation.Id} ({operation.GetIl2CppType().Name}{((text == null) ? string.Empty : (", item " + text))}); " + "failing it locally so the native pickup interaction can finish", "RunClientOperation");
			}
			catch (Exception value)
			{
				FikaGlobals.LogError($"{ID} - Failed to describe the rejected operation: {value}", "RunClientOperation");
			}
			try
			{
				MoveOperation moveOperation = operation.TryCast<MoveOperation>();
				if ((object)moveOperation != null && moveOperation.Item != null)
				{
					moveOperation.Item.Id.ToString();
				}
			}
			catch
			{
			}
			NoteGateRefusal($"operation {operation.Id} ({operation.GetIl2CppType().Name}) refused by CanExecute");
			NativeInteractionRelease.Release(FikaPlayer, "local-operation-refused");
			try
			{
				operation.Dispose();
			}
			catch (Exception value2)
			{
				FikaGlobals.LogError($"[InventoryRepair] {ID} - disposing the refused operation {operation.Id} threw, its item events may stay registered: {value2}", "RunClientOperation");
			}
			callback?.Fail("LOCAL: hands controller can't perform this operation");
			return;
		}
		if (operation.TryCast<BaseQuestOperation>() != null)
		{
			NativeBaseCalls.Call3(this, operation, callback);
			return;
		}
		if (QuestOperations.IsLocalOnly(operation, out var detail))
		{
			FikaGlobals.LogInfo($"[QuestOp] {operation.GetIl2CppType().Name} executed locally ({detail}); " + "local quest data, not relayed", "RunClientOperation");
			NativeBaseCalls.Call3(this, operation, callback);
			return;
		}
		MoveOperation moveOperation2 = operation.TryCast<MoveOperation>();
		if ((object)moveOperation2 != null && moveOperation2.Item.QuestItem)
		{
			NativeBaseCalls.Call3(this, operation, callback);
			return;
		}
		RemoveOperation removeOperation = operation.TryCast<RemoveOperation>();
		if ((object)removeOperation != null && removeOperation.Item.QuestItem)
		{
			NativeBaseCalls.Call3(this, operation, callback);
			return;
		}
		if (operation.TryCast<SinglePlayerSearchContentOperation>() != null || operation.TryCast<SetDialogProgressOperation>() != null)
		{
			NativeBaseCalls.Call3(this, operation, callback);
			return;
		}
		string carExtractPointName = GetCarExtractPointName(operation);
		if (carExtractPointName != null && _carExtractPayments.TryGetValue(carExtractPointName, out var value3) && _activeOperationHandlers.ContainsKey(value3))
		{
			FikaGlobals.LogWarning($"[CarExtract] {ID} - refusing a second payment for '{carExtractPointName}', operation {value3} is still awaiting the host", "RunClientOperation");
			FikaNotifications.DisplayMessageNotification("[CarExtract] A payment for '" + carExtractPointName + "' is already being processed.", ENotificationDurationType.Default, ENotificationIconType.Alert);
			try
			{
				operation.Dispose();
			}
			catch (Exception value4)
			{
				FikaGlobals.LogError($"[CarExtract] {ID} - disposing the duplicate payment {operation.Id} threw: {value4}", "RunClientOperation");
			}
			callback?.Fail("A payment for this extraction point is already being processed.");
			return;
		}
		if (_activeOperationHandlers.Count >= 32)
		{
			FikaGlobals.LogError($"{ID} - refusing a new inventory operation ({operation.GetIl2CppType().Name}, id {operation.Id}): {_activeOperationHandlers.Count} operations are still waiting for the host. " + "This machine is being flooded with interactions; the operation fails locally instead of piling up", "RunClientOperation");
			NativeInteractionRelease.Release(FikaPlayer, "operation-cap");
			try
			{
				operation.Dispose();
			}
			catch (Exception value)
			{
				FikaGlobals.LogError($"[InventoryRepair] {ID} - disposing the refused operation {operation.Id} threw, its item events may stay registered: {value}", "RunClientOperation");
			}
			try
			{
				callback?.Fail("Too many inventory operations are still waiting for the host.", 1);
			}
			catch (Exception ex)
			{
				FikaGlobals.LogWarning(ID + " - reporting the refused operation failed: " + ex.Message, "RunClientOperation");
			}
			return;
		}
		ClientInventoryOperationHandler clientInventoryOperationHandler = _clientInventoryOperationHandlerPool.Get();
		ushort num = operation.Id;
		try
		{
			clientInventoryOperationHandler.Set(this, operation, callback);
			num = AddOperationCallback(operation, clientInventoryOperationHandler.ServerStatusDelegate);
			_activeOperationHandlers[num] = clientInventoryOperationHandler;
			if (carExtractPointName != null)
			{
				_carExtractPayments[carExtractPointName] = num;
			}
			WatchOperationAcknowledgement(clientInventoryOperationHandler, num);
			InventoryPacket inventoryPacket = InventoryPacket.FromValue(FikaPlayer.NetId, operation);
			if (QuestOperations.TryDescribe(inventoryPacket.Descriptor, out var detail2))
			{
				FikaGlobals.LogInfo($"[QuestOp] relaying {operation.GetIl2CppType().Name} to the host ({detail2})", "RunClientOperation");
			}
			TransferExfiltrationPaymentOperationDescriptor transferExfiltrationPaymentOperationDescriptor = inventoryPacket.Descriptor.TryCast<TransferExfiltrationPaymentOperationDescriptor>();
			if ((object)transferExfiltrationPaymentOperationDescriptor != null)
			{
				FikaGlobals.LogInfo($"[CarExtract] client payment request: point '{transferExfiltrationPaymentOperationDescriptor.PointName}', {FikaExfilManager.DescribePaymentItems(transferExfiltrationPaymentOperationDescriptor)}, operation {operation.Id}, player {FikaPlayer.ProfileId}", "RunClientOperation");
			}
			try
			{
				MoveOperation moveOperation3 = operation.TryCast<MoveOperation>();
				if ((object)moveOperation3 != null)
				{
					FikaGlobals.LogInfo($"Sending inventory operation {operation.Id} ({operation.GetIl2CppType().Name}) for item {moveOperation3.Item?.Id} from {moveOperation3.Item?.CurrentAddress} descriptor: {inventoryPacket.Descriptor}", "RunClientOperation");
				}
				else
				{
					FikaGlobals.LogInfo($"Sending inventory operation {operation.Id} ({operation.GetIl2CppType().Name}) descriptor: {inventoryPacket.Descriptor}", "RunClientOperation");
				}
			}
			catch (Exception value5)
			{
				FikaGlobals.LogError($"Failed to describe outgoing operation {operation.Id}: {value5}", "RunClientOperation");
			}
			FikaPlayer.PacketSender.NetworkManager.SendGenericPacket(EGenericSubPacketType.InventoryOperation, inventoryPacket);
		}
		catch (Exception ex2)
		{
			FikaGlobals.LogError($"{ID} - Failed to dispatch inventory operation {num}: {ex2}", "RunClientOperation");
			if (carExtractPointName != null)
			{
				FikaGlobals.LogError($"[CarExtract] the payment for '{carExtractPointName}' (operation {num}) never reached the host: {ex2.Message}", "RunClientOperation");
				FikaNotifications.DisplayMessageNotification("[CarExtract] The payment for '" + carExtractPointName + "' could not be sent to the host.", ENotificationDurationType.Default, ENotificationIconType.Alert);
			}
			try
			{
				FikaPlayer.OperationCallbacks.Remove(num);
			}
			catch (Exception value6)
			{
				FikaGlobals.LogError($"{ID} - Failed to remove the callback of operation {num}: {value6}", "RunClientOperation");
			}
			ReturnHandler(clientInventoryOperationHandler);
			NativeInteractionRelease.Release(FikaPlayer, "dispatch-failed");
			try
			{
				operation.Dispose();
			}
			catch (Exception value7)
			{
				FikaGlobals.LogError($"{ID} - Failed to dispose operation {num}: {value7}", "RunClientOperation");
			}
			try
			{
				callback?.Invoke(new FailedResult($"The inventory operation {num} could not be sent to the host."));
			}
			catch (Exception value8)
			{
				FikaGlobals.LogError($"{ID} - Failed to fail operation {num} locally: {value8}", "RunClientOperation");
			}
		}
	}

	private static string GetCarExtractPointName(EFT.InventoryLogic.Operations.AbstractOperation operation)
	{
		try
		{
			TransferExfiltrationPaymentOperation transferExfiltrationPaymentOperation = operation.TryCast<TransferExfiltrationPaymentOperation>();
			if ((object)transferExfiltrationPaymentOperation == null)
			{
				return null;
			}
			string text = transferExfiltrationPaymentOperation._result?.PointName;
			return string.IsNullOrEmpty(text) ? null : text;
		}
		catch (Exception value)
		{
			FikaGlobals.LogError($"[CarExtract] failed to read the payment operation {operation?.Id}: {value}", "GetCarExtractPointName");
			return null;
		}
	}

	private async void WatchOperationAcknowledgement(ClientInventoryOperationHandler handler, ushort operationNum)
	{
		_ = 1;
		try
		{
			await Task.Delay(30000);
			if (!handler.IsActive)
			{
				return;
			}
			if (!handler.ReceivedServerStatus)
			{
				if (_activeOperationHandlers.TryGetValue(operationNum, out var value) && value == handler)
				{
					FikaGlobals.LogError($"{ID} - No acknowledgement for inventory operation {operationNum} after {30000} ms, failing it locally: {handler.Operation}", "WatchOperationAcknowledgement");
					handler.FailWithoutServerStatus("The host never acknowledged the inventory operation.");
					MainThreadDispatcher.RunAsync(() =>
					{
						BeginInventoryRecovery($"operation {operationNum} acknowledgement timeout");
						return Task.CompletedTask;
					}).Forget();
				}
				return;
			}
			await Task.Delay(20000);
			if (handler.IsActive && _activeOperationHandlers.TryGetValue(operationNum, out var value2) && value2 == handler)
			{
				FikaGlobals.LogError($"{ID} - Inventory operation {operationNum} was acknowledged but never finished after {50000} ms, failing it locally: {handler.Operation}", "WatchOperationAcknowledgement");
				handler.FailWithoutServerStatus("The host did not finish the inventory operation.");
				MainThreadDispatcher.RunAsync(() =>
				{
					BeginInventoryRecovery($"operation {operationNum} completion timeout");
					return Task.CompletedTask;
				}).Forget();
			}
		}
		catch (Exception value3)
		{
			FikaGlobals.LogError($"{ID} - Inventory operation acknowledgement watchdog failed: {value3}", "WatchOperationAcknowledgement");
		}
	}

	/// <summary>
	/// 一次库存操作回执超时/丢失，说明本地与主机的物品栏可能开始分叉。
	/// 此时不再靠“本地判失败”一刀切：进入库存恢复状态，禁止新的本地库存操作，
	/// 向主机请求当前玩家的权威库存快照，收到后整棵物品树替换回来。
	/// </summary>
	internal void BeginInventoryRecovery(string reason)
	{
		if (_inventoryRecoveryPending)
		{
			return;
		}

		_inventoryRecoveryPending = true;
		_inventoryRecoveryAttempts = 0;
		_inventoryRecoveryMinRequestId = 0;
		_inventoryRecoveryLastRequestAt = 0f;
		FikaGlobals.LogWarning($"{ID} - inventory recovery started: {reason}", "InventoryRecovery");
		try
		{
			FikaNotifications.DisplayMessageNotification("Network sync lost; synchronizing inventory with the host...", ENotificationDurationType.Default, ENotificationIconType.Alert);
		}
		catch (Exception exception)
		{
			FikaGlobals.LogWarning($"{ID} - could not display the inventory recovery notification: {exception.Message}", "InventoryRecovery");
		}

		SendInventoryRecoveryRequest();
	}

	/// <summary>
	/// 收到一个无法匹配到活动操作的回执。控制通道保证快照之前的回执不会
	/// 排在快照响应之后；因此快照完成后再出现的孤立回执只可能说明主机在
	/// 快照之后又完成了某个操作，需要再做一次权威对账。
	/// </summary>
	internal void RequestInventoryRecoveryFromUnknownCallback(ushort callbackId)
	{
		if (_inventoryRecoveryPending)
		{
			return;
		}

		BeginInventoryRecovery($"unmatched inventory operation callback {callbackId}");
	}

	internal void TickInventoryRecovery()
	{
		if (!_inventoryRecoveryPending)
		{
			return;
		}

		float interval = (_inventoryRecoveryAttempts < 3) ? InventoryRecoveryRequestInterval : InventoryRecoverySlowRequestInterval;
		if (Time.realtimeSinceStartup - _inventoryRecoveryLastRequestAt >= interval)
		{
			SendInventoryRecoveryRequest();
		}
	}

	private void SendInventoryRecoveryRequest()
	{
		if (!_inventoryRecoveryPending)
		{
			return;
		}

		try
		{
			IFikaNetworkManager networkManager = FikaPlayer.PacketSender?.NetworkManager;
			if (networkManager == null)
			{
				FikaGlobals.LogWarning($"{ID} - cannot request an inventory snapshot: the network manager is not available", "InventoryRecovery");
				_inventoryRecoveryLastRequestAt = Time.realtimeSinceStartup;
				return;
			}

			_inventoryRecoveryAttempts++;
			_inventoryRecoveryLastRequestAt = Time.realtimeSinceStartup;
			ushort requestId = ++_inventoryRecoveryRequestId;
			if (requestId == 0)
			{
				requestId = ++_inventoryRecoveryRequestId;
			}
			if (_inventoryRecoveryAttempts == 1)
			{
				_inventoryRecoveryMinRequestId = requestId;
			}

			InventoryRecoveryRequestPacket packet = new()
			{
				NetId = FikaPlayer.NetId,
				RequestId = requestId
			};
			networkManager.SendData(ref packet, DeliveryMethod.ReliableOrdered);
			FikaGlobals.LogWarning($"{ID} - requested an authoritative inventory snapshot (request {requestId}, attempt {_inventoryRecoveryAttempts})", "InventoryRecovery");
		}
		catch (Exception exception)
		{
			FikaGlobals.LogError($"{ID} - could not request an authoritative inventory snapshot: {exception}", "InventoryRecovery");
		}
	}

	/// <summary>
	/// 主机返回的权威物品栏。应用前先取消所有本地未完成操作和回执，
	/// 否则它们会在新物品树上再次执行，等于重复执行已经成功的操作。
	/// </summary>
	internal void ReceiveAuthoritativeInventoryRecovery(ushort requestId, InventoryDescriptor descriptor)
	{
		if (!_inventoryRecoveryPending)
		{
			FikaGlobals.LogInfo($"{ID} - ignoring an unsolicited inventory snapshot (request {requestId})", "InventoryRecovery");
			return;
		}

		if (unchecked((short)(requestId - _inventoryRecoveryMinRequestId)) < 0)
		{
			FikaGlobals.LogInfo($"{ID} - ignoring a stale inventory snapshot (request {requestId}, recovery starts at {_inventoryRecoveryMinRequestId})", "InventoryRecovery");
			return;
		}

		Inventory snapshot;
		try
		{
			snapshot = descriptor?.ToInventory();
		}
		catch (Exception exception)
		{
			FikaGlobals.LogError($"{ID} - failed to decode the authoritative inventory snapshot (request {requestId}): {exception}", "InventoryRecovery");
			return;
		}

		if (snapshot == null)
		{
			FikaGlobals.LogError($"{ID} - the authoritative inventory snapshot decoded to nothing (request {requestId})", "InventoryRecovery");
			return;
		}

		FikaGlobals.LogWarning($"{ID} - applying the authoritative inventory snapshot (request {requestId}, latest {_inventoryRecoveryRequestId})", "InventoryRecovery");

		if (_activeOperationHandlers.Count > 0)
		{
			System.Collections.Generic.List<ClientInventoryOperationHandler> handlers = new(_activeOperationHandlers.Values);
			foreach (ClientInventoryOperationHandler handler in handlers)
			{
				try
				{
					handler.FailWithoutServerStatus("The inventory was resynchronized with the host.");
				}
				catch (Exception exception)
				{
					FikaGlobals.LogError($"{ID} - failing pending operation during inventory recovery threw: {exception}", "InventoryRecovery");
				}
			}
		}

		_activeOperationHandlers.Clear();
		_carExtractPayments.Clear();
		FikaPlayer.OperationCallbacks.Clear();

		try
		{
			NativeInteractionRelease.Release(FikaPlayer, "inventory-recovery-applied");
		}
		catch (Exception exception)
		{
			FikaGlobals.LogWarning($"{ID} - releasing the interaction state after inventory recovery threw: {exception.Message}", "InventoryRecovery");
		}

		try
		{
			ReplaceInventoryFromNetwork(snapshot);
			_markedKnownItemIds.Clear();
		}
		catch (Exception exception)
		{
			FikaGlobals.LogError($"{ID} - failed to apply the authoritative inventory snapshot: {exception}", "InventoryRecovery");
			return;
		}

		_inventoryRecoveryPending = false;
		_inventoryRecoveryAttempts = 0;
		_inventoryRecoveryLastRequestAt = 0f;
		FikaGlobals.LogWarning($"{ID} - inventory recovery completed (request {requestId})", "InventoryRecovery");
		try
		{
			FikaNotifications.DisplayMessageNotification("Inventory synchronized with the host.", ENotificationDurationType.Default, ENotificationIconType.EntryPoint);
		}
		catch (Exception exception)
		{
			FikaGlobals.LogWarning($"{ID} - could not display the inventory recovery completion notification: {exception.Message}", "InventoryRecovery");
		}
	}

	public override bool HasCultistAmulet(out CultistAmulet amulet)
	{
		amulet = null;
		Il2CppSystem.Collections.Generic.List<EquipmentSlot> list = new Il2CppSystem.Collections.Generic.List<EquipmentSlot>();
		list.Add(EquipmentSlot.Pockets);
		Il2CppSystem.Collections.Generic.IEnumerator<Item> enumerator = Inventory.GetItemsInSlots(list).GetEnumerator();
		while (enumerator.MoveNext())
		{
			CultistAmulet cultistAmulet = enumerator.Current?.TryCast<CultistAmulet>();
			if ((object)cultistAmulet != null)
			{
				amulet = cultistAmulet;
				return true;
			}
		}
		return false;
	}

	public ushort AddOperationCallback(EFT.InventoryLogic.Operations.AbstractOperation operation, Action<ServerOperationStatus> callback)
	{
		ushort id = operation.Id;
		FikaPlayer.OperationCallbacks.Add(id, callback);
		return id;
	}

	internal override int ReleaseStaleServerCallbacks(string reason)
	{
		return ReleaseStaleOperationCallbacks(reason);
	}

	internal override int CountStaleServerCallbacks()
	{
		return CountStaleOperationCallbacks();
	}

	internal int CountStaleOperationCallbacks()
	{
		int num = 0;
		foreach (System.Collections.Generic.KeyValuePair<uint, Action<ServerOperationStatus>> operationCallback in FikaPlayer.OperationCallbacks)
		{
			if (!_activeOperationHandlers.ContainsKey((ushort)operationCallback.Key))
			{
				num++;
			}
		}
		return num;
	}

	internal int ReleaseStaleOperationCallbacks(string reason)
	{
		System.Collections.Generic.List<uint> list = null;
		foreach (System.Collections.Generic.KeyValuePair<uint, Action<ServerOperationStatus>> operationCallback in FikaPlayer.OperationCallbacks)
		{
			if (!_activeOperationHandlers.ContainsKey((ushort)operationCallback.Key))
			{
				(list ?? (list = new System.Collections.Generic.List<uint>())).Add(operationCallback.Key);
			}
		}
		if (list == null)
		{
			return 0;
		}
		foreach (uint item in list)
		{
			FikaPlayer.OperationCallbacks.Remove(item);
		}
		FikaGlobals.LogWarning($"[InventoryRepair] {ID} - dropped {list.Count} server callback registration(s) that had no handler left (reason={reason})", "ReleaseStaleOperationCallbacks");
		return list.Count;
	}

	internal override void RepairBlockedInventory(string reason, bool escalate)
	{
		int num = 0;
		System.Collections.Generic.List<ushort> list = null;
		foreach (System.Collections.Generic.KeyValuePair<ushort, ClientInventoryOperationHandler> activeOperationHandler in _activeOperationHandlers)
		{
			if (activeOperationHandler.Value == null || !activeOperationHandler.Value.IsActive)
			{
				(list ?? (list = new System.Collections.Generic.List<ushort>())).Add(activeOperationHandler.Key);
			}
		}
		if (list != null)
		{
			foreach (ushort item in list)
			{
				_activeOperationHandlers.Remove(item);
				FikaPlayer.OperationCallbacks.Remove(item);
				num++;
			}
		}
		if (num > 0)
		{
			FikaGlobals.LogWarning($"[InventoryRepair] {ID} - dropped {num} inventory handler(s) " + "that were still registered although they were no longer active", "RepairBlockedInventory");
		}
		base.RepairBlockedInventory(reason, escalate);
	}

	public override SearchContentOperation CreateSearchOperation(SearchableItem item)
	{
		return new SinglePlayerSearchContentOperation(GetAndIncrementNextOperationId(), this, PlayerSearchController, Profile, item);
	}

	public void ClearPool()
	{
		_inventoryRecoveryPending = false;
		_inventoryRecoveryAttempts = 0;
		_inventoryRecoveryLastRequestAt = 0f;
		foreach (ushort key in _activeOperationHandlers.Keys)
		{
			FikaPlayer.OperationCallbacks.Remove(key);
		}
		_activeOperationHandlers.Clear();
		_clientInventoryOperationHandlerPool.Dispose();
		ClientInventoryOperationHandler.ResetBookkeepingReport();
	}

	internal void MarkOperationItemsKnown(EFT.InventoryLogic.Operations.AbstractOperation operation)
	{
		try
		{
			IPlayerSearchController playerSearchController = PlayerSearchController;
			if (playerSearchController != null && !(operation == null))
			{
				MarkOperationItemsKnown(playerSearchController, operation, 0);
			}
		}
		catch (Exception ex)
		{
			FikaGlobals.LogWarning($"{ID} - could not mark the items of operation {operation?.Id} as known: {ex.Message}", "MarkOperationItemsKnown");
		}
	}

	private void MarkOperationItemsKnown(IPlayerSearchController search, EFT.InventoryLogic.Operations.AbstractOperation operation, int depth)
	{
		if (operation == null || depth > 4)
		{
			return;
		}
		IParentOperation parentOperation = operation.TryCast<IParentOperation>();
		if (parentOperation != null && parentOperation.InternalOperation != null)
		{
			MarkOperationItemsKnown(search, parentOperation.InternalOperation, depth + 1);
		}
		try
		{
			MarkOperationOwnItemsKnown(search, operation);
			IOneItemOperation oneItemOperation = operation.TryCast<IOneItemOperation>();
			if (oneItemOperation != null)
			{
				MarkKnownTree(search, oneItemOperation.Item1);
			}
			ITwoItemOperation twoItemOperation = operation.TryCast<ITwoItemOperation>();
			if (twoItemOperation != null)
			{
				MarkKnownTree(search, twoItemOperation.Item2);
			}
			SplitOperation splitOperation = operation.TryCast<SplitOperation>();
			if ((object)splitOperation != null)
			{
				MarkKnownTree(search, splitOperation._splitItem);
			}
		}
		catch (Exception ex)
		{
			FikaGlobals.LogWarning($"{ID} - could not mark the items of operation {operation?.Id} as known: {ex.Message}", "MarkOperationItemsKnown");
		}
	}

	private void MarkOperationOwnItemsKnown(IPlayerSearchController search, EFT.InventoryLogic.Operations.AbstractOperation operation)
	{
		Il2CppSystem.Collections.Generic.IEnumerable<Item> items = operation.Items;
		if (items != null)
		{
			foreach (Item item in items)
			{
				MarkItemKnown(search, item);
			}
		}
		IMultipleItemsOperation multipleItemsOperation = operation.TryCast<IMultipleItemsOperation>();
		if (multipleItemsOperation == null)
		{
			return;
		}
		Il2CppSystem.Collections.Generic.IEnumerable<Item> items2 = multipleItemsOperation.Items;
		if (items2 == null)
		{
			return;
		}
		foreach (Item item2 in items2)
		{
			MarkItemKnown(search, item2);
		}
	}

	private void MarkItemKnown(IPlayerSearchController search, Item item)
	{
		if (item == null)
		{
			return;
		}
		try
		{
			ItemAddress parent;
			try
			{
				parent = item.Parent;
			}
			catch (Exception)
			{
				return;
			}
			if (search.IsItemKnown(item, parent))
			{
				return;
			}
			string text = KnownMarkKey(item);
			if (text == null || !_markedKnownItemIds.Contains(text))
			{
				search.SetItemAsKnown(item, raiseEvents: false);
				if (text != null)
				{
					RememberMarkedKnown(text);
				}
			}
		}
		catch (Exception ex2)
		{
			FikaGlobals.LogWarning("[InvDiag] could not mark item " + item.Id + " as known: " + ex2.Message, "MarkItemKnown");
		}
	}

	private static string KnownMarkKey(Item item)
	{
		try
		{
			string id = item.Id;
			return string.IsNullOrEmpty(id) ? null : id;
		}
		catch (Exception)
		{
			return null;
		}
	}

	private void RememberMarkedKnown(string key)
	{
		if (_markedKnownItemIds.Count >= 40000)
		{
			_markedKnownItemIds.Clear();
		}
		_markedKnownItemIds.Add(key);
	}

	internal string ApplyRelayedOperationBookkeeping(EFT.InventoryLogic.Operations.AbstractOperation operation)
	{
		string text = ((operation == null) ? "null" : operation.GetIl2CppType().Name);
		try
		{
			IPlayerSearchController playerSearchController = PlayerSearchController;
			if (playerSearchController == null || operation == null)
			{
				return "op=" + text + " skipped=" + ((playerSearchController == null) ? "no-search-controller" : "no-operation");
			}
			System.Collections.Generic.List<Item> list = CollectOperationItems(operation);
			int value = CountKnown(playerSearchController, list);
			int value2 = CountSearched(playerSearchController, list);
			MarkOperationItemsKnown(operation);
			MarkOperationItemsSearched(playerSearchController, operation, 0);
			int value3 = CountKnown(playerSearchController, list);
			int value4 = CountSearched(playerSearchController, list);
			IParentOperation parentOperation = operation.TryCast<IParentOperation>();
			bool flag = parentOperation != null && parentOperation.InternalOperation != null;
			return $"op={text} id={operation.Id} items={list.Count} wrapped={flag}{(flag ? " scope=outer-only" : string.Empty)} known={value}->{value3} containers={value2}->{value4}";
		}
		catch (Exception ex)
		{
			return $"op={text} failed={ex.GetType().Name}:{ex.Message}";
		}
	}

	private static System.Collections.Generic.List<Item> CollectOperationItems(EFT.InventoryLogic.Operations.AbstractOperation operation)
	{
		System.Collections.Generic.List<Item> list = new System.Collections.Generic.List<Item>();
		if (operation == null)
		{
			return list;
		}
		try
		{
			Il2CppSystem.Collections.Generic.IEnumerable<Item> items = operation.Items;
			if (items != null)
			{
				foreach (Item item in items)
				{
					if (item != null)
					{
						list.Add(item);
					}
				}
			}
		}
		catch (Exception)
		{
		}
		try
		{
			IOneItemOperation oneItemOperation = operation.TryCast<IOneItemOperation>();
			if (oneItemOperation != null)
			{
				AddTree(list, oneItemOperation.Item1);
			}
			ITwoItemOperation twoItemOperation = operation.TryCast<ITwoItemOperation>();
			if (twoItemOperation != null)
			{
				AddTree(list, twoItemOperation.Item2);
			}
			SplitOperation splitOperation = operation.TryCast<SplitOperation>();
			if ((object)splitOperation != null)
			{
				AddTree(list, splitOperation._splitItem);
			}
		}
		catch (Exception)
		{
		}
		return list;
	}

	private static void AddTree(System.Collections.Generic.List<Item> items, Item item)
	{
		if (item == null)
		{
			return;
		}
		try
		{
			foreach (Item allItem in item.GetAllItems())
			{
				if (allItem != null)
				{
					items.Add(allItem);
				}
			}
		}
		catch (Exception)
		{
		}
	}

	private static int CountKnown(IPlayerSearchController search, System.Collections.Generic.List<Item> items)
	{
		int num = 0;
		for (int i = 0; i < items.Count; i++)
		{
			try
			{
				if (search.IsItemKnown(items[i], items[i].Parent))
				{
					num++;
				}
			}
			catch (Exception)
			{
			}
		}
		return num;
	}

	private static int CountSearched(IPlayerSearchController search, System.Collections.Generic.List<Item> items)
	{
		int num = 0;
		for (int i = 0; i < items.Count; i++)
		{
			try
			{
				SearchableItem searchableItem = items[i].TryCast<SearchableItem>();
				if ((object)searchableItem != null && search.IsSearched(searchableItem))
				{
					num++;
				}
			}
			catch (Exception)
			{
			}
		}
		return num;
	}

	private void MarkKnownTree(IPlayerSearchController search, Item item)
	{
		if (item == null)
		{
			return;
		}
		foreach (Item allItem in item.GetAllItems())
		{
			if (allItem == null)
			{
				continue;
			}
			string text = KnownMarkKey(allItem);
			if (text == null || !_markedKnownItemIds.Contains(text))
			{
				search.SetItemAsKnown(allItem, raiseEvents: false);
				if (text != null)
				{
					RememberMarkedKnown(text);
				}
			}
		}
	}

	private void MarkOperationItemsSearched(IPlayerSearchController search, EFT.InventoryLogic.Operations.AbstractOperation operation, int depth)
	{
		if (operation == null || depth > 4)
		{
			return;
		}
		IParentOperation parentOperation = operation.TryCast<IParentOperation>();
		if (parentOperation != null && parentOperation.InternalOperation != null)
		{
			MarkOperationItemsSearched(search, parentOperation.InternalOperation, depth + 1);
		}
		try
		{
			MarkOperationContainersSearched(search, operation);
			IOneItemOperation oneItemOperation = operation.TryCast<IOneItemOperation>();
			if (oneItemOperation != null)
			{
				if (IsOwnItemAddress(oneItemOperation.From1))
				{
					MarkSearchedTree(search, oneItemOperation.Item1);
				}
				MarkReceivingContainerSearched(search, oneItemOperation.To1);
			}
			ITwoItemOperation twoItemOperation = operation.TryCast<ITwoItemOperation>();
			if (twoItemOperation != null)
			{
				if (IsOwnItemAddress(twoItemOperation.From2))
				{
					MarkSearchedTree(search, twoItemOperation.Item2);
				}
				MarkReceivingContainerSearched(search, twoItemOperation.To2);
			}
		}
		catch (Exception ex)
		{
			FikaGlobals.LogWarning($"{ID} - could not read the items of operation {operation.Id} ({operation.GetIl2CppType().Name}): {ex.Message}", "MarkOperationItemsSearched");
		}
	}

	private void MarkOperationContainersSearched(IPlayerSearchController search, EFT.InventoryLogic.Operations.AbstractOperation operation)
	{
		Il2CppSystem.Collections.Generic.IEnumerable<Item> items = operation.Items;
		if (items != null)
		{
			foreach (Item item in items)
			{
				MarkOwnContainerSearched(search, item);
			}
		}
		IMultipleItemsOperation multipleItemsOperation = operation.TryCast<IMultipleItemsOperation>();
		if (multipleItemsOperation == null)
		{
			return;
		}
		Il2CppSystem.Collections.Generic.IEnumerable<Item> items2 = multipleItemsOperation.Items;
		if (items2 == null)
		{
			return;
		}
		foreach (Item item2 in items2)
		{
			MarkOwnContainerSearched(search, item2);
		}
	}

	private void MarkOwnContainerSearched(IPlayerSearchController search, Item item)
	{
		if (item == null)
		{
			return;
		}
		SearchableItem searchableItem = item.TryCast<SearchableItem>();
		if ((object)searchableItem == null)
		{
			return;
		}
		try
		{
			if (!TryFindOwnSearchableContainer(searchableItem.CurrentAddress, out var _))
			{
				return;
			}
		}
		catch (Exception ex)
		{
			FikaGlobals.LogWarning($"{ID} - could not resolve the container {searchableItem.Id}: {ex.Message}", "MarkOwnContainerSearched");
			return;
		}
		MarkContainerSearched(search, searchableItem);
	}

	private void MarkReceivingContainerSearched(IPlayerSearchController search, ItemAddress destination)
	{
		if (!(destination == null) && TryFindOwnSearchableContainer(destination, out var container) && !(container == null))
		{
			MarkContainerSearched(search, container);
		}
	}

	private void MarkSearchedTree(IPlayerSearchController search, Item item)
	{
		if (item == null)
		{
			return;
		}
		foreach (Item allItem in item.GetAllItems())
		{
			if (allItem != null)
			{
				SearchableItem searchableItem = allItem.TryCast<SearchableItem>();
				if ((object)searchableItem != null)
				{
					MarkContainerSearched(search, searchableItem);
				}
			}
		}
	}

	private void MarkContainerSearched(IPlayerSearchController search, SearchableItem container)
	{
		if (container == null)
		{
			return;
		}
		try
		{
			if (!search.ContainsUnknownItems(container))
			{
				search.SetItemAsSearched(container);
			}
		}
		catch (Exception ex)
		{
			FikaGlobals.LogWarning($"{ID} - could not mark container {container.Id} as searched: {ex.Message}", "MarkContainerSearched");
		}
	}

	private bool IsOwnItemAddress(ItemAddress address)
	{
		SearchableItem container;
		return TryFindOwnSearchableContainer(address, out container);
	}

	private bool TryFindOwnSearchableContainer(ItemAddress address, out SearchableItem container)
	{
		container = null;
		try
		{
			Inventory inventory = Inventory;
			if (address == null || inventory == null)
			{
				return false;
			}
			IContainer container2 = address.Container;
			int num = 0;
			while (container2 != null && num < 32)
			{
				Item parentItem = container2.ParentItem;
				if (parentItem == null)
				{
					break;
				}
				if (IsOwnInventoryRoot(inventory, parentItem))
				{
					return true;
				}
				if (container == null)
				{
					SearchableItem searchableItem = parentItem.TryCast<SearchableItem>();
					if ((object)searchableItem != null)
					{
						container = searchableItem;
					}
				}
				ItemAddress currentAddress = parentItem.CurrentAddress;
				if (!(currentAddress == null))
				{
					container2 = currentAddress.Container;
					num++;
					continue;
				}
				break;
			}
		}
		catch (Exception ex)
		{
			FikaGlobals.LogWarning(ID + " - could not resolve an inventory address of an operation item: " + ex.Message, "TryFindOwnSearchableContainer");
		}
		container = null;
		return false;
	}

	private static bool IsOwnInventoryRoot(Inventory inventory, Item item)
	{
		if (!IsSameItem(item, inventory.Equipment) && !IsSameItem(item, inventory.Stash) && !IsSameItem(item, inventory.QuestRaidItems) && !IsSameItem(item, inventory.QuestStashItems))
		{
			return IsSameItem(item, inventory.SortingTable);
		}
		return true;
	}

	private static bool IsSameItem(Item left, Item right)
	{
		if (left != null && right != null)
		{
			return left.Pointer == right.Pointer;
		}
		return false;
	}

	internal System.Collections.Generic.List<ResyncItemSnapshot> CaptureResyncItems(EFT.InventoryLogic.Operations.AbstractOperation operation)
	{
		System.Collections.Generic.List<ResyncItemSnapshot> list = new System.Collections.Generic.List<ResyncItemSnapshot>();
		try
		{
			IPlayerSearchController playerSearchController = PlayerSearchController;
			if (playerSearchController == null || operation == null)
			{
				return list;
			}
			CaptureResyncItems(playerSearchController, operation, list, new System.Collections.Generic.HashSet<string>(), 0);
		}
		catch (Exception ex)
		{
			FikaGlobals.LogWarning("[SyncDiag] item-mark-failed op=capture item=none stage=capture error=" + ex.Message, "CaptureResyncItems");
		}
		return list;
	}

	private void CaptureResyncItems(IPlayerSearchController search, EFT.InventoryLogic.Operations.AbstractOperation operation, System.Collections.Generic.List<ResyncItemSnapshot> captured, System.Collections.Generic.HashSet<string> seen, int depth)
	{
		if (operation == null || depth > 4)
		{
			return;
		}
		IParentOperation parentOperation = operation.TryCast<IParentOperation>();
		if (parentOperation != null && parentOperation.InternalOperation != null)
		{
			CaptureResyncItems(search, parentOperation.InternalOperation, captured, seen, depth + 1);
		}
		Il2CppSystem.Collections.Generic.IEnumerable<Item> items = operation.Items;
		if (items != null)
		{
			foreach (Item item in items)
			{
				CaptureResyncItem(search, captured, seen, item);
			}
		}
		IMultipleItemsOperation multipleItemsOperation = operation.TryCast<IMultipleItemsOperation>();
		if (multipleItemsOperation != null)
		{
			Il2CppSystem.Collections.Generic.IEnumerable<Item> items2 = multipleItemsOperation.Items;
			if (items2 != null)
			{
				foreach (Item item2 in items2)
				{
					CaptureResyncItem(search, captured, seen, item2);
				}
			}
		}
		IOneItemOperation oneItemOperation = operation.TryCast<IOneItemOperation>();
		if (oneItemOperation != null)
		{
			CaptureResyncItem(search, captured, seen, oneItemOperation.Item1);
		}
		ITwoItemOperation twoItemOperation = operation.TryCast<ITwoItemOperation>();
		if (twoItemOperation != null)
		{
			CaptureResyncItem(search, captured, seen, twoItemOperation.Item2);
		}
	}

	private void CaptureResyncItem(IPlayerSearchController search, System.Collections.Generic.List<ResyncItemSnapshot> captured, System.Collections.Generic.HashSet<string> seen, Item item)
	{
		if (item == null)
		{
			return;
		}
		string id;
		try
		{
			id = item.Id;
		}
		catch (Exception ex)
		{
			FikaGlobals.LogWarning("[SyncDiag] item-mark-failed op=capture item=unknown stage=capture-id error=" + ex.Message, "CaptureResyncItem");
			return;
		}
		if (string.IsNullOrEmpty(id) || !seen.Add(id))
		{
			return;
		}
		bool knownBefore = false;
		bool searchedBefore = false;
		try
		{
			knownBefore = search.IsItemKnown(item, item.Parent);
			SearchableItem searchableItem = item.TryCast<SearchableItem>();
			if ((object)searchableItem != null)
			{
				searchedBefore = search.IsSearched(searchableItem);
			}
		}
		catch (Exception ex2)
		{
			FikaGlobals.LogWarning("[SyncDiag] item-mark-failed op=capture item=" + id + " stage=capture-state error=" + ex2.Message, "CaptureResyncItem");
		}
		captured.Add(new ResyncItemSnapshot(id, item.Pointer, knownBefore, searchedBefore));
	}

	internal bool TryKeepLocalInstances(Inventory snapshot, EFT.InventoryLogic.Operations.AbstractOperation operation, out string reason)
	{
		try
		{
			Inventory inventory = Inventory;
			if (snapshot == null)
			{
				reason = "no-snapshot";
				return false;
			}
			if (inventory == null)
			{
				reason = "no-local-inventory";
				return false;
			}
			if (operation == null)
			{
				reason = "no-operation";
				return false;
			}
			if (!IsPlacementOnlyOperation(operation, 0))
			{
				reason = "operation-not-placement-only";
				return false;
			}
			if (!FingerprintsEqual(inventory, snapshot))
			{
				reason = "structure-differs";
				return false;
			}
			reason = "identical-structure";
			return true;
		}
		catch (Exception ex)
		{
			reason = "keep-check-failed:" + ex.Message;
			return false;
		}
	}

	private static bool IsPlacementOnlyOperation(EFT.InventoryLogic.Operations.AbstractOperation operation, int depth)
	{
		if (operation == null || depth > 4)
		{
			return false;
		}
		IParentOperation parentOperation = operation.TryCast<IParentOperation>();
		if (parentOperation != null && parentOperation.InternalOperation != null)
		{
			return IsPlacementOnlyOperation(parentOperation.InternalOperation, depth + 1);
		}
		if (!(operation.TryCast<MoveOperation>() != null) && !(operation.TryCast<SwapOperation>() != null) && !(operation.TryCast<MergeOperation>() != null) && !(operation.TryCast<SplitOperation>() != null) && !(operation.TryCast<TransferOperation>() != null) && !(operation.TryCast<ThrowOperation>() != null) && !(operation.TryCast<RemoveOperation>() != null) && !(operation.TryCast<LoadMagOperation>() != null))
		{
			return operation.TryCast<UnloadMagOperation>() != null;
		}
		return true;
	}

	private static System.Collections.Generic.Dictionary<string, string> BuildInventoryFingerprint(Inventory inventory)
	{
		System.Collections.Generic.Dictionary<string, string> dictionary = new System.Collections.Generic.Dictionary<string, string>();
		Il2CppSystem.Collections.Generic.IEnumerable<Item> playerItems = inventory.GetPlayerItems();
		if (playerItems == null)
		{
			return dictionary;
		}
		foreach (Item item in playerItems)
		{
			if (!(item == null))
			{
				ItemAddress parent = item.Parent;
				int num = ((!(parent == null)) ? parent.GetHashSum() : 0);
				string id = item.Id;
				InlineArray5<string> buffer = default;
				buffer[0] = num.ToString();
				buffer[1] = ":";
				buffer[2] = item.StackObjectsCount.ToString();
				buffer[3] = ":";
				buffer[4] = item.StringTemplateId;
				dictionary[id] = string.Concat((ReadOnlySpan<string?>)buffer);
			}
		}
		return dictionary;
	}

	private static bool FingerprintsEqual(Inventory left, Inventory right)
	{
		System.Collections.Generic.Dictionary<string, string> dictionary = BuildInventoryFingerprint(left);
		System.Collections.Generic.Dictionary<string, string> dictionary2 = BuildInventoryFingerprint(right);
		if (dictionary.Count != dictionary2.Count)
		{
			return false;
		}
		foreach (System.Collections.Generic.KeyValuePair<string, string> item in dictionary)
		{
			if (!dictionary2.TryGetValue(item.Key, out var value) || value != item.Value)
			{
				return false;
			}
		}
		return true;
	}

	internal void RestoreOperationItemsAfterResync(System.Collections.Generic.List<ResyncItemSnapshot> captured, bool keptLocalInstances, ushort operationId)
	{
		if (captured == null || captured.Count == 0)
		{
			return;
		}
		try
		{
			IPlayerSearchController playerSearchController = PlayerSearchController;
			if (playerSearchController == null)
			{
				return;
			}
			System.Collections.Generic.Dictionary<string, Item> dictionary = new System.Collections.Generic.Dictionary<string, Item>();
			Il2CppSystem.Collections.Generic.IEnumerable<Item> enumerable = Inventory?.GetPlayerItems();
			if (enumerable != null)
			{
				foreach (Item item in enumerable)
				{
					if (item != null && !string.IsNullOrEmpty(item.Id))
					{
						dictionary[item.Id] = item;
					}
				}
			}
			foreach (ResyncItemSnapshot item2 in captured)
			{
				bool flag = dictionary.TryGetValue(item2.Id, out var value) && value != null;
				bool value2 = flag && value.Pointer == item2.Pointer;
				bool value3 = false;
				if (flag)
				{
					try
					{
						playerSearchController.SetItemAsKnown(value, raiseEvents: false);
						SearchableItem searchableItem = value.TryCast<SearchableItem>();
						if ((object)searchableItem != null && (item2.SearchedBefore || IsOwnItemAddress(value.CurrentAddress)))
						{
							MarkContainerSearched(playerSearchController, searchableItem);
						}
						value3 = playerSearchController.IsItemKnown(value, value.Parent);
					}
					catch (Exception ex)
					{
						FikaGlobals.LogWarning($"[SyncDiag] item-mark-failed op={operationId} item={item2.Id} stage=restore error={ex.Message}", "RestoreOperationItemsAfterResync");
					}
				}
				FikaGlobals.LogInfo($"[SyncDiag] op={operationId} item={item2.Id} sameId={flag} sameInstance={value2} knownBefore={item2.KnownBefore} knownAfter={value3} searchedBefore={item2.SearchedBefore} keptInstances={keptLocalInstances}", "RestoreOperationItemsAfterResync");
			}
		}
		catch (Exception ex2)
		{
			FikaGlobals.LogWarning($"[SyncDiag] item-mark-failed op={operationId} item=none stage=restore-all error={ex2.Message}", "RestoreOperationItemsAfterResync");
		}
	}

	internal static int CountSnapshotItems(Inventory inventory)
	{
		try
		{
			Il2CppSystem.Collections.Generic.IEnumerable<Item> enumerable = inventory?.GetPlayerItems();
			if (enumerable == null)
			{
				return 0;
			}
			int num = 0;
			foreach (Item item in enumerable)
			{
				if (item != null)
				{
					num++;
				}
			}
			return num;
		}
		catch (Exception ex)
		{
			FikaGlobals.LogWarning("[SyncDiag] item-mark-failed op=descriptor item=none stage=count error=" + ex.Message, "CountSnapshotItems");
			return -1;
		}
	}
}
