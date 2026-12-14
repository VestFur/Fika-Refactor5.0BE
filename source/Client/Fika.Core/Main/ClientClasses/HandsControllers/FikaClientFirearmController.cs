using System;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using Fika.Core.Main.Components;
using Fika.Core.Main.Players;
using Fika.Core.Main.Utils;
using Fika.Core.Networking.LiteNetLib;
using Fika.Core.Networking.Packets;
using Fika.Core.Networking.Packets.FirearmController;
using Fika.Core.Networking.Packets.FirearmController.SubPackets;
using Fika.Core.Networking.Packets.Player.Common;
using Fika.Core.Networking.Packets.Player.Common.SubPackets;
using Fika.Core.Networking.Pooling;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppSystem;
using Il2CppSystem.Collections.Generic;
using UnityEngine;

namespace Fika.Core.Main.ClientClasses.HandsControllers;

public class FikaClientFirearmController : Player.FirearmController
{
	private class CylinderReloadOperation : ReloadCylinderMagOperation
	{
		private readonly Player.FirearmController controller;

		private readonly FikaClientFirearmController coopClientFirearmController;

		public CylinderReloadOperation(Player.FirearmController controller)
			: this(ClassInjector.DerivedConstructorPointer<CylinderReloadOperation>())
		{
			this.controller = controller;
			coopClientFirearmController = (FikaClientFirearmController)controller;
			ClassInjector.DerivedConstructorBody(this);
			ClassInjector.InvokeBaseConstructor<ReloadCylinderMagOperation>(this, new object[1] { controller });
		}

		public CylinderReloadOperation(nint pointer)
			: base(pointer)
		{
		}

		public override void SetTriggerPressed(bool pressed)
		{
			bool reloadAborted = ReloadAborted;
			NativeBaseCalls.Call38(this, pressed);
			if (ReloadAborted && !reloadAborted)
			{
				coopClientFirearmController.SendAbortReloadPacket(AmmoToLoadIntoMag);
			}
		}

		public override void SwitchToIdle()
		{
			coopClientFirearmController.SendEndReloadPacket(AmmoToLoadIntoMag);
			EndReload();
			NativeBaseCalls.Call39(this);
		}
	}

	private class AmmoPackReloadInternalOneChamberOperation : ReloadInternalMagOperation
	{
		private readonly Player.FirearmController controller;

		private readonly FikaClientFirearmController _coopClientFirearmController;

		public AmmoPackReloadInternalOneChamberOperation(Player.FirearmController controller)
			: this(ClassInjector.DerivedConstructorPointer<AmmoPackReloadInternalOneChamberOperation>())
		{
			this.controller = controller;
			_coopClientFirearmController = (FikaClientFirearmController)controller;
			ClassInjector.DerivedConstructorBody(this);
			ClassInjector.InvokeBaseConstructor<ReloadInternalMagOperation>(this, new object[1] { controller });
		}

		public AmmoPackReloadInternalOneChamberOperation(nint pointer)
			: base(pointer)
		{
		}

		public override void SetTriggerPressed(bool pressed)
		{
			bool reloadAborted = ReloadAborted;
			NativeBaseCalls.Call38(this, pressed);
			if (ReloadAborted && !reloadAborted)
			{
				_coopClientFirearmController.SendAbortReloadPacket(AmmoToLoadIntoMag);
			}
		}

		public override void SwitchToIdle()
		{
			_coopClientFirearmController.SendEndReloadPacket(AmmoToLoadIntoMag);
			NativeBaseCalls.Call40(this);
		}
	}

	private class AmmoPackReloadInternalBoltOpenOperation : ReloadInternalMagWithOpenBoltOperation
	{
		private readonly Player.FirearmController controller;

		private readonly FikaClientFirearmController _coopClientFirearmController;

		public AmmoPackReloadInternalBoltOpenOperation(Player.FirearmController controller)
			: this(ClassInjector.DerivedConstructorPointer<AmmoPackReloadInternalBoltOpenOperation>())
		{
			this.controller = controller;
			_coopClientFirearmController = (FikaClientFirearmController)controller;
			ClassInjector.DerivedConstructorBody(this);
			ClassInjector.InvokeBaseConstructor<ReloadInternalMagWithOpenBoltOperation>(this, new object[1] { controller });
		}

		public AmmoPackReloadInternalBoltOpenOperation(nint pointer)
			: base(pointer)
		{
		}

		public override void SetTriggerPressed(bool pressed)
		{
			bool reloadAborted = ReloadAborted;
			NativeBaseCalls.Call38(this, pressed);
			if (ReloadAborted && !reloadAborted)
			{
				_coopClientFirearmController.SendAbortReloadPacket(AmmoToLoadIntoMag);
			}
		}

		public override void SwitchToIdle()
		{
			_coopClientFirearmController.SendEndReloadPacket(AmmoToLoadIntoMag);
			NativeBaseCalls.Call41(this);
		}
	}

