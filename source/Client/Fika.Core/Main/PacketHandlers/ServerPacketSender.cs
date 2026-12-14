using System;
using System.Threading.Tasks;
using BepInEx.Configuration;
using Comfort.Common;
using EFT;
using EFT.Interactive;
using EFT.UI;
using Fika.Core.Bundles;
using Fika.Core.Main.ClientClasses;
using Fika.Core.Main.ClientClasses.HandsControllers;
using Fika.Core.Main.Factories;
using Fika.Core.Main.FreeCamera;
using Fika.Core.Main.GameMode;
using Fika.Core.Main.Players;
using Fika.Core.Main.Utils;
using Fika.Core.Networking;
using Fika.Core.Networking.LiteNetLib;
using Fika.Core.Networking.LiteNetLib.Utils;
using Fika.Core.Networking.Packets.Generic;
using Fika.Core.Networking.Packets.Generic.SubPackets;
using Fika.Core.Networking.Packets.Player;
using Fika.Core.UI.Custom;
using Il2CppInterop.Runtime.Attributes;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;

namespace Fika.Core.Main.PacketHandlers;

public sealed class ServerPacketSender : MonoBehaviour, IPacketSender
{
	private FikaPlayer _player;

	private int _animHash;

	private float _lastPingTime;

	private float _updateRate;

	private float _updateCount;

	private float _updatesPerTick;

	public bool Enabled { get; set; }

	public bool SendState { get; set; }

	public IFikaNetworkManager NetworkManager { get; set; }

	private bool IsMoving => _player.MovementContext.PlayerAnimator.Animator.GetBool(_animHash);

	private bool CanPing
	{
		get
		{
			//IL_0038: Unknown result type (might be due to invalid IL or missing references)
			//IL_003d: Unknown result type (might be due to invalid IL or missing references)
			//IL_005e: Unknown result type (might be due to invalid IL or missing references)
			if (FikaPlugin.Instance.Settings.UsePingSystem.Value && _player.IsYourPlayer)
			{
				KeyboardShortcut value = FikaPlugin.Instance.Settings.PingButton.Value;
				if (Input.GetKey(value.MainKey) && FikaGlobals.AreModifiersPressed(value) && !MonoBehaviourSingleton<PreloaderUI>.Instance.Console.IsConsoleVisible && Time.unscaledTime - _lastPingTime >= 3f && !FikaChatUIScript.IsActive && FikaSingleton<IFikaGame>.Instantiated && FikaSingleton<IFikaGame>.Instance.GameController.GameInstance.Status == GameStatus.Started)
				{
					return !_player.IsInventoryOpened;
				}
			}
			return false;
		}
	}

	public ServerPacketSender(nint pointer)
		: base(pointer)
	{
	}

	public ServerPacketSender()
		: this(ClassInjector.DerivedConstructorPointer<ServerPacketSender>())
	{
		ClassInjector.DerivedConstructorBody(this);
	}

	public static Task<ServerPacketSender> Create(FikaPlayer player)
	{
		ServerPacketSender serverPacketSender = player.gameObject.AddComponent<ServerPacketSender>();
		serverPacketSender._player = player;
		serverPacketSender.NetworkManager = FikaSingleton<FikaServer>.Instance;
		serverPacketSender.enabled = false;
		serverPacketSender._lastPingTime = Time.unscaledTime;
		serverPacketSender._updateRate = serverPacketSender.NetworkManager.SendRate;
		serverPacketSender._updateCount = 0f;
		serverPacketSender._updatesPerTick = 1f / serverPacketSender._updateRate;
		serverPacketSender._animHash = PlayerAnimator.INERT_PARAM_HASH;
		return Task.FromResult(serverPacketSender);
	}

	public void Init()
	{
		enabled = true;
		Enabled = true;
		SendState = true;
		if (_player.FikaQuests is ClientQuestController clientQuestController)
		{
			clientQuestController.LateInit();
		}
	}

	[HideFromIl2Cpp]
	public void SendPacket<T>(ref T packet, bool forced = false) where T : INetSerializable
	{
		if (Enabled || forced)
		{
			NetworkManager.SendData(ref packet, DeliveryMethod.ReliableOrdered);
		}
	}

