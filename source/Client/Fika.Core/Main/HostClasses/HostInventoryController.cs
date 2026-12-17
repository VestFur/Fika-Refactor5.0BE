using System;
using System.Threading.Tasks;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using EFT.InventoryLogic.Operations;
using EFT.Settings;
using EFT.UI;
using Fika.Core.Main.BaseClasses;
using Fika.Core.Main.Players;
using Fika.Core.Main.Utils;
using Fika.Core.Networking;
using Fika.Core.Networking.LiteNetLib;
using Fika.Core.Networking.Packets;
using Fika.Core.Networking.Packets.Generic.SubPackets;
using Fika.Core.Networking.Packets.World;
using Fika.Core.Networking.Pooling;
using Il2CppInterop.Runtime.Injection;

namespace Fika.Core.Main.HostClasses;

public sealed class HostInventoryController : BaseInventoryController
{
	private readonly Player _player;

	private readonly HostInventoryOperationHandlerPool _hostInventoryOperationHandlerPool;

	public FikaPlayer FikaPlayer { get; }

	public override bool HasDiscardLimits => false;

	public override IPlayerSearchController PlayerSearchController { get; }

	public HostInventoryController(nint pointer)
		: base(pointer)
	{
	}

	public HostInventoryController(Player player, Profile profile, bool examined, bool strictSync)
		: base(ClassInjector.DerivedConstructorPointer<HostInventoryController>(), player, profile, examined, strictSync)
	{
		_player = player;
		FikaPlayer = player.TryCast<FikaPlayer>() ?? throw new InvalidOperationException("Host inventory controller received a non-Fika player");
		PlayerSearchController = new ActiveSearchController(profile, this);
		_hostInventoryOperationHandlerPool = new HostInventoryOperationHandlerPool(8, HostInventoryOperationHandler.CreateInstance);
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
			FikaSingleton<FikaClient>.Instance.SendData(ref packet, DeliveryMethod.ReliableOrdered);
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
			RunHostOperation(operation, callback);
		}
		catch (Exception ex)
		{
			FikaGlobals.LogError($"[LootFix] host-operation threw class={operation?.GetIl2CppType().Name} id={operation?.Id}: {ex}", "HandleOperation");
			try
			{
				callback?.Fail("host operation failed: " + ex.Message, 1);
			}
			catch
			{
			}
			try
			{
				NativeInteractionRelease.Release(_player, "host-operation-exception");
			}
			catch
			{
			}
		}
	}

	public HostInventoryOperationHandler GetHandler()
	{
		return _hostInventoryOperationHandlerPool.Get();
	}

	public void ReturnHandler(HostInventoryOperationHandler handler)
	{
		_hostInventoryOperationHandlerPool.ReturnHandler(handler);
	}

	private void RunHostOperation(EFT.InventoryLogic.Operations.AbstractOperation operation, Callback callback)
	{
		if (operation.TryCast<BaseQuestOperation>() != null)
		{
			NativeBaseCalls.Call3(this, operation, callback);
			return;
		}
		if (QuestOperations.IsLocalOnly(operation, out var detail))
		{
			FikaGlobals.LogInfo($"[QuestOp] {operation.GetIl2CppType().Name} executed locally on the host ({detail}); " + "not relayed", "RunHostOperation");
			NativeBaseCalls.Call3(this, operation, callback);
			return;
		}
		MoveOperation moveOperation = operation.TryCast<MoveOperation>();
		if ((object)moveOperation != null && moveOperation.Item.QuestItem)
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
		if (operation.TryCast<SinglePlayerSearchContentOperation>() != null)
		{
			NativeBaseCalls.Call3(this, operation, callback);
			return;
		}
		if (operation.TryCast<PurchaseTraderServiceOperation>() != null)
		{
			NativeBaseCalls.Call3(this, operation, callback);
			return;
		}
		HostInventoryOperationHandler hostInventoryOperationHandler = _hostInventoryOperationHandlerPool.Get();
		hostInventoryOperationHandler.Set(this, operation, callback);
		HostOperationWatchdog.Track(hostInventoryOperationHandler, operation.GetIl2CppType().Name + "#" + operation.Id);
		TransferExfiltrationPaymentOperation transferExfiltrationPaymentOperation = operation.TryCast<TransferExfiltrationPaymentOperation>();
		if ((object)transferExfiltrationPaymentOperation != null)
		{
			FikaGlobals.LogWarning("[CarExtract] host received a paid-exfiltration payment from " + ((FikaPlayer == null) ? "unknown" : FikaPlayer.ProfileId) + ": point '" + ((transferExfiltrationPaymentOperation._result == null) ? "?" : transferExfiltrationPaymentOperation._result.PointName) + "', operation " + operation.Id, "RunHostOperation");
		}
		bool flag;
		try
		{
			flag = CanExecute(hostInventoryOperationHandler.Operation);
		}
		catch
		{
			hostInventoryOperationHandler.CancelDispatch();
			throw;
		}
		if (!flag)
		{
			FikaGlobals.LogWarning($"[LootDiag] host-refuse player={FikaPlayer?.ProfileId} op={operation.Id} class={operation.GetIl2CppType().Name}", "RunHostOperation");
			try
			{
				hostInventoryOperationHandler.Operation.Dispose();
				NativeInteractionRelease.Release(FikaPlayer, "host-canexecute-failed");
				hostInventoryOperationHandler.Callback?.Fail($"Can't execute {operation}", 1);
				return;
			}
			finally
			{
				hostInventoryOperationHandler.CancelDispatch();
			}
		}
		try
		{
			hostInventoryOperationHandler.SetPendingPacket(InventoryPacket.FromValue(FikaPlayer.NetId, operation));
		}
		catch (Exception ex)
		{
			FikaGlobals.LogWarning($"[LootFix] relay-descriptor-failed class={operation.GetIl2CppType().Name} id={operation.Id}: {ex.GetType().Name}: {ex.Message}", "RunHostOperation");
		}
		bool flag2 = false;
		try
		{
			hostInventoryOperationHandler.Operation.Execute(hostInventoryOperationHandler.HandleResultDelegate);
		}
		catch
		{
			flag2 = true;
			throw;
		}
		finally
		{
			if (flag2 && !hostInventoryOperationHandler.Completed)
			{
				hostInventoryOperationHandler.CancelDispatch();
			}
			else
			{
				hostInventoryOperationHandler.FinishDispatch();
			}
		}
	}

	public override bool HasCultistAmulet(out CultistAmulet amulet)
	{
		amulet = null;
		foreach (Item item in Inventory.GetItemsInSlots(new EquipmentSlot[1] { EquipmentSlot.Pockets }.ToNativeList()).AsManaged())
		{
			CultistAmulet cultistAmulet = item?.TryCast<CultistAmulet>();
			if ((object)cultistAmulet != null)
			{
				amulet = cultistAmulet;
				return true;
			}
		}
		return false;
	}

	public override SearchContentOperation CreateSearchOperation(SearchableItem item)
	{
		return new SinglePlayerSearchContentOperation(GetAndIncrementNextOperationId(), this, PlayerSearchController, Profile, item);
	}

	public void ClearPool()
	{
		_hostInventoryOperationHandlerPool.Dispose();
	}
}