	private class DefaultFireOperation : BoltActionFireOperation
	{
		private readonly Player.FirearmController controller;

		private readonly FikaClientFirearmController _coopClientFirearmController;

		private bool _hasSent;

		public DefaultFireOperation(Player.FirearmController controller)
			: this(ClassInjector.DerivedConstructorPointer<DefaultFireOperation>())
		{
			this.controller = controller;
			_coopClientFirearmController = (FikaClientFirearmController)controller;
			ClassInjector.DerivedConstructorBody(this);
			ClassInjector.InvokeBaseConstructor<BoltActionFireOperation>(this, new object[1] { controller });
		}

		public DefaultFireOperation(nint pointer)
			: base(pointer)
		{
		}

		public override void Start()
		{
			NativeBaseCalls.Call42(this);
			SendBoltActionReloadPacket(!Controller.IsTriggerPressed);
		}

		public override void SetTriggerPressed(bool pressed)
		{
			NativeBaseCalls.Call43(this, pressed);
			SendBoltActionReloadPacket(!Controller.IsTriggerPressed);
		}

		public override void SetInventoryOpened(bool opened)
		{
			NativeBaseCalls.Call44(this, opened);
			SendBoltActionReloadPacket(value: true);
		}

		public override void ReloadMag(Magazine magazine, ItemAddress gridItemAddress, Callback finishCallback, Callback startCallback)
		{
			NativeBaseCalls.Call45(this, magazine, gridItemAddress, finishCallback, startCallback);
			SendBoltActionReloadPacket(value: true);
		}

		public override void QuickReloadMag(Magazine magazine, Callback finishCallback, Callback startCallback)
		{
			NativeBaseCalls.Call46(this, magazine, finishCallback, startCallback);
			SendBoltActionReloadPacket(value: true);
		}

		public override void ReloadWithAmmo(AmmoPack ammoPack, Callback finishCallback, Callback startCallback)
		{
			NativeBaseCalls.Call47(this, ammoPack, finishCallback, startCallback);
			SendBoltActionReloadPacket(value: true);
		}

		public override void ReloadCylinderMagazine(AmmoPack ammoPack, Callback finishCallback, Callback startCallback, bool quickReload = false)
		{
			NativeBaseCalls.Call48(this, ammoPack, finishCallback, startCallback, quickReload);
			SendBoltActionReloadPacket(value: true);
		}

		private void SendBoltActionReloadPacket(bool value)
		{
			if (!_hasSent & value)
			{
				_hasSent = true;
				_coopClientFirearmController.SendBoltActionReloadPacket();
			}
		}

		public override void Reset()
		{
			NativeBaseCalls.Call49(this);
			_hasSent = false;
		}
	}

	private sealed class ReloadMagHandler(FikaPlayer fikaPlayer, FikaClientFirearmController coopClientFirearmController, ItemAddress gridItemAddress, Magazine magazine)
	{
		private readonly FikaPlayer _fikaPlayer = fikaPlayer;

		private readonly FikaClientFirearmController _coopClientFirearmController = coopClientFirearmController;

		private readonly ItemAddress _gridItemAddress = gridItemAddress;

		private readonly Magazine _magazine = magazine;

		public void Process(IResult _)
		{
			if (_fikaPlayer.HealthController.IsAlive)
			{
				_coopClientFirearmController._packet.Type = EFirearmSubPacketType.ReloadMag;
				_coopClientFirearmController._packet.SubPacket = Fika.Core.Networking.Packets.FirearmController.SubPackets.ReloadMagPacket.FromValue(_magazine.Id, _gridItemAddress);
				_fikaPlayer.PacketSender.NetworkManager.SendNetReusable(ref _coopClientFirearmController._packet, DeliveryMethod.ReliableOrdered, broadcast: true);
			}
		}
	}

	private sealed class ReloadCylinderMagazineHandler(FikaPlayer fikaPlayer, FikaClientFirearmController coopClientFirearmController, bool quickReload, string[] ammoIds, List<int> shellsIndexes, CylinderMagazine cylinderMagazine)
	{
		private readonly FikaPlayer _fikaPlayer = fikaPlayer;

		private readonly FikaClientFirearmController _coopClientFirearmController = coopClientFirearmController;

		public readonly bool QuickReload = quickReload;

		private readonly string[] _ammoIds = ammoIds;

		public readonly List<int> ShellsIndexes = shellsIndexes;

		private readonly CylinderMagazine _cylinderMagazine = cylinderMagazine;

		public void Process(IResult _)
		{
			if (_fikaPlayer.HealthController.IsAlive)
			{
				_coopClientFirearmController._packet.Type = EFirearmSubPacketType.CylinderMag;
				_coopClientFirearmController._packet.SubPacket = CylinderMagPacket.FromValue(EReloadWithAmmoStatus.StartReload, _cylinderMagazine.CurrentCamoraIndex, 0, changed: true, _coopClientFirearmController.Item.CylinderHammerClosed, _ammoIds);
				_fikaPlayer.PacketSender.NetworkManager.SendNetReusable(ref _coopClientFirearmController._packet, DeliveryMethod.ReliableOrdered, broadcast: true);
			}
		}
	}