	private void Update()
	{
		if (SendState)
		{
			_updateCount += Time.unscaledDeltaTime;
			if (_updateCount >= _updatesPerTick)
			{
				SendPlayerState();
				_updateCount -= _updatesPerTick;
			}
		}
	}

	private void SendPlayerState()
	{
		if (NetworkManager is FikaServer server && (server.NetServer == null || server.NetServer.ConnectedPeersCount == 0))
		{
			return;
		}
		PlayerStateData packet = new PlayerStateData(_player, IsMoving);
		NetworkManager.SendPlayerState(ref packet);
	}

	private void LateUpdate()
	{
		if (CanPing)
		{
			SendPing();
		}
	}

	private void SendPing()
	{
		FreeCameraController instance = FikaSingleton<FreeCameraController>.Instance;
		Ray ray;
		if (instance != null && instance.IsScriptActive)
		{
			Transform transform = instance.CameraMain.gameObject.transform;
			ray = new Ray(transform.position + transform.forward / 2f, transform.forward);
		}
		else
		{
			if (!_player.HealthController.IsAlive)
			{
				return;
			}
			FikaClientFirearmController fikaClientFirearmController = _player.HandsController?.TryCast<FikaClientFirearmController>();
			if ((object)fikaClientFirearmController != null && fikaClientFirearmController.IsAiming)
			{
				ray = new Ray(fikaClientFirearmController.FireportPosition, fikaClientFirearmController.WeaponDirection);
			}
			else
			{
				Transform transform = _player.CameraPosition;
				ray = new Ray(transform.position + transform.forward / 2f, _player.LookDirection);
			}
		}
		if (!Physics.Raycast(ray, out var hitInfo, 1000f, FikaGlobals.PingMask))
		{
			return;
		}
		_lastPingTime = Time.unscaledTime;
		Singleton<GUISounds>.Instance.PlayUISound(PingFactory.GetPingSound());
		GameObject gameObject = hitInfo.collider.gameObject;
		int layer = gameObject.layer;
		PingFactory.EPingType type = PingFactory.EPingType.Point;
		object userObject = null;
		string localeId = null;
		LootableContainer component2;
		LootItem component3;
		Door component4;
		InteractableObject component5;
		if (LayerMask.LayerToName(layer) == "Player")
		{
			if (gameObject.TryGetComponent<Player>(out var component))
			{
				type = PingFactory.EPingType.Player;
				userObject = component;
			}
		}
		else if (LayerMask.LayerToName(layer) == "Deadbody")
		{
			type = PingFactory.EPingType.DeadBody;
			userObject = gameObject;
		}
		else if (gameObject.TryGetComponent<LootableContainer>(out component2))
		{
			type = PingFactory.EPingType.LootContainer;
			userObject = component2;
			localeId = component2.ItemOwner.Name;
		}
		else if (gameObject.TryGetComponent<LootItem>(out component3))
		{
			type = PingFactory.EPingType.LootItem;
			userObject = component3;
			localeId = component3.Item.ShortName;
		}
		else if (gameObject.TryGetComponent<Door>(out component4))
		{
			type = PingFactory.EPingType.Door;
			userObject = component4;
		}
		else if (gameObject.TryGetComponent<InteractableObject>(out component5))
		{
			type = PingFactory.EPingType.Interactable;
			userObject = component5;
		}
		GameObject root = UnityEngine.Object.Instantiate(InternalBundleLoader.Instance.GetFikaAsset(InternalBundleLoader.EFikaAsset.Ping));
		FikaFontRepair.RepairHierarchy(root);
		Vector3 point = hitInfo.point;
		PingFactory.AbstractPing abstractPing = PingFactory.FromPingType(type, root);
		Color value = FikaPlugin.Instance.Settings.PingColor.Value;
		value = new Color(value.r, value.g, value.b, 1f);
		abstractPing.Initialize(ref point, userObject, value);
		NetworkManager.SendGenericPacket(EGenericSubPacketType.Ping, PingPacket.FromValue(point, type, value, _player.Profile.GetDisplayName(), localeId), broadcast: true);
		if (FikaPlugin.Instance.Settings.PlayPingAnimation.Value && _player.HealthController.IsAlive)
		{
			_player.ShowGesture(EInteraction.ThereGesture);
		}
	}

	public void DestroyThis()
	{
		NetworkManager = null;
		UnityEngine.Object.Destroy(this);
	}
}