	private sealed class ReloadBarrelsHandler(FikaPlayer fikaPlayer, FikaClientFirearmController coopClientFirearmController, ItemAddress placeToPutContainedAmmoMagazine, AmmoPack ammoPack)
	{
		private readonly FikaPlayer _fikaPlayer = fikaPlayer;

		private readonly FikaClientFirearmController _coopClientFirearmController = coopClientFirearmController;

		private readonly ItemAddress _placeToPutContainedAmmoMagazine = placeToPutContainedAmmoMagazine;

		private readonly AmmoPack _ammoPack = ammoPack;

		public void Process(IResult _)
		{
			if (_fikaPlayer.HealthController.IsAlive)
			{
				_coopClientFirearmController._packet.Type = EFirearmSubPacketType.ReloadBarrels;
				_coopClientFirearmController._packet.SubPacket = ReloadBarrelsPacket.FromValue(_ammoPack.GetReloadingAmmoIds(), _placeToPutContainedAmmoMagazine);
				_fikaPlayer.PacketSender.NetworkManager.SendNetReusable(ref _coopClientFirearmController._packet, DeliveryMethod.ReliableOrdered, broadcast: true);
			}
		}
	}

	private sealed class ReloadWithAmmoHandler(FikaPlayer fikaPlayer, FikaClientFirearmController coopClientFirearmController, string[] ammoIds)
	{
		private readonly FikaPlayer _fikaPlayer = fikaPlayer;

		private readonly FikaClientFirearmController _coopClientFirearmController = coopClientFirearmController;

		private readonly string[] _ammoIds = ammoIds;

		public void Process(IResult _)
		{
			if (_fikaPlayer.HealthController.IsAlive)
			{
				_coopClientFirearmController._packet.Type = EFirearmSubPacketType.ReloadWithAmmo;
				_coopClientFirearmController._packet.SubPacket = ReloadWithAmmoPacket.FromValue(EReloadWithAmmoStatus.StartReload, 0, _ammoIds);
				_fikaPlayer.PacketSender.NetworkManager.SendNetReusable(ref _coopClientFirearmController._packet, DeliveryMethod.ReliableOrdered, broadcast: true);
			}
		}
	}

	protected FikaPlayer _fikaPlayer;

	protected WeaponPacket _packet;

	private bool _isClient;

	protected bool _isGrenadeLauncher;

	public FikaClientFirearmController(nint pointer)
		: base(pointer)
	{
		ClassInjector.InvokeBaseConstructor<Player.FirearmController>(this, System.Array.Empty<object>());
	}

	public FikaClientFirearmController()
		: this(ClassInjector.DerivedConstructorPointer<FikaClientFirearmController>())
	{
		ClassInjector.DerivedConstructorBody(this);
	}

	public static FikaClientFirearmController Create(FikaPlayer player, Weapon weapon)
	{
		FikaClientFirearmController fikaClientFirearmController = Player.FirearmController.CreateController<FikaClientFirearmController>(player, weapon);
		fikaClientFirearmController._fikaPlayer = player;
		fikaClientFirearmController._isClient = FikaBackendUtils.IsClient;
		fikaClientFirearmController._isGrenadeLauncher = weapon.IsGrenadeLauncher;
		fikaClientFirearmController._packet = new WeaponPacket
		{
			NetId = player.NetId
		};
		return fikaClientFirearmController;
	}

	public void SendLightStates(LightStatesPacket packet)
	{
		_packet.Type = EFirearmSubPacketType.ToggleLightStates;
		_packet.SubPacket = packet;
		_fikaPlayer.PacketSender.NetworkManager.SendNetReusable(ref _packet, DeliveryMethod.ReliableOrdered, broadcast: true);
	}

	public override void CompassStateHandler(bool isActive)
	{
		NativeBaseCalls.Call8(this, isActive);
	}

	public void SendCompassState(CompassChangePacket packet)
	{
		_packet.Type = EFirearmSubPacketType.CompassChange;
		_packet.SubPacket = packet;
		_fikaPlayer.PacketSender.NetworkManager.SendNetReusable(ref _packet, DeliveryMethod.ReliableOrdered, broadcast: true);
	}

	public override void Destroy()
	{
		_packet = null;
		try
		{
			NativeBaseCalls.Call9(this);
		}
		catch (System.Exception ex)
		{
			FikaGlobals.LogWarning("[Destroy] the firearm controller's base Destroy threw while the world was being torn down (the animator is most likely already gone): " + ex.GetType().Name, "Destroy");
		}
	}

	public override void SetWeaponOverlapValue(float overlap)
	{
		NativeBaseCalls.Call10(this, overlap);
		_fikaPlayer.ObservedOverlap = overlap;
	}

	public override void WeaponOverlapping()
	{
		NativeBaseCalls.Call11(this);
		_fikaPlayer.LeftStanceDisabled = DisableLeftStanceByOverlap;
	}

	public override Dictionary<Il2CppSystem.Type, OperationFactoryDelegate> GetOperationFactoryDelegates()
	{
		Dictionary<Il2CppSystem.Type, OperationFactoryDelegate> dictionary = NativeBaseCalls.Call12(this);
		dictionary[Il2CppType.Of<ReloadInternalMagBase>()] = (System.Func<Player.ObjectInHandsOperation>)Weapon1;
		dictionary[Il2CppType.Of<ReloadCylinderMagOperation>()] = (System.Func<Player.ObjectInHandsOperation>)Weapon2;
		dictionary[Il2CppType.Of<FireOperation>()] = (System.Func<Player.ObjectInHandsOperation>)Weapon3;
		return dictionary;
	}

	public override void OnPlayerDead()
	{
		if (IsAiming)
		{
			SetAim(value: false);
		}
		NativeBaseCalls.Call13(this);
	}

	public override bool CanStartReload(bool checkWeaponMalfunctions = true)
	{
		if (_isClient)
		{
			if (!_fikaPlayer.WaitingForCallback)
			{
				return NativeBaseCalls.Call14(this, checkWeaponMalfunctions);
			}
			return false;
		}
		return NativeBaseCalls.Call14(this, checkWeaponMalfunctions);
	}

	public override bool CanPressTrigger()
	{
		if (_isClient)
		{
			if (!_fikaPlayer.WaitingForCallback)
			{
				return NativeBaseCalls.Call15(this);
			}
			return false;
		}
		return NativeBaseCalls.Call15(this);
	}

	public override void FastForwardCurrentOutdatedState()
	{
		FirearmOperation currentOperation = CurrentOperation;
		if (!(currentOperation == null) && currentOperation.IsOutdate())
		{
			NativeBaseCalls.Call119(this);
			_fikaPlayer.CommonPacket.Type = ECommonSubPacketType.FastForwardOutdated;
			_fikaPlayer.CommonPacket.SubPacket = FastForwardOutdatedPacket.FromValue();
			_fikaPlayer.PacketSender.NetworkManager.SendNetReusable(ref _fikaPlayer.CommonPacket, DeliveryMethod.ReliableOrdered, broadcast: true);
		}
	}

	public Player.ObjectInHandsOperation Weapon1()
	{
		if (Item.ReloadMode == Weapon.EReloadMode.InternalMagazine && Item.Chambers.Length == 0)
		{
			return new AmmoPackReloadInternalOneChamberOperation(this);
		}
		if (Item.MustBoltBeOpennedForInternalReload)
		{
			return new AmmoPackReloadInternalBoltOpenOperation(this);
		}
		return new AmmoPackReloadInternalOneChamberOperation(this);
	}

	public Player.ObjectInHandsOperation Weapon2()
	{
		return new CylinderReloadOperation(this);
	}

	public Player.ObjectInHandsOperation Weapon3()
	{
		if (Item.TryCast<RocketLauncher>() != null)
		{
			return new RocketLauncherFire(this);
		}
		if (Item.IsFlareGun)
		{
			return new FlareGunFire(this);
		}
		if (Item.IsOneOff)
		{
			return new OneOffGunFire(this);
		}
		if (Item.ReloadMode == Weapon.EReloadMode.OnlyBarrel)
		{
			return new FireOnlyBarrelFireOperation(this);
		}
		if (Item.TryCast<Revolver>() != null)
		{
			return new FireCylinderMagOperation(this);
		}
		if (!Item.BoltAction)
		{
			return new FireOperation(this);
		}
		return new DefaultFireOperation(this);
	}

	public override bool ToggleBipod()
	{
		bool flag = NativeBaseCalls.Call16(this);
		if (flag)
		{
			_packet.Type = EFirearmSubPacketType.ToggleBipod;
			_fikaPlayer.PacketSender.NetworkManager.SendNetReusable(ref _packet, DeliveryMethod.ReliableOrdered, broadcast: true);
		}
		return flag;
	}

	public override bool CheckChamber()
	{
		bool flag = NativeBaseCalls.Call17(this);
		if (flag)
		{
			_packet.Type = EFirearmSubPacketType.CheckChamber;
			_fikaPlayer.PacketSender.NetworkManager.SendNetReusable(ref _packet, DeliveryMethod.ReliableOrdered, broadcast: true);
		}
		return flag;
	}

	public override bool CheckAmmo()
	{
		bool flag = NativeBaseCalls.Call18(this);
		if (flag)
		{
			_packet.Type = EFirearmSubPacketType.CheckAmmo;
			_fikaPlayer.PacketSender.NetworkManager.SendNetReusable(ref _packet, DeliveryMethod.ReliableOrdered, broadcast: true);
		}
		return flag;
	}

	public override bool ChangeFireMode(Weapon.EFireMode fireMode)
	{
		if (Destroyed)
		{
			return false;
		}
		bool flag = NativeBaseCalls.Call19(this, fireMode);
		if (flag)
		{
			_packet.Type = EFirearmSubPacketType.ChangeFireMode;
			_packet.SubPacket = ChangeFireModePacket.FromValue(fireMode);
			_fikaPlayer.PacketSender.NetworkManager.SendNetReusable(ref _packet, DeliveryMethod.ReliableOrdered, broadcast: true);
		}
		return flag;
	}

	public override void ChangeAimingMode()
	{
		NativeBaseCalls.Call20(this);
		_packet.Type = EFirearmSubPacketType.ToggleAim;
		_packet.SubPacket = FirearmSubPacketPoolManager.Instance.GetPacket<IPoolSubPacket>(EFirearmSubPacketType.ToggleAim);
		_fikaPlayer.PacketSender.NetworkManager.SendNetReusable(ref _packet, DeliveryMethod.ReliableOrdered, broadcast: true);
	}

	public override void SetAim(bool value)
	{
		bool isAiming = IsAiming;
		bool aimingInterruptedByOverlap = AimingInterruptedByOverlap;
		NativeBaseCalls.Call21(this, value);
		if (IsAiming != isAiming || (aimingInterruptedByOverlap && _fikaPlayer.HealthController.IsAlive))
		{
			_packet.Type = EFirearmSubPacketType.ToggleAim;
			_packet.SubPacket = ToggleAimPacket.FromValue(IsAiming ? Item.AimIndex.Value : (-1));
			_fikaPlayer.PacketSender.NetworkManager.SendNetReusable(ref _packet, DeliveryMethod.ReliableOrdered, broadcast: true);
		}
	}

	public override void AimingChanged(bool newValue)
	{
		NativeBaseCalls.Call22(this, newValue);
		if (!IsAiming && _fikaPlayer.HealthController.IsAlive)
		{
			_packet.Type = EFirearmSubPacketType.ToggleAim;
			_packet.SubPacket = ToggleAimPacket.FromValue(-1);
			_fikaPlayer.PacketSender.NetworkManager.SendNetReusable(ref _packet, DeliveryMethod.ReliableOrdered, broadcast: true);
		}
	}

	public override bool CheckFireMode()
	{
		bool flag = NativeBaseCalls.Call23(this);
		if (flag && _fikaPlayer.HealthController.IsAlive)
		{
			_packet.Type = EFirearmSubPacketType.CheckFireMode;
			_fikaPlayer.PacketSender.NetworkManager.SendNetReusable(ref _packet, DeliveryMethod.ReliableOrdered, broadcast: true);
		}
		return flag;
	}

	public override void DryShot(int chamberIndex = 0, bool underbarrelShot = false)
	{
		NativeBaseCalls.Call24(this, chamberIndex, underbarrelShot);
		_packet.Type = EFirearmSubPacketType.ShotInfo;
		_packet.SubPacket = ShotInfoPacket.FromDryShot(chamberIndex, underbarrelShot, EShotType.DryFire);
		_fikaPlayer.PacketSender.NetworkManager.SendNetReusable(ref _packet, DeliveryMethod.ReliableOrdered, broadcast: true);
	}

	public override bool ExamineWeapon()
	{
		bool flag = NativeBaseCalls.Call25(this);
		if (flag && _fikaPlayer.HealthController.IsAlive)
		{
			_packet.Type = EFirearmSubPacketType.ExamineWeapon;
			_fikaPlayer.PacketSender.NetworkManager.SendNetReusable(ref _packet, DeliveryMethod.ReliableOrdered, broadcast: true);
		}
		return flag;
	}

	internal void SendInitiatedShot(IWeapon weapon, Ammo ammo, Vector3 shotPosition, Vector3 shotDirection, Vector3 fireportPosition, int chamberIndex, float overheat)
	{
		EShotType shotType = EShotType.Unknown;
		switch (weapon.MalfState.State)
		{
		case Weapon.EMalfunctionState.None:
			shotType = EShotType.RegularShot;
			break;
		case Weapon.EMalfunctionState.Misfire:
			shotType = EShotType.Misfire;
			break;
		case Weapon.EMalfunctionState.Jam:
			shotType = EShotType.JamedShot;
			break;
		case Weapon.EMalfunctionState.HardSlide:
			shotType = EShotType.HardSlidedShot;
			break;
		case Weapon.EMalfunctionState.SoftSlide:
			shotType = EShotType.SoftSlidedShot;
			break;
		case Weapon.EMalfunctionState.Feed:
			shotType = EShotType.Feed;
			break;
		}
		_packet.Type = EFirearmSubPacketType.ShotInfo;
		_packet.SubPacket = ShotInfoPacket.FromShot(shotPosition, shotDirection, ammo.TemplateId, overheat, weapon.MalfState.LastShotOverheat, weapon.MalfState.LastShotTime, Weapon.Repairable.Durability, chamberIndex, Weapon.IsUnderBarrelDeviceActive || _isGrenadeLauncher, weapon.MalfState.SlideOnOverheatReached, shotType);
		_fikaPlayer.PacketSender.NetworkManager.SendNetReusable(ref _packet, DeliveryMethod.ReliableOrdered, broadcast: true);
		_fikaPlayer.StatisticsManager.OnShot(Weapon, ammo);
	}

	public override void QuickReloadMag(Magazine magazine, Callback callback)
	{
		if (CanStartReload() && CurrentOperation != null && magazine != null)
		{
			NativeBaseCalls.Call26(this, magazine, callback);
			_packet.Type = EFirearmSubPacketType.QuickReloadMag;
			_packet.SubPacket = QuickReloadMagPacket.FromValue(magazine.Id, reload: true);
			_fikaPlayer.PacketSender.NetworkManager.SendNetReusable(ref _packet, DeliveryMethod.ReliableOrdered, broadcast: true);
		}
		else
		{
			callback?.Fail("Can't start QuickReloadMag");
		}
	}

	public override void ReloadBarrels(AmmoPack ammoPack, ItemAddress placeToPutContainedAmmoMagazine, Callback callback)
	{
		if (CanStartReload() && CurrentOperation != null && ammoPack != null && ammoPack.AmmoCount > 0)
		{
			ReloadBarrelsHandler reloadBarrelsHandler = new ReloadBarrelsHandler(_fikaPlayer, this, placeToPutContainedAmmoMagazine, ammoPack);
			CurrentOperation.ReloadBarrels(ammoPack, placeToPutContainedAmmoMagazine, callback, (System.Action<IResult>)reloadBarrelsHandler.Process);
		}
		else
		{
			callback?.Fail("Can't start ReloadBarrels");
		}
	}

	public override void ReloadCylinderMagazine(AmmoPack ammoPack, Callback callback, bool quickReload = false)
	{
		if (!Blindfire)
		{
			if (ammoPack == null || CurrentOperation == null || Item.GetCurrentMagazine() == null)
			{
				callback?.Fail("Cannot start ReloadCylinderMagazine");
			}
			else if (CanStartReload() && CurrentOperation != null)
			{
				ReloadCylinderMagazineHandler reloadCylinderMagazineHandler = new ReloadCylinderMagazineHandler(_fikaPlayer, this, quickReload, ammoPack.GetReloadingAmmoIds(), new List<int>(), Item.GetCurrentMagazine().Cast<CylinderMagazine>());
				Weapon.GetShellsIndexes(reloadCylinderMagazineHandler.ShellsIndexes);
				CurrentOperation.ReloadCylinderMagazine(ammoPack, callback, (System.Action<IResult>)reloadCylinderMagazineHandler.Process, reloadCylinderMagazineHandler.QuickReload);
			}
			else
			{
				callback?.Fail("Can't start ReloadCylinderMagazine");
			}
		}
	}

	public override void ReloadGrenadeLauncher(AmmoPack ammoPack, Callback callback)
	{
		if (CanStartReload(checkWeaponMalfunctions: false) && CurrentOperation != null && ammoPack != null)
		{
			Il2CppStringArray reloadingAmmoIds = ammoPack.GetReloadingAmmoIds();
			_packet.Type = EFirearmSubPacketType.ReloadLauncher;
			_packet.SubPacket = ReloadLauncherPacket.FromValue(reload: true, reloadingAmmoIds);
			_fikaPlayer.PacketSender.NetworkManager.SendNetReusable(ref _packet, DeliveryMethod.ReliableOrdered, broadcast: true);
			CurrentOperation.ReloadGrenadeLauncher(ammoPack, callback);
		}
		else
		{
			callback?.Fail("Can't start ReloadGrenadeLauncher");
		}
	}

	public override void ReloadMag(Magazine magazine, ItemAddress itemAddress, Callback callback)
	{
		if (CanStartReload() && !Blindfire && !(CurrentOperation == null) && !(magazine == null))
		{
			_player.MovementContext.PlayerAnimator.AnimatedInteractions.ForceStopInteractions();
			if (!_player.MovementContext.PlayerAnimator.AnimatedInteractions.IsInteractionPlaying)
			{
				ReloadMagHandler reloadMagHandler = new ReloadMagHandler(_fikaPlayer, this, itemAddress, magazine);
				CurrentOperation.ReloadMag(magazine, itemAddress, callback, (System.Action<IResult>)reloadMagHandler.Process);
			}
			else
			{
				callback?.Fail("Can't start ReloadMag");
			}
		}
	}

	public override void ReloadWithAmmo(AmmoPack ammoPack, Callback callback)
	{
		if (ammoPack == null || Item.GetCurrentMagazine() == null || CurrentOperation == null)
		{
			callback?.Fail("Cannot start ReloadWithAmmo");
		}
		else if (CanStartReload())
		{
			if (Item.TryCast<Revolver>() != null)
			{
				ReloadCylinderMagazine(ammoPack, callback);
				return;
			}
			ReloadWithAmmoHandler reloadWithAmmoHandler = new ReloadWithAmmoHandler(_fikaPlayer, this, ammoPack.GetReloadingAmmoIds());
			CurrentOperation.ReloadWithAmmo(ammoPack, callback, (System.Action<IResult>)reloadWithAmmoHandler.Process);
		}
		else
		{
			callback?.Fail("Can't start ReloadWithAmmo");
		}
	}

	public override bool SetLightsState(Il2CppReferenceArray<LightsState> lightsStates, bool force = false, bool animated = true)
	{
		if (CurrentOperation != null && (force || CurrentOperation.CanChangeLightState(lightsStates)))
		{
			_packet.Type = EFirearmSubPacketType.ToggleLightStates;
			_packet.SubPacket = LightStatesPacket.FromValue(lightsStates.Length, lightsStates);
			_fikaPlayer.PacketSender.NetworkManager.SendNetReusable(ref _packet, DeliveryMethod.ReliableOrdered, broadcast: true);
		}
		return NativeBaseCalls.Call27(this, lightsStates, force, animated);
	}

	public override void SetScopeMode(Il2CppReferenceArray<ScopeState> scopeStates)
	{
		SendScopeStates(scopeStates);
		NativeBaseCalls.Call28(this, scopeStates);
	}

	public override void OpticCalibrationSwitchUp(Il2CppReferenceArray<ScopeState> scopeStates)
	{
		SendScopeStates(scopeStates);
		NativeBaseCalls.Call29(this, scopeStates);
	}

	public override void OpticCalibrationSwitchDown(Il2CppReferenceArray<ScopeState> scopeStates)
	{
		SendScopeStates(scopeStates);
		NativeBaseCalls.Call30(this, scopeStates);
	}

	private void SendScopeStates(Il2CppReferenceArray<ScopeState> scopeStates)
	{
		if (!(CurrentOperation == null) && CurrentOperation.CanChangeScopeStates(scopeStates))
		{
			_packet.Type = EFirearmSubPacketType.ToggleScopeStates;
			_packet.SubPacket = ScopeStatesPacket.FromValue(scopeStates.Length, scopeStates);
			_fikaPlayer.PacketSender.NetworkManager.SendNetReusable(ref _packet, DeliveryMethod.ReliableOrdered, broadcast: true);
		}
	}

	public override void SmoothScopeZoomValueChanged(SightComponent sightComponent, float scopeZoomValue)
	{
		NativeBaseCalls.Call118(this, sightComponent, scopeZoomValue);
		if (!(sightComponent == null) && sightComponent.ScopesCount != 0)
		{
			Item item = sightComponent.Item;
			if (!(item == null))
			{
				_packet.Type = EFirearmSubPacketType.ToggleScopeStates;
				_packet.SubPacket = ScopeStatesPacket.FromZoom(item.Id, sightComponent.SelectedScope, scopeZoomValue);
				_fikaPlayer.PacketSender.NetworkManager.SendNetReusable(ref _packet, DeliveryMethod.ReliableOrdered, broadcast: true);
			}
		}
	}

	public override void ShotMisfired(Ammo ammo, Weapon.EMalfunctionState malfunctionState, float overheat)
	{
		EShotType shotType = EShotType.Unknown;
		switch (malfunctionState)
		{
		case Weapon.EMalfunctionState.Misfire:
			shotType = EShotType.Misfire;
			break;
		case Weapon.EMalfunctionState.Jam:
			shotType = EShotType.JamedShot;
			break;
		case Weapon.EMalfunctionState.HardSlide:
			shotType = EShotType.HardSlidedShot;
			break;
		case Weapon.EMalfunctionState.SoftSlide:
			shotType = EShotType.SoftSlidedShot;
			break;
		case Weapon.EMalfunctionState.Feed:
			shotType = EShotType.Feed;
			break;
		}
		_packet.Type = EFirearmSubPacketType.ShotInfo;
		_packet.SubPacket = ShotInfoPacket.FromMisfire(ammo.TemplateId, overheat, shotType);
		_fikaPlayer.PacketSender.NetworkManager.SendNetReusable(ref _packet, DeliveryMethod.ReliableOrdered, broadcast: true);
		NativeBaseCalls.Call31(this, ammo, malfunctionState, overheat);
	}

	public override bool ToggleLauncher(Il2CppSystem.Action callback = null)
	{
		bool flag = NativeBaseCalls.Call32(this, callback ?? FikaGlobals.EmptyNativeAction);
		if (flag)
		{
			_packet.Type = EFirearmSubPacketType.ToggleLauncher;
			_fikaPlayer.PacketSender.NetworkManager.SendNetReusable(ref _packet, DeliveryMethod.ReliableOrdered, broadcast: true);
		}
		return flag;
	}

	public override void Loot(bool p)
	{
		NativeBaseCalls.Call33(this, p);
		_packet.Type = EFirearmSubPacketType.Loot;
		_fikaPlayer.PacketSender.NetworkManager.SendNetReusable(ref _packet, DeliveryMethod.ReliableOrdered, broadcast: true);
	}

	public override void SetInventoryOpened(bool opened)
	{
		NativeBaseCalls.Call34(this, opened);
		_packet.Type = EFirearmSubPacketType.ToggleInventory;
		_packet.SubPacket = ToggleInventoryPacket.FromValue(opened);
		_fikaPlayer.PacketSender.NetworkManager.SendNetReusable(ref _packet, DeliveryMethod.ReliableOrdered, broadcast: true);
	}

	public override void ChangeLeftStance()
	{
		NativeBaseCalls.Call35(this);
		_packet.Type = EFirearmSubPacketType.LeftStanceChange;
		_packet.SubPacket = LeftStanceChangePacket.FromValue(_fikaPlayer.MovementContext.LeftStanceEnabled);
		_fikaPlayer.PacketSender.NetworkManager.SendNetReusable(ref _packet, DeliveryMethod.ReliableOrdered, broadcast: true);
	}

	public override void SendStartOneShotFire()
	{
		_packet.Type = EFirearmSubPacketType.FlareShot;
		_packet.SubPacket = FlareShotPacket.FromValue(default, default, null, startOneShotFire: true);
		_fikaPlayer.PacketSender.NetworkManager.SendNetReusable(ref _packet, DeliveryMethod.ReliableOrdered, broadcast: true);
	}

	public override void CreateFlareShot(Ammo flareItem, Vector3 shotPosition, Vector3 forward)
	{
		_packet.Type = EFirearmSubPacketType.FlareShot;
		_packet.SubPacket = FlareShotPacket.FromValue(shotPosition, forward, flareItem.TemplateId, startOneShotFire: false);
		_fikaPlayer.PacketSender.NetworkManager.SendNetReusable(ref _packet, DeliveryMethod.ReliableOrdered, broadcast: true);
		NativeBaseCalls.Call36(this, flareItem, shotPosition, forward);
		FikaFlareExfil.OnLocalFlareShot(flareItem, shotPosition);
	}

	public override void CreateRocketShot(Ammo rocketItem, Vector3 shotPosition, Vector3 forward, Transform smokeport = null)
	{
		_packet.Type = EFirearmSubPacketType.RocketShot;
		_packet.SubPacket = RocketShotPacket.FromValue(shotPosition, forward, rocketItem.TemplateId);
		_fikaPlayer.PacketSender.NetworkManager.SendNetReusable(ref _packet, DeliveryMethod.ReliableOrdered, broadcast: true);
		NativeBaseCalls.Call37(this, rocketItem, shotPosition, forward, smokeport);
	}

	private void SendAbortReloadPacket(int amount)
	{
		_packet.Type = EFirearmSubPacketType.ReloadWithAmmo;
		_packet.SubPacket = ReloadWithAmmoPacket.FromValue(EReloadWithAmmoStatus.AbortReload, amount);
		_fikaPlayer.PacketSender.NetworkManager.SendNetReusable(ref _packet, DeliveryMethod.ReliableOrdered, broadcast: true);
	}

	public override void RollCylinder(bool rollToZeroCamora)
	{
		if (!Blindfire && !IsAiming)
		{
			_packet.Type = EFirearmSubPacketType.RollCylinder;
			_packet.SubPacket = Fika.Core.Networking.Packets.FirearmController.SubPackets.RollCylinderPacket.FromValue(rollToZeroCamora);
			_fikaPlayer.PacketSender.NetworkManager.SendNetReusable(ref _packet, DeliveryMethod.ReliableOrdered, broadcast: true);
			CurrentOperation?.RollCylinder(null, rollToZeroCamora);
		}
	}

	private void SendEndReloadPacket(int amount)
	{
		if (_fikaPlayer.HealthController.IsAlive)
		{
			_packet.Type = EFirearmSubPacketType.ReloadWithAmmo;
			_packet.SubPacket = ReloadWithAmmoPacket.FromValue(EReloadWithAmmoStatus.EndReload, amount);
			_fikaPlayer.PacketSender.NetworkManager.SendNetReusable(ref _packet, DeliveryMethod.ReliableOrdered, broadcast: true);
		}
	}

	private void SendBoltActionReloadPacket()
	{
		_packet.Type = EFirearmSubPacketType.ReloadBoltAction;
		_fikaPlayer.PacketSender.NetworkManager.SendNetReusable(ref _packet, DeliveryMethod.ReliableOrdered, broadcast: true);
	}
}
