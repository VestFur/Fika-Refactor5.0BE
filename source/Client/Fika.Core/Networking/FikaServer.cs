using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BepInEx.Configuration;
using BepInEx.Core.Logging.Interpolation;
using BepInEx.Logging;
using Comfort.Common;
using Diz.Jobs;
using Diz.LanguageExtensions;
using Diz.Utils;
using EFT;
using EFT.Airdrop;
using EFT.Ballistics;
using EFT.Communications;
using EFT.GlobalEvents;
using EFT.HealthSystem;
using EFT.Interactive;
using EFT.InventoryLogic;
using EFT.InventoryLogic.Operations;
using EFT.NetworkPackets;
using EFT.Passcodes;
using EFT.SynchronizableObjects;
using EFT.Vehicle;
using Fika.Core.Main.BaseClasses;
using Fika.Core.Main.ClientClasses;
using Fika.Core.Main.Components;
using Fika.Core.Main.Factories;
using Fika.Core.Main.GameMode;
using Fika.Core.Main.HostClasses;
using Fika.Core.Main.ObservedClasses;
using Fika.Core.Main.Players;
using Fika.Core.Main.Utils;
using Fika.Core.Modding;
using Fika.Core.Modding.Events;
using Fika.Core.Networking.Http;
using Fika.Core.Networking.LiteNetLib;
using Fika.Core.Networking.LiteNetLib.Utils;
using Fika.Core.Networking.Models;
using Fika.Core.Networking.Open.Nat;
using Fika.Core.Networking.Open.Nat.Enums;
using Fika.Core.Networking.Packets;
using Fika.Core.Networking.Packets.Backend;
using Fika.Core.Networking.Packets.Communication;
using Fika.Core.Networking.Packets.FirearmController;
using Fika.Core.Networking.Packets.Generic;
using Fika.Core.Networking.Packets.Generic.SubPackets;
using Fika.Core.Networking.Packets.Player;
using Fika.Core.Networking.Packets.Player.Common;
using Fika.Core.Networking.Packets.World;
using Fika.Core.Networking.Pooling;
using Fika.Core.Networking.Snapshotting;
using Fika.Core.Networking.VOIP;
using Fika.Core.UI.Custom;
using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppSystem;
using Il2CppSystem.Collections.Generic;
using Il2CppSystem.Threading;
using JsonType;
using UnityEngine;

namespace Fika.Core.Networking;

public sealed class FikaServer : MonoBehaviour, INetEventListener, INatPunchListener, IAirdropDataSender, IIl2CppObjectBase, IFikaNetworkManager
{
	public int ReadyClients;

	public System.DateTime TimeSinceLastPeerDisconnected;

	public bool HasHadPeer;

	public bool RaidInitialized;

	public bool HostReady;

	public bool LocationReceived;

	private int _sendRate;

	private NetPacketProcessor _packetProcessor;

	private FikaPlayer _hostPlayer;

	private string _externalIp;

	private NetManager _netServer;

	private System.DateTime? _gameStartTime;

	private NetDataWriter _dataWriter;

	private ushort _port;

	private CoopHandler _coopHandler;

	private ManualLogSource _logger;

	private int _currentNetId;

	private FikaChatUIScript _fikaChat;

	private RaidAdminUIScript _raidAdminUIScript;

	private System.Threading.CancellationTokenSource _cts;

	private float _statisticsCounter;

	private float _sendThreshold;

	private System.Collections.Generic.Dictionary<Profile, bool> _visualProfiles;

	private System.Collections.Generic.Dictionary<string, int> _cachedConnections;

	private System.Collections.Generic.Dictionary<NetPeer, int> _assignedPeerNetIds;

	private System.Collections.Generic.Dictionary<NetPeer, string> _assignedPeerProfiles;

	internal readonly System.Collections.Generic.HashSet<NetPeer> _scavLateJoinPeers = new System.Collections.Generic.HashSet<NetPeer>();

	private System.Collections.Generic.HashSet<NetPeer> _readyPeers;

	private GenericPacket _genericPacket;

	private System.DateTime _startTime;

	private InventoryOperationHandlerPool _inventoryOperationHandlerPool;

	private FikaVoiceSession _voiceSession;

	private float _peerRelinkCounter;

	private readonly System.Collections.Generic.List<NetPeer> _relinkPeers = new System.Collections.Generic.List<NetPeer>();

	private readonly System.Collections.Generic.Dictionary<NetPeer, ushort> _characterSyncAcks = new System.Collections.Generic.Dictionary<NetPeer, ushort>();

	private ushort _lastCharacterSyncVersion;

	private ulong _lastCharacterSyncFingerprint;

	internal bool CharacterSyncConfirmationActive { get; set; }

	private readonly System.Collections.Generic.Dictionary<int, RawProfilePayload> _rawCharacterPayloads = new System.Collections.Generic.Dictionary<int, RawProfilePayload>();

	private readonly System.Collections.Generic.Dictionary<Profile, RawProfilePayload> _rawVisualProfilePayloads = new System.Collections.Generic.Dictionary<Profile, RawProfilePayload>();

	private readonly System.Collections.Generic.Dictionary<int, CachedCharacterProfilePayload> _rawCharacterProfilePayloads = new System.Collections.Generic.Dictionary<int, CachedCharacterProfilePayload>();

	private sealed class CachedCharacterProfilePayload
	{
		public Profile Profile;

		public MongoID ControllerId;

		public ushort FirstOperationId;

		public RawProfilePayload Raw;
	}

	private GameWorld _btrSpawnWorld;

	private uint _btrSpawnGeneration;

	private int _btrSpawnPlayerRaidId;

	private Vector3 _btrSpawnPosition;

	private Quaternion _btrSpawnRotation;

	public FikaHostWorld FikaHostWorld { get; set; }

	public bool Started => _netServer?.IsRunning ?? false;

	public System.DateTime? GameStartTime
	{
		get
		{
			if (!_gameStartTime.HasValue)
			{
				_gameStartTime = DateTimeExtensions.UtcNow.ToManaged();
			}
			return _gameStartTime;
		}
		set
		{
			_gameStartTime = value;
		}
	}

	public NetManager NetServer => _netServer;

	public int SendRate => _sendRate;

	public CoopHandler CoopHandler
	{
		get
		{
			return _coopHandler;
		}
		set
		{
			_coopHandler = value;
		}
	}

	public Stash TemporaryStash { get; set; }

	public bool StrictInventorySync { get; set; }

	public int MaxMTU { get; private set; }

	public int NetId { get; set; }

	public ESideType RaidSide { get; set; }

	public bool AllowVOIP { get; set; }

	public System.Collections.Generic.List<ObservedPlayer> ObservedPlayers { get; set; }

	public int PlayerAmount { get; set; }

	internal FikaVOIPServer VOIPServer { get; set; }

	internal FikaVOIPClient VOIPClient { get; set; }

	internal int RawCharacterPayloadCount => _rawCharacterPayloads.Count;

	private void SpawnItemInInventoryPacketReceived(SpawnItemInInventoryPacket packet, NetPeer peer)
	{
		if (peer.Player == null || packet.NetId != peer.Player.NetId)
		{
			return;
		}
		bool isEnabled;
		if (!CoopHandler.Players.TryGetValue(packet.NetId, out var value))
		{
			ManualLogSource logger = _logger;
			BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(70, 1, out isEnabled);
			if (isEnabled)
			{
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral("Could not find player with id [");
				bepInExErrorLogInterpolatedStringHandler.AppendFormatted(packet.NetId);
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral("] when trying to spawn item in inventoy");
			}
			logger.LogError(bepInExErrorLogInterpolatedStringHandler);
			return;
		}
		Item item = Singleton<ItemFactory>.Instance.CreateItem(packet.ItemId, packet.TemplateId, null);
		if (item == null)
		{
			ManualLogSource logger2 = _logger;
			BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(43, 2, out isEnabled);
			if (isEnabled)
			{
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral("Failed to create item [");
				bepInExErrorLogInterpolatedStringHandler.AppendFormatted(packet.ItemId);
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral("] with templateId [");
				bepInExErrorLogInterpolatedStringHandler.AppendFormatted(LogSafe.Ref(packet.TemplateId));
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral("]");
			}
			logger2.LogError(bepInExErrorLogInterpolatedStringHandler);
			return;
		}
		if (packet.Amount > 1 && item.StackMaxSize > 1)
		{
			item.StackObjectsCount = Mathf.Clamp(packet.Amount, 1, item.StackMaxSize);
		}
		else
		{
			item.StackObjectsCount = 1;
		}
		OperationResult<GridAddResult> operationResult = TemporaryStash.Grid.AddAnywhere(item, EErrorHandlingType.Ignore);
		if (operationResult.Failed)
		{
			ManualLogSource logger3 = _logger;
			BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(40, 1, out isEnabled);
			if (isEnabled)
			{
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral("Failed to move item to temporary stash: ");
				bepInExErrorLogInterpolatedStringHandler.AppendFormatted(operationResult.Error);
			}
			logger3.LogError(bepInExErrorLogInterpolatedStringHandler);
			return;
		}
		new ItemController(TemporaryStash, value.InventoryController.ID, "temp item stash", canBeLocalized: false);
		InventoryController inventoryController = value.InventoryController;
		OperationResult<MoveResult> operationResult2 = ItemManipulator.Move(item, packet.ItemAddress, inventoryController);
		if (operationResult2.Failed)
		{
			ManualLogSource logger4 = _logger;
			BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(29, 1, out isEnabled);
			if (isEnabled)
			{
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral("Failed to move spawned item: ");
				bepInExErrorLogInterpolatedStringHandler.AppendFormatted(operationResult2.Error);
			}
			logger4.LogError(bepInExErrorLogInterpolatedStringHandler);
		}
		Il2CppSystem.Collections.Generic.List<ResourceKey> list = new Il2CppSystem.Collections.Generic.List<ResourceKey>();
		foreach (ResourceKey allResource in item.Template.AllResources)
		{
			list.Add(allResource);
		}
		Singleton<ObjectsFactory>.Instance.LoadBundlesAndCreatePools(ObjectsFactory.PoolsCategory.Raid, ObjectsFactory.AssemblyType.Online, list, JobYieldPriority.Immediate, null, new Il2CppSystem.Threading.CancellationToken()).HandleExceptions();
	}

	private void OnQuestSyncPacketReceived(QuestSyncPacket packet, NetPeer peer)
	{
		if (peer.Player == null || packet.NetId != peer.Player.NetId)
		{
			return;
		}
		bool isEnabled;
		BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler;
		if (!CoopHandler.Players.TryGetValue(packet.NetId, out var value))
		{
			ManualLogSource logger = _logger;
			bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(65, 1, out isEnabled);
			if (isEnabled)
			{
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral("Could not find player with id [");
				bepInExErrorLogInterpolatedStringHandler.AppendFormatted(packet.NetId);
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral("] when trying to sync quest packet");
			}
			logger.LogError(bepInExErrorLogInterpolatedStringHandler);
			return;
		}
		if (value.FikaQuests is ObservedQuestController observedQuestController)
		{
			observedQuestController.UpdateQuestStatusForClient(packet);
			return;
		}
		ManualLogSource logger2 = _logger;
		bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(61, 2, out isEnabled);
		if (isEnabled)
		{
			bepInExErrorLogInterpolatedStringHandler.AppendLiteral("QuestController on player [");
			bepInExErrorLogInterpolatedStringHandler.AppendFormatted(value.Profile.GetCorrectedNickname());
			bepInExErrorLogInterpolatedStringHandler.AppendLiteral("] was not of type observed, was [");
			bepInExErrorLogInterpolatedStringHandler.AppendFormatted(value.QuestController.GetType().Name);
			bepInExErrorLogInterpolatedStringHandler.AppendLiteral("]");
		}
		logger2.LogError(bepInExErrorLogInterpolatedStringHandler);
	}

	private void OnKnifeHitPacketReceived(KnifeHitPacket packet, NetPeer peer)
	{
		if (peer.Player == null || packet.NetId != peer.Player.NetId)
		{
			return;
		}
		GameWorld instance = Singleton<GameWorld>.Instance;
		if (instance == null)
		{
			FikaGlobals.LogError("GameWorld was null when receiving KnifeHitPacket", "OnKnifeHitPacketReceived");
			return;
		}
		FikaHostGameWorld fikaHostGameWorld = instance.TryCast<FikaHostGameWorld>();
		if ((object)fikaHostGameWorld == null)
		{
			FikaGlobals.LogError("GameWorld not a FikaHostGameWorld, was: " + instance.GetType().Name, "OnKnifeHitPacketReceived");
			return;
		}
		switch (packet.HitType)
		{
		case EHitType.Window:
		{
			if (fikaHostGameWorld.Windows == null || !fikaHostGameWorld.Windows.TryGetByKey(packet.HitId, out var value3))
			{
				FikaGlobals.LogError($"Could not find window with NetId {packet.HitId}", "OnKnifeHitPacketReceived");
			}
			else
			{
				DamageInfo hitInfo = new DamageInfo
				{
					HitPoint = packet.HitPoint
				};
				value3.MakeHit(ref hitInfo);
			}
			break;
		}
		case EHitType.Btr:
		{
			if (!CoopHandler.Players.TryGetValue(packet.NetId, out var value2))
			{
				FikaGlobals.LogError($"Could not find player with NetId {packet.NetId}", "OnKnifeHitPacketReceived");
			}
			else if (fikaHostGameWorld.BtrController != null)
			{
				fikaHostGameWorld.BtrController.HitFromPlayer(value2);
			}
			break;
		}
		case EHitType.Default:
		case EHitType.Lamp:
		{
			if (fikaHostGameWorld.TurnablesDict == null || !fikaHostGameWorld.TurnablesDict.TryGetValue(packet.HitId, out var value))
			{
				FikaGlobals.LogError($"Could not find turnable with NetId {packet.HitId}", "OnKnifeHitPacketReceived");
			}
			else
			{
				value.OnHit(new DamageInfo
				{
					HitPoint = packet.HitPoint
				});
			}
			break;
		}
		case EHitType.Tripwire:
		case EHitType.Event:
			break;
		}
	}

	private void OnProceedRequestPacketReceived(ProceedRequestPacket packet, NetPeer peer)
	{
		ProceedResponsePacket packet2 = new ProceedResponsePacket
		{
			CallbackId = packet.CallbackId
		};
		if (peer.Player == null || packet.NetId != peer.Player.NetId)
		{
			packet2.Error = $"Proceed request for unbound player {packet.NetId}";
			SendDataToPeer(ref packet2, DeliveryMethod.ReliableOrdered, peer);
			return;
		}
		if (!CoopHandler.Players.TryGetValue(packet.NetId, out var _))
		{
			packet2.Error = $"Could not find player with id {packet.NetId}";
			SendDataToPeer(ref packet2, DeliveryMethod.ReliableOrdered, peer);
			return;
		}
		if (packet.ProceedType == EProceedType.EmptyHands)
		{
			SendDataToPeer(ref packet2, DeliveryMethod.ReliableOrdered, peer);
			return;
		}
		if (!TryFindItemForProceedPacket(packet.ItemId, out var item))
		{
			packet2.Error = $"Could not find item with id {packet.ItemId}";
			SendDataToPeer(ref packet2, DeliveryMethod.ReliableOrdered, peer);
			return;
		}
		if (item.CurrentAddress != null)
		{
			Option option = item.CheckAction(null);
			if (option.Failed)
			{
				packet2.Error = $"Player cannot equip item with id {packet.ItemId}: {option.Error}";
				SendDataToPeer(ref packet2, DeliveryMethod.ReliableOrdered, peer);
				return;
			}
		}
		SendDataToPeer(ref packet2, DeliveryMethod.ReliableOrdered, peer);
	}

	private bool TryFindItemForProceedPacket(MongoID itemId, out Item item)
	{
		GameWorld instance = Singleton<GameWorld>.Instance;
		Option<Il2CppSystem.ValueTuple<Item, GameWorld.ItemOwnerWorldData>> option = instance.FindItemWithWorldData(itemId);
		if (option.Succeeded)
		{
			item = option.Value.Item1;
			return true;
		}
		StationaryWeapon stationaryWeapon = instance.FindStationaryWeaponByItemId(itemId);
		if (stationaryWeapon != null)
		{
			item = stationaryWeapon.Item;
			return true;
		}
		item = null;
		return false;
	}

	private void OnClearSnapshotterPacketReceived(ClearSnapshotterPacket packet, NetPeer peer)
	{
		if (peer.Player == null || packet.NetId != peer.Player.NetId)
		{
			return;
		}
		if (_coopHandler.Players.TryGetValue(packet.NetId, out var value))
		{
			ObservedPlayer observedPlayer = value.TryCast<ObservedPlayer>();
			if ((object)observedPlayer != null)
			{
				observedPlayer.HealthBar.RemoveAllActiveEffects();
				observedPlayer.Snapshotter.Clear();
				return;
			}
		}
		ManualLogSource logger = _logger;
		BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(43, 1, out var isEnabled);
		if (isEnabled)
		{
			bepInExErrorLogInterpolatedStringHandler.AppendLiteral("Could not find player ");
			bepInExErrorLogInterpolatedStringHandler.AppendFormatted(packet.NetId);
			bepInExErrorLogInterpolatedStringHandler.AppendLiteral(" to reset snapshotter");
		}
		logger.LogError(bepInExErrorLogInterpolatedStringHandler);
	}

	private void OnLoadingScreenPlayersPacketReceived(LoadingScreenPlayersPacket packet, NetPeer peer)
	{
		if (_assignedPeerNetIds.TryGetValue(peer, out var value))
		{
			int[] netIds = packet.NetIds;
			if (netIds != null && netIds.Length == 1 && packet.NetIds[0] == value)
			{
				string[] nicknames = packet.Nicknames;
				if (nicknames != null && nicknames.Length == 1 && !(LoadingScreenUI.Instance == null))
				{
					if (LoadingScreenUI.Instance.EnsureRow(value, packet.Nicknames[0]))
					{
						LoadingScreenUI.Diag("row for peer " + peer.Id + " (netId=" + value + ", '" + packet.Nicknames[0] + "') did not exist on this screen and was created from the peer's announcement (" + LoadingScreenUI.Instance.DescribeRows() + ")");
					}
					LoadingScreenPlayersPacket packet2 = LoadingScreenUI.Instance.GetPlayersPacket();
					SendData(ref packet2, DeliveryMethod.ReliableUnordered);
					return;
				}
			}
		}
		string key = "players-rejected-" + peer.Id;
		string[] array = new string[13]
		{
			"row announcement from peer ",
			peer.Id.ToString(),
			" did not pass the check and was dropped: netIds=",
			packet.NetIds?.Length.ToString() ?? "null",
			", first=",
			null,
			null,
			null,
			null,
			null,
			null,
			null,
			null
		};
		int[] netIds2 = packet.NetIds;
		array[5] = ((netIds2 != null && netIds2.Length > 0) ? packet.NetIds[0].ToString() : "n/a");
		array[6] = ", assigned=";
		array[7] = (_assignedPeerNetIds.TryGetValue(peer, out var value2) ? value2.ToString() : "none");
		array[8] = ", nicknames=";
		array[9] = packet.Nicknames?.Length.ToString() ?? "null";
		array[10] = ", screen=";
		array[11] = ((LoadingScreenUI.Instance == null) ? "absent" : "present");
		array[12] = " => this peer's row stays unknown on this machine";
		LoadingScreenUI.DiagThrottled(key, 5f, string.Concat(array));
	}

	private void OnLoadingScreenPacketReceived(LoadingScreenPacket packet, NetPeer peer)
	{
		if (!_assignedPeerNetIds.TryGetValue(peer, out var value) || packet.NetId != value)
		{
			LoadingScreenUI.DiagThrottled("progress-rejected-" + peer.Id, 5f, "progress from peer " + peer.Id + " was dropped: packetNetId=" + packet.NetId + ", assigned=" + (_assignedPeerNetIds.TryGetValue(peer, out var value2) ? value2.ToString() : "none") + " => the peer's loading state cannot be shown on this machine");
		}
		else
		{
			if (LoadingScreenUI.Instance != null)
			{
				LoadingScreenUI.Instance.ApplyPeerProgress(packet.NetId, packet.Progress, "peer#" + peer.Id);
			}
			SendData(ref packet, DeliveryMethod.Unreliable, peer);
		}
	}

	private void OnEventControllerInteractPacketReceived(EventControllerInteractPacket packet, NetPeer peer)
	{
		if (peer.Player == null || packet.NetId != peer.Player.NetId)
		{
			return;
		}
		GameWorld instance = Singleton<GameWorld>.Instance;
		if (_coopHandler.Players.TryGetValue(packet.NetId, out var value))
		{
			HostRunddansController hostRunddansController = FikaWorldControllers.Find<HostRunddansController>(instance.RunddansController);
			if (hostRunddansController != null)
			{
				hostRunddansController.ObservedInteractWithEventObject(value, packet.Data, peer);
			}
			else
			{
				_logger.LogError("Could not find the RunddansController when player interacted");
			}
		}
	}

	private void OnInraidQuestPacketReceived(InRaidQuestPacket packet, NetPeer peer)
	{
		if (peer.Player == null || peer.Player.NetId != packet.NetId)
		{
			ManualLogSource logger = _logger;
			BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(64, 1, out var isEnabled);
			if (isEnabled)
			{
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Rejected quest inventory update for net id ");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(packet.NetId);
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral(" from an unbound peer");
			}
			logger.LogWarning(bepInExWarningLogInterpolatedStringHandler);
		}
		else
		{
			if (!_coopHandler.Players.TryGetValue(packet.NetId, out var value))
			{
				return;
			}
			FikaQuestController fikaQuests = value.FikaQuests;
			ObservedQuestController controller = fikaQuests as ObservedQuestController;
			if (controller == null)
			{
				return;
			}
			InRaidQuestPacket relay = packet;
			MainThreadDispatcher.RunAsync(async () =>
			{
				try
				{
					await controller.HandleInraidQuestPacketAsync(relay);
					SendData(ref relay, DeliveryMethod.ReliableOrdered, peer);
				}
				catch (System.Exception t)
				{
					ManualLogSource logger2 = _logger;
					BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(45, 2, out var isEnabled2);
					if (isEnabled2)
					{
						bepInExErrorLogInterpolatedStringHandler.AppendLiteral("Quest inventory synchronization failed for ");
						bepInExErrorLogInterpolatedStringHandler.AppendFormatted(relay.NetId);
						bepInExErrorLogInterpolatedStringHandler.AppendLiteral(": ");
						bepInExErrorLogInterpolatedStringHandler.AppendFormatted(t);
					}
					logger2.LogError(bepInExErrorLogInterpolatedStringHandler);
				}
			}).Forget();
		}
	}

	private void OnNetworkSettingsPacketReceived(NetworkSettingsPacket packet, NetPeer peer)
	{
		if (string.IsNullOrEmpty(packet.ProfileId))
		{
			return;
		}
		bool flag = _scavLateJoinPeers.Contains(peer);
		bool isEnabled;
		if (_assignedPeerProfiles.TryGetValue(peer, out var value) && value != packet.ProfileId)
		{
			if (!flag)
			{
				ManualLogSource logger = _logger;
				BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(32, 1, out isEnabled);
				if (isEnabled)
				{
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Rejected profile change on peer ");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(peer.Id);
				}
				logger.LogWarning(bepInExWarningLogInterpolatedStringHandler);
				return;
			}
			ManualLogSource logger2 = _logger;
			BepInExInfoLogInterpolatedStringHandler bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(49, 3, out isEnabled);
			if (isEnabled)
			{
				bepInExInfoLogInterpolatedStringHandler.AppendLiteral("Rebinding peer ");
				bepInExInfoLogInterpolatedStringHandler.AppendFormatted(peer.Id);
				bepInExInfoLogInterpolatedStringHandler.AppendLiteral(" from ");
				bepInExInfoLogInterpolatedStringHandler.AppendFormatted(value);
				bepInExInfoLogInterpolatedStringHandler.AppendLiteral(" to ");
				bepInExInfoLogInterpolatedStringHandler.AppendFormatted(packet.ProfileId);
				bepInExInfoLogInterpolatedStringHandler.AppendLiteral(" (player scav late join)");
			}
			logger2.LogInfo(bepInExInfoLogInterpolatedStringHandler);
			_assignedPeerProfiles[peer] = packet.ProfileId;
		}
		if (_assignedPeerProfiles.Any((System.Collections.Generic.KeyValuePair<NetPeer, string> entry) => entry.Key != peer && entry.Value == packet.ProfileId && entry.Key.ConnectionState == ConnectionState.Connected))
		{
			ManualLogSource logger3 = _logger;
			BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(45, 1, out isEnabled);
			if (isEnabled)
			{
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Rejected simultaneous connection for profile ");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(packet.ProfileId);
			}
			logger3.LogWarning(bepInExWarningLogInterpolatedStringHandler);
			return;
		}
		if (!_cachedConnections.TryGetValue(packet.ProfileId, out var value2))
		{
			value2 = PopNetId();
			_cachedConnections.Add(packet.ProfileId, value2);
		}
		_assignedPeerNetIds[peer] = value2;
		_assignedPeerProfiles[peer] = packet.ProfileId;
		NetworkSettingsPacket packet2 = new NetworkSettingsPacket
		{
			SendRate = _sendRate,
			NetId = value2,
			AllowVOIP = AllowVOIP,
			StrictSync = StrictInventorySync
		};
		SendDataToPeer(ref packet2, DeliveryMethod.ReliableOrdered, peer);
	}

	private void OnWorldPacketReceived(WorldPacket packet, NetPeer peer)
	{
		if (!(peer.Player == null))
		{
			if (Singleton<GameWorld>.Instance == null)
			{
				_logger.LogError("OnNewWorldPacketReceived: GameWorld was null!");
				return;
			}
			FikaHostWorld.LootSyncPackets.AddRange(packet.LootSyncStructs);
			packet.Flush();
		}
	}

	private void OnRequestPacketReceived(RequestPacket packet, NetPeer peer)
	{
		if (packet.RequestSubPacket == null)
		{
			_logger.LogError("OnRequestPacketReceived: RequestSubPacket was null!");
		}
		else
		{
			packet.RequestSubPacket.HandleRequest(peer, this);
		}
	}

	private void OnSideEffectPacketReceived(SideEffectPacket packet, NetPeer peer)
	{
		GameWorld instance = Singleton<GameWorld>.Instance;
		if (instance == null)
		{
			_logger.LogError("OnSideEffectPacketReceived: GameWorld was null!");
			return;
		}
		Option<Item> option = instance.FindItemById(packet.ItemId);
		if (option.Failed)
		{
			_logger.LogError("OnSideEffectPacketReceived: " + (object)option.Error);
			return;
		}
		Item value = option.Value;
		if (value.TryGetItemComponent<SideEffectComponent>(out var component))
		{
			component.Value = packet.Value;
			value.RaiseRefreshEvent(refreshIcon: false, checkMagazine: false);
		}
		else
		{
			_logger.LogError("OnSideEffectPacketReceived: SideEffectComponent was not found!");
		}
	}

	private void OnLoadingProfilePacketReceived(LoadingProfilePacket packet, NetPeer peer)
	{
		if (packet.Profiles == null || packet.Profiles.Count != 1)
		{
			_logger.LogError("OnLoadingProfilePacketReceived: Expected one client profile");
			return;
		}
		packet.Profiles.First().Deconstruct(out var key, out var value);
		Profile profile = key;
		bool flag = value;
		if (!_assignedPeerProfiles.TryGetValue(peer, out var value2) || profile.ProfileId != value2)
		{
			if (!_scavLateJoinPeers.Contains(peer))
			{
				ManualLogSource logger = _logger;
				BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(66, 1, out value);
				if (value)
				{
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Rejected loading profile for peer ");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(peer.Id);
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral(": profile did not match settings");
				}
				logger.LogWarning(bepInExWarningLogInterpolatedStringHandler);
				return;
			}
			ManualLogSource logger2 = _logger;
			BepInExInfoLogInterpolatedStringHandler bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(49, 2, out value);
			if (value)
			{
				bepInExInfoLogInterpolatedStringHandler.AppendLiteral("Accepting loading profile ");
				bepInExInfoLogInterpolatedStringHandler.AppendFormatted(profile.ProfileId);
				bepInExInfoLogInterpolatedStringHandler.AppendLiteral(" from player scav peer ");
				bepInExInfoLogInterpolatedStringHandler.AppendFormatted(peer.Id);
			}
			logger2.LogInfo(bepInExInfoLogInterpolatedStringHandler);
			_assignedPeerProfiles[peer] = profile.ProfileId;
		}
		Profile lobbyProfile = FikaGlobals.GetLobbyProfile(profile) ?? profile;
		if (!_visualProfiles.Any((System.Collections.Generic.KeyValuePair<Profile, bool> x) => x.Key.ProfileId == lobbyProfile.ProfileId))
		{
			_visualProfiles.Add(lobbyProfile, (_visualProfiles.Count == 0) | flag);
		}
		FikaBackendUtils.AddPartyMembers(_visualProfiles);
		foreach (System.Collections.Generic.KeyValuePair<Profile, bool> visualProfile in _visualProfiles)
		{
			GetOrCreateVisualProfilePayload(visualProfile.Key);
		}
		packet.Profiles = _visualProfiles;
		packet.RawProfiles = _rawVisualProfilePayloads;
		SendData(ref packet, DeliveryMethod.ReliableOrdered);
		ClientConnected clientConnected = ClientConnected.FromValue(profile.Info.MainProfileNickname);
		if (!FikaBackendUtils.IsHeadless)
		{
			clientConnected.Execute();
		}
		SendGenericPacket(EGenericSubPacketType.ClientConnected, clientConnected, broadcast: true);
		peer.Tag = profile.Info.MainProfileNickname;
	}

	private void OnPingPacketReceived(PingPacket packet, NetPeer peer)
	{
		if (FikaPlugin.Instance.Settings.UsePingSystem.Value && !FikaBackendUtils.IsHeadless)
		{
			PingFactory.ReceivePing(packet.PingLocation, packet.PingType, packet.PingColor, packet.Nickname, packet.LocaleId);
		}
	}

	private void OnBotStatePacketReceived(BotStatePacket packet, NetPeer peer)
	{
		if (packet.Type == BotStatePacket.EStateType.LoadBot)
		{
			(FikaSingleton<IFikaGame>.Instance?.GameController as HostGameController)?.IncreaseLoadedPlayers(packet.NetId, peer);
		}
	}

	private void OnTransitInteractPacketReceived(TransitInteractPacket packet, NetPeer peer)
	{
		if (!(peer.Player == null) && packet.NetId == peer.Player.NetId && _coopHandler.Players.TryGetValue(packet.NetId, out var value))
		{
			TransitController transitController = Singleton<GameWorld>.Instance?.TransitController;
			if (transitController != null)
			{
				transitController.InteractWithTransit(value, packet.Data);
			}
		}
	}

	private void OnSyncTransitControllersPacketReceived(SyncTransitControllersPacket packet, NetPeer peer)
	{
		if (peer.Player == null || packet.ProfileId != peer.Player.ProfileId)
		{
			return;
		}
		TransitController transitController = Singleton<GameWorld>.Instance?.TransitController;
		if (transitController != null)
		{
			if (!transitController.summonedTransits.ContainsKey(packet.ProfileId))
			{
				transitController.summonedTransits[packet.ProfileId] = new Transit(packet.RaidId, packet.Count, packet.Maps, packet.Events);
			}
			IFikaGame instance = FikaSingleton<IFikaGame>.Instance;
			if (instance != null && instance.GameController?.GameInstance?.Status == GameStatus.Started)
			{
				FikaPlayer fikaPlayer = _coopHandler.HumanPlayers.FirstOrDefault((FikaPlayer x) => x.ProfileId == packet.ProfileId);
				if (fikaPlayer != null)
				{
					SendMapStateSnapshot(fikaPlayer, peer);
				}
			}
		}
		else
		{
			_logger.LogError("OnSyncTransitControllersPacketReceived: TransitController was null!");
		}
	}

	private void OnBTRInteractionPacketReceived(BTRInteractionPacket packet, NetPeer peer)
	{
		if (!(peer.Player == null) && packet.NetId == peer.Player.NetId && !packet.IsResponse && _coopHandler.Players.TryGetValue(packet.NetId, out var value))
		{
			GameWorld instance = Singleton<GameWorld>.Instance;
			if (instance.BtrController != null && instance.BtrController.BtrVehicle != null)
			{
				EBtrInteractionStatus status = instance.BtrController.BtrVehicle.InteractInternal(value, packet.Data);
				BTRInteractionPacket bTRInteractionPacket = new BTRInteractionPacket(packet.NetId);
				bTRInteractionPacket.IsResponse = true;
				bTRInteractionPacket.Status = status;
				bTRInteractionPacket.Data = packet.Data;
				BTRInteractionPacket packet2 = bTRInteractionPacket;
				SendData(ref packet2, DeliveryMethod.ReliableOrdered);
			}
		}
	}

	private void OnResyncInventoryIdPacketReceived(ResyncInventoryIdPacket packet, NetPeer peer)
	{
		if (!(peer.Player == null) && packet.NetId == peer.Player.NetId && _coopHandler.Players.TryGetValue(packet.NetId, out var value))
		{
			ObservedPlayer observedPlayer = value.TryCast<ObservedPlayer>();
			if ((object)observedPlayer != null)
			{
				(observedPlayer.InventoryController?.TryCast<ObservedInventoryController>())?.SetNewID(packet.MongoId);
			}
		}
	}

	private void OnInventoryRecoveryRequestPacketReceived(InventoryRecoveryRequestPacket packet, NetPeer peer)
	{
		if (peer.Player == null || packet.NetId != peer.Player.NetId)
		{
			FikaGlobals.LogWarning($"Rejected an inventory recovery request for net id {packet.NetId} from an unbound peer", "OnInventoryRecoveryRequestPacketReceived");
			return;
		}

		if (_coopHandler == null || !_coopHandler.Players.TryGetValue(packet.NetId, out var value) || value?.InventoryController == null)
		{
			FikaGlobals.LogError($"Cannot answer an inventory recovery request for net id {packet.NetId}: player or inventory was null", "OnInventoryRecoveryRequestPacketReceived");
			return;
		}

		try
		{
			InventoryRecoveryPacket response = new()
			{
				NetId = packet.NetId,
				RequestId = packet.RequestId,
				Descriptor = new InventoryDescriptor(value.InventoryController.Inventory, FikaGlobals.SearchControllerSerializer)
			};
			SendDataToPeer(ref response, DeliveryMethod.ReliableOrdered, peer);
			FikaGlobals.LogWarning($"Sent an authoritative inventory recovery snapshot for net id {packet.NetId} (request {packet.RequestId})", "OnInventoryRecoveryRequestPacketReceived");
		}
		catch (System.Exception exception)
		{
			FikaGlobals.LogError($"Could not build the inventory recovery snapshot for net id {packet.NetId}: {exception}", "OnInventoryRecoveryRequestPacketReceived");
		}
	}

	private void OnWorldLootPacketReceived(WorldLootPacket packet, NetPeer peer)
	{
		IFikaGame instance = FikaSingleton<IFikaGame>.Instance;
		if (instance != null)
		{
			WorldLootPacket packet2 = new WorldLootPacket
			{
				Data = (instance.GameController as HostGameController).GetHostLootItems()
			};
			SendDataToPeer(ref packet2, DeliveryMethod.ReliableOrdered, peer);
		}
	}

	private void OnInteractableInitPacketReceived(InteractableInitPacket packet, NetPeer peer)
	{
		if (packet.IsRequest && Singleton<GameWorld>.Instantiated)
		{
			World world = Singleton<GameWorld>.Instance.World;
			if (world.Interactables != null)
			{
				InteractableInitPacket packet2 = InteractableInitPacket.FromInteractables(world.Interactables);
				SendDataToPeer(ref packet2, DeliveryMethod.ReliableOrdered, peer);
			}
		}
	}

	private void OnQuestDropItemPacketReceived(QuestDropItemPacket packet, NetPeer peer)
	{
		if (!(peer.Player == null) && packet.NetId == peer.Player.NetId)
		{
			packet.Nickname = peer.Player.Profile.Info.MainProfileNickname;
			FikaPlayer hostPlayer = _hostPlayer;
			if ((object)hostPlayer != null && hostPlayer.HealthController?.IsAlive == true && _hostPlayer.FikaQuests is ClientSharedQuestController clientSharedQuestController)
			{
				clientSharedQuestController.ReceiveQuestDropItemPacket(packet);
			}
			SendData(ref packet, DeliveryMethod.ReliableOrdered, peer);
		}
	}

	private void OnQuestItemPacketReceived(QuestItemPacket packet, NetPeer peer)
	{
		if (!(peer.Player == null) && packet.NetId == peer.Player.NetId)
		{
			packet.Nickname = peer.Player.Profile.Info.MainProfileNickname;
			FikaPlayer hostPlayer = _hostPlayer;
			if ((object)hostPlayer != null && hostPlayer.HealthController?.IsAlive == true && _hostPlayer.FikaQuests is ClientSharedQuestController clientSharedQuestController)
			{
				clientSharedQuestController.ReceiveQuestItemPacket(packet);
			}
			SendData(ref packet, DeliveryMethod.ReliableOrdered, peer);
		}
	}

	private void OnQuestConditionPacketReceived(QuestConditionPacket packet, NetPeer peer)
	{
		if (!(peer.Player == null) && packet.NetId == peer.Player.NetId)
		{
			packet.Nickname = peer.Player.Profile.Info.MainProfileNickname;
			FikaPlayer hostPlayer = _hostPlayer;
			if ((object)hostPlayer != null && hostPlayer.HealthController?.IsAlive == true && _hostPlayer.FikaQuests is ClientSharedQuestController clientSharedQuestController)
			{
				clientSharedQuestController.ReceiveQuestPacket(packet);
			}
			SendData(ref packet, DeliveryMethod.ReliableOrdered, peer);
		}
	}

	private void OnTextMessagePacketReceived(TextMessagePacket packet, NetPeer peer)
	{
		if (!(peer.Player == null))
		{
			packet.Nickname = peer.Player.Profile.Info.MainProfileNickname;
			ManualLogSource logger = _logger;
			BepInExInfoLogInterpolatedStringHandler bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(34, 2, out var isEnabled);
			if (isEnabled)
			{
				bepInExInfoLogInterpolatedStringHandler.AppendLiteral("Received message from: ");
				bepInExInfoLogInterpolatedStringHandler.AppendFormatted(packet.Nickname);
				bepInExInfoLogInterpolatedStringHandler.AppendLiteral(", Message: ");
				bepInExInfoLogInterpolatedStringHandler.AppendFormatted(packet.Message);
			}
			logger.LogInfo(bepInExInfoLogInterpolatedStringHandler);
			if ((UnityEngine.Object)(object)_fikaChat != null)
			{
				_fikaChat.AddMessage(new ChatMessage(packet.Nickname, packet.Message), remote: true);
				_fikaChat.OpenChat(autoClose: true);
			}
			SendData(ref packet, DeliveryMethod.ReliableOrdered, peer);
		}
	}

	private void OnGenericPacketReceived(GenericPacket packet, NetPeer peer)
	{
		bool isEnabled;
		if (!_assignedPeerNetIds.TryGetValue(peer, out var value) && packet.Type == EGenericSubPacketType.SendCharacter && packet.SubPacket is SendCharacterPacket sendCharacterPacket && sendCharacterPacket.PlayerInfoPacket.Profile != null && _cachedConnections.TryGetValue(sendCharacterPacket.PlayerInfoPacket.Profile.ProfileId, out var value2) && value2 == packet.NetId)
		{
			_assignedPeerNetIds[peer] = value2;
			_assignedPeerProfiles[peer] = sendCharacterPacket.PlayerInfoPacket.Profile.ProfileId;
			value = value2;
			ManualLogSource logger = _logger;
			BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(72, 3, out isEnabled);
			if (isEnabled)
			{
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Restored the net id ");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(value2);
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral(" of peer ");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(peer.Id);
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral(" from its character ");
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral("announcement (profile ");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(sendCharacterPacket.PlayerInfoPacket.Profile.ProfileId);
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral(")");
			}
			logger.LogWarning(bepInExWarningLogInterpolatedStringHandler);
		}
		if (!_assignedPeerNetIds.TryGetValue(peer, out value) || packet.NetId != value || IsHostOnlyGenericPacket(packet.Type))
		{
			if (packet.Type == EGenericSubPacketType.SendCharacter)
			{
				ManualLogSource logger2 = _logger;
				BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(84, 4, out isEnabled);
				if (isEnabled)
				{
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Dropped a character announcement from peer ");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(peer.Id);
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral(": ");
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("assignedNetId=");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted((value == 0) ? "none" : value.ToString());
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral(", ");
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("packetNetId=");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(packet.NetId);
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral(", hostOnly=");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(IsHostOnlyGenericPacket(packet.Type));
				}
				logger2.LogWarning(bepInExWarningLogInterpolatedStringHandler);
			}
			return;
		}
		if (packet.Type == EGenericSubPacketType.SendCharacter)
		{
			if (packet.SubPacket is SendCharacterPacket sendCharacterPacket2)
			{
				ManualLogSource logger3 = _logger;
				BepInExInfoLogInterpolatedStringHandler bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(81, 6, out isEnabled);
				if (isEnabled)
				{
					bepInExInfoLogInterpolatedStringHandler.AppendLiteral("Character announcement from peer ");
					bepInExInfoLogInterpolatedStringHandler.AppendFormatted(peer.Id);
					bepInExInfoLogInterpolatedStringHandler.AppendLiteral(": netId=");
					bepInExInfoLogInterpolatedStringHandler.AppendFormatted(sendCharacterPacket2.NetId);
					bepInExInfoLogInterpolatedStringHandler.AppendLiteral(" ");
					bepInExInfoLogInterpolatedStringHandler.AppendLiteral("(assigned ");
					bepInExInfoLogInterpolatedStringHandler.AppendFormatted(value);
					bepInExInfoLogInterpolatedStringHandler.AppendLiteral("), isAI=");
					bepInExInfoLogInterpolatedStringHandler.AppendFormatted(sendCharacterPacket2.IsAI);
					bepInExInfoLogInterpolatedStringHandler.AppendLiteral(", ");
					bepInExInfoLogInterpolatedStringHandler.AppendLiteral("profile=");
					bepInExInfoLogInterpolatedStringHandler.AppendFormatted(sendCharacterPacket2.PlayerInfoPacket.Profile?.ProfileId);
					bepInExInfoLogInterpolatedStringHandler.AppendLiteral(", scavPeer=");
					bepInExInfoLogInterpolatedStringHandler.AppendFormatted(_scavLateJoinPeers.Contains(peer));
				}
				logger3.LogInfo(bepInExInfoLogInterpolatedStringHandler);
			}
			if (!(packet.SubPacket is SendCharacterPacket sendCharacterPacket3))
			{
				ManualLogSource logger4 = _logger;
				BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(72, 2, out isEnabled);
				if (isEnabled)
				{
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Character announcement from peer ");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(peer.Id);
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral(" carried ");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(packet.SubPacket?.GetType().Name ?? "no sub packet");
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral(" instead of a character packet");
				}
				logger4.LogWarning(bepInExWarningLogInterpolatedStringHandler);
				return;
			}
			if (sendCharacterPacket3.IsAI || sendCharacterPacket3.NetId != value || sendCharacterPacket3.PlayerInfoPacket.Profile == null)
			{
				ManualLogSource logger5 = _logger;
				BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(83, 5, out isEnabled);
				if (isEnabled)
				{
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Rejected the character announcement from peer ");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(peer.Id);
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral(": ");
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("isAI=");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(sendCharacterPacket3.IsAI);
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral(", netId=");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(sendCharacterPacket3.NetId);
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral(" (assigned ");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(value);
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("), ");
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("profile=");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted((sendCharacterPacket3.PlayerInfoPacket.Profile == null) ? "null" : "present");
				}
				logger5.LogWarning(bepInExWarningLogInterpolatedStringHandler);
				return;
			}
			if (!_assignedPeerProfiles.TryGetValue(peer, out var value3) || sendCharacterPacket3.PlayerInfoPacket.Profile.ProfileId != value3)
			{
				ManualLogSource logger6 = _logger;
				BepInExInfoLogInterpolatedStringHandler bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(51, 3, out isEnabled);
				if (isEnabled)
				{
					bepInExInfoLogInterpolatedStringHandler.AppendLiteral("Peer ");
					bepInExInfoLogInterpolatedStringHandler.AppendFormatted(peer.Id);
					bepInExInfoLogInterpolatedStringHandler.AppendLiteral(" announced profile ");
					bepInExInfoLogInterpolatedStringHandler.AppendFormatted(sendCharacterPacket3.PlayerInfoPacket.Profile.ProfileId);
					bepInExInfoLogInterpolatedStringHandler.AppendLiteral(" while the server assigned ");
					bepInExInfoLogInterpolatedStringHandler.AppendFormatted(_assignedPeerProfiles.TryGetValue(peer, out var value4) ? value4 : "none");
				}
				logger6.LogInfo(bepInExInfoLogInterpolatedStringHandler);
				if (!_scavLateJoinPeers.Contains(peer))
				{
					return;
				}
				ManualLogSource logger7 = _logger;
				bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(46, 2, out isEnabled);
				if (isEnabled)
				{
					bepInExInfoLogInterpolatedStringHandler.AppendLiteral("Accepting regenerated scav profile ");
					bepInExInfoLogInterpolatedStringHandler.AppendFormatted(sendCharacterPacket3.PlayerInfoPacket.Profile.ProfileId);
					bepInExInfoLogInterpolatedStringHandler.AppendLiteral(" from peer ");
					bepInExInfoLogInterpolatedStringHandler.AppendFormatted(peer.Id);
				}
				logger7.LogInfo(bepInExInfoLogInterpolatedStringHandler);
				_assignedPeerProfiles[peer] = sendCharacterPacket3.PlayerInfoPacket.Profile.ProfileId;
			}
		}
		if ((packet.Type == EGenericSubPacketType.MuffledState && (peer.Player == null || ((MuffledState)packet.SubPacket).NetId != peer.Player.NetId)) || (packet.Type == EGenericSubPacketType.ClientExtract && (peer.Player == null || ((ClientExtract)packet.SubPacket).NetId != peer.Player.NetId)))
		{
			return;
		}
		if (packet.Type == EGenericSubPacketType.DialogEntry)
		{
			OnDialogEntryPacketReceived((DialogEntryPacket)packet.SubPacket, peer);
			return;
		}
		if (packet.Type == EGenericSubPacketType.CharacterSyncAck)
		{
			if (packet.SubPacket is CharacterSyncAckPacket characterSyncAckPacket)
			{
				if (_lastCharacterSyncVersion != 0 &&
					characterSyncAckPacket.Version == _lastCharacterSyncVersion &&
					characterSyncAckPacket.Fingerprint == _lastCharacterSyncFingerprint)
				{
					NoteCharacterSyncAck(peer, characterSyncAckPacket.Version);
				}
				else
				{
					FikaGlobals.LogWarning($"[CharSync] rejected roster confirmation from peer {peer?.Id}: " +
						$"version={characterSyncAckPacket.Version}/{_lastCharacterSyncVersion} " +
						$"fingerprint={characterSyncAckPacket.Fingerprint:X16}/{_lastCharacterSyncFingerprint:X16} " +
						"(client may still be assembling the table)", "OnCharacterSyncAckReceived");
				}
			}
			return;
		}
		if (packet.Type == EGenericSubPacketType.InventoryOperation)
		{
			OnInventoryPacketReceived((InventoryPacket)packet.SubPacket, peer);
			return;
		}
		packet.Execute();
		if (packet.Type == EGenericSubPacketType.SendCharacter)
		{
			// 该玩家重新宣告了角色，旧 profile 的缓存可能已过期；下一次主机广播时按新内容重建。
			if (packet.SubPacket is SendCharacterPacket characterPacket)
			{
				_rawCharacterProfilePayloads.Remove(characterPacket.NetId);
			}
			SendGenericPacketToPeer(EGenericSubPacketType.CharacterAck, CharacterAckPacket.FromValue(value), peer);
			NetDataWriter netDataWriter = new NetDataWriter();
			netDataWriter.PutEnum(NetworkUtils.EPacketType.Serializable);
			_packetProcessor.WriteNetReusable(netDataWriter, ref packet);
			_netServer.SendToAll(netDataWriter.AsReadOnlySpan(), DeliveryMethod.ReliableOrdered, peer);
		}
	}

	private void OnInformationPacketReceived(InformationPacket packet, NetPeer peer)
	{
		System.Collections.Generic.Dictionary<NetPeer, string> assignedPeerProfiles = _assignedPeerProfiles;
		if (assignedPeerProfiles != null && assignedPeerProfiles.ContainsKey(peer) && packet.ReadyPlayers > 0)
		{
			System.Collections.Generic.HashSet<NetPeer> readyPeers = _readyPeers;
			if (readyPeers != null && readyPeers.Add(peer))
			{
				ReadyClients++;
			}
		}
		bool flag = _coopHandler != null && _coopHandler.LocalGameInstance != null;
		InformationPacket informationPacket = default;
		int raidStarted;
		if (flag)
		{
			IFikaGame instance = FikaSingleton<IFikaGame>.Instance;
			raidStarted = ((instance != null && instance.GameController?.RaidStarted == true) ? 1 : 0);
		}
		else
		{
			raidStarted = 0;
		}
		informationPacket.RaidStarted = (byte)raidStarted != 0;
		informationPacket.ReadyPlayers = ReadyClients;
		informationPacket.HostReady = HostReady;
		informationPacket.HostLoaded = RaidInitialized;
		informationPacket.HostReceivedLocation = LocationReceived;
		informationPacket.AmountOfPeers = (_netServer?.ConnectedPeersCount ?? 0) + 1;
		InformationPacket packet2 = informationPacket;
		if (flag && packet.RequestStart)
		{
			System.Collections.Generic.Dictionary<NetPeer, string> assignedPeerProfiles2 = _assignedPeerProfiles;
			if (assignedPeerProfiles2 != null && assignedPeerProfiles2.ContainsKey(peer))
			{
				BaseGameController baseGameController = FikaSingleton<IFikaGame>.Instance?.GameController;
				if (baseGameController != null)
				{
					baseGameController.RaidStarted = true;
					packet2.RaidStarted = true;
				}
			}
		}
		if (flag && HostReady)
		{
			Il2CppSystem.Nullable<Il2CppSystem.TimeSpan> nullable = NativeNullable<Il2CppSystem.TimeSpan>.Read(_coopHandler.LocalGameInstance.GameController.GameInstance.GameTimer, "<SessionTime>k__BackingField");
			System.DateTime? gameStartTime = _gameStartTime;
			if (gameStartTime.HasValue)
			{
				System.DateTime valueOrDefault = gameStartTime.GetValueOrDefault();
				if (nullable.HasValue)
				{
					packet2.GameTime = valueOrDefault;
					packet2.SessionTime = nullable.Value.ToManaged();
					packet2.GameDateTime = (FikaSingleton<IFikaGame>.Instance.GameController as HostGameController).GameDateTime;
					goto IL_01dd;
				}
			}
			packet2.HostReady = false;
		}
		goto IL_01dd;
		IL_01dd:
		System.Collections.Generic.Dictionary<NetPeer, int> assignedPeerNetIds = _assignedPeerNetIds;
		if (assignedPeerNetIds != null && assignedPeerNetIds.TryGetValue(peer, out var value) && value != 0)
		{
			int num = ((packet.RemoteNetId != 0) ? packet.RemoteNetId : value);
			if (num == value)
			{
				System.Collections.Generic.Dictionary<NetPeer, string> assignedPeerProfiles3 = _assignedPeerProfiles;
				if (assignedPeerProfiles3 != null && assignedPeerProfiles3.TryGetValue(peer, out var value2))
				{
					CoopHandler coopHandler = _coopHandler;
					FikaPlayer value3 = default;
					if ((object)coopHandler != null && coopHandler.Players?.TryGetValue(num, out value3) == true && value3.ProfileId == value2 && !Il2CppSystem.Object.ReferenceEquals(peer.Player, value3))
					{
						peer.Player = value3;
						ManualLogSource logger = _logger;
						BepInExInfoLogInterpolatedStringHandler bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(39, 4, out var isEnabled);
						if (isEnabled)
						{
							bepInExInfoLogInterpolatedStringHandler.AppendLiteral("Bound peer ");
							bepInExInfoLogInterpolatedStringHandler.AppendFormatted(peer.Id);
							bepInExInfoLogInterpolatedStringHandler.AppendLiteral(" to player ");
							bepInExInfoLogInterpolatedStringHandler.AppendFormatted(value3.NetId);
							bepInExInfoLogInterpolatedStringHandler.AppendLiteral(" (");
							bepInExInfoLogInterpolatedStringHandler.AppendFormatted(value3.ProfileId);
							bepInExInfoLogInterpolatedStringHandler.AppendLiteral("), ");
							bepInExInfoLogInterpolatedStringHandler.AppendLiteral("remoteNetId=");
							bepInExInfoLogInterpolatedStringHandler.AppendFormatted(packet.RemoteNetId);
						}
						logger.LogInfo(bepInExInfoLogInterpolatedStringHandler);
					}
				}
			}
		}
		SendData(ref packet2, DeliveryMethod.ReliableOrdered);
	}

	private void OnCommonPlayerPacketReceived(CommonPlayerPacket packet, NetPeer peer)
	{
		if (CanPeerSendCommonPlayerPacket(peer, packet.NetId, packet.Type) && !_coopHandler.QueueSpawningPlayerState(packet) && _coopHandler.Players.TryGetValue(packet.NetId, out var value))
		{
			packet.Execute(value);
		}
	}

	private void OnInventoryPacketReceived(InventoryPacket packet, NetPeer peer)
	{
		bool isEnabled;
		if (peer.Player == null || peer.Player.NetId != packet.NetId)
		{
			ManualLogSource logger = _logger;
			BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(61, 1, out isEnabled);
			if (isEnabled)
			{
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Rejected inventory operation for net id ");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(packet.NetId);
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral(" from an unbound peer");
			}
			logger.LogWarning(bepInExWarningLogInterpolatedStringHandler);
		}
		else
		{
			if (!_coopHandler.Players.TryGetValue(packet.NetId, out var value))
			{
				return;
			}
			ExfiltrationPoint exfiltrationPoint = null;
			try
			{
				TransferExfiltrationPaymentOperationDescriptor transferExfiltrationPaymentOperationDescriptor = packet.Descriptor.TryCast<TransferExfiltrationPaymentOperationDescriptor>();
				if ((object)transferExfiltrationPaymentOperationDescriptor != null)
				{
					exfiltrationPoint = FikaExfilManager.FindExfiltrationPoint(transferExfiltrationPaymentOperationDescriptor.PointName);
					ManualLogSource logger2 = _logger;
					BepInExInfoLogInterpolatedStringHandler bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(70, 4, out isEnabled);
					if (isEnabled)
					{
						bepInExInfoLogInterpolatedStringHandler.AppendLiteral("[CarExtract] received a payment request from ");
						bepInExInfoLogInterpolatedStringHandler.AppendFormatted(value.ProfileId);
						bepInExInfoLogInterpolatedStringHandler.AppendLiteral(" ");
						bepInExInfoLogInterpolatedStringHandler.AppendLiteral("(net id ");
						bepInExInfoLogInterpolatedStringHandler.AppendFormatted(packet.NetId);
						bepInExInfoLogInterpolatedStringHandler.AppendLiteral(") for point '");
						bepInExInfoLogInterpolatedStringHandler.AppendFormatted(transferExfiltrationPaymentOperationDescriptor.PointName);
						bepInExInfoLogInterpolatedStringHandler.AppendLiteral("': ");
						bepInExInfoLogInterpolatedStringHandler.AppendFormatted(FikaExfilManager.DescribePaymentItems(transferExfiltrationPaymentOperationDescriptor));
					}
					logger2.LogInfo(bepInExInfoLogInterpolatedStringHandler);
					if (exfiltrationPoint == null)
					{
						string text = "There is no exfiltration point named '" + transferExfiltrationPaymentOperationDescriptor.PointName + "'.";
						FikaGlobals.LogWarning("[CarExtract] rejected the payment from " + value.ProfileId + " for '" + transferExfiltrationPaymentOperationDescriptor.PointName + "': " + text, "OnInventoryPacketReceived");
						SendGenericPacketToPeer(EGenericSubPacketType.OperationCallback, OperationCallbackPacket.FromValue(packet.NetId, packet.CallbackId, EOperationStatus.Failed, text), peer);
						SendInventoryResyncToPeer(packet.NetId, packet.CallbackId, peer);
						ResyncInventoryIdPacket packet2 = CreateResyncInventoryIdPacket(value.NetId);
						SendDataToPeer(ref packet2, DeliveryMethod.ReliableOrdered, peer);
						return;
					}
					if (FikaExfilManager.HasPlayerPaid(exfiltrationPoint, value))
					{
						// 主机已经通过“付费撤离：主机付款全队共享”把这个客机排进队，
						// 或者这个客机自己已经付过。重复的付款请求不能再执行一次（会重复扣钱），
						// 也不能回 Failed 触发整包物品重同步（客机会卡在交互被锁的状态）。
						// 直接回 Succeeded，客机的 ConfirmCarExtractPayment 会确认本地点位。
						FikaGlobals.LogInfo("[CarExtract] payment from " + value.ProfileId + " for '" + transferExfiltrationPaymentOperationDescriptor.PointName +
							"' is already covered; confirming without charging again", "OnInventoryPacketReceived");
						SendGenericPacketToPeer(EGenericSubPacketType.OperationCallback, OperationCallbackPacket.FromValue(packet.NetId, packet.CallbackId, EOperationStatus.Succeeded), peer);
						return;
					}
				}
				if (PlantRelayGuard.TryRefuse(value, packet.Descriptor, out var reason))
				{
					PlantRelayGuard.ReportRefusal(packet.NetId, packet.CallbackId, packet.Descriptor, reason);
					SendGenericPacketToPeer(EGenericSubPacketType.OperationCallback, OperationCallbackPacket.FromValue(packet.NetId, packet.CallbackId, EOperationStatus.Failed, "The host does not support this operation: " + reason), peer);
					SendInventoryResyncToPeer(packet.NetId, packet.CallbackId, peer);
					ResyncInventoryIdPacket packet3 = CreateResyncInventoryIdPacket(value.NetId);
					SendDataToPeer(ref packet3, DeliveryMethod.ReliableOrdered, peer);
					return;
				}
				if (value.InventoryController is IOperationHandler operationHandler)
				{
					OperationCreationResult operationCreationResult = operationHandler.CreateOperationFromDescriptor(packet.Descriptor);
					if (operationCreationResult.Failed)
					{
						ManualLogSource logger4 = _logger;
						BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(58, 1, out isEnabled);
						if (isEnabled)
						{
							bepInExErrorLogInterpolatedStringHandler.AppendLiteral("ItemControllerExecutePacket::Operation conversion failed: ");
							bepInExErrorLogInterpolatedStringHandler.AppendFormatted(operationCreationResult.Error);
						}
						logger4.LogError(bepInExErrorLogInterpolatedStringHandler);
						try
						{
							ManualLogSource logger5 = _logger;
							bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(40, 1, out isEnabled);
							if (isEnabled)
							{
								bepInExErrorLogInterpolatedStringHandler.AppendLiteral("ItemControllerExecutePacket::Descriptor ");
								bepInExErrorLogInterpolatedStringHandler.AppendFormatted(packet.Descriptor);
							}
							logger5.LogError(bepInExErrorLogInterpolatedStringHandler);
							if (packet.Descriptor is MoveOperationDescriptor moveOperationDescriptor)
							{
								GameWorld instance = Singleton<GameWorld>.Instance;
								string text2 = moveOperationDescriptor.From?.Container?.ContainerId;
								string text3 = moveOperationDescriptor.To?.Container?.ContainerId;
								ManualLogSource logger6 = _logger;
								bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(63, 4, out isEnabled);
								if (isEnabled)
								{
									bepInExErrorLogInterpolatedStringHandler.AppendLiteral("ItemControllerExecutePacket::Move from ");
									bepInExErrorLogInterpolatedStringHandler.AppendFormatted(text2);
									bepInExErrorLogInterpolatedStringHandler.AppendLiteral(" to ");
									bepInExErrorLogInterpolatedStringHandler.AppendFormatted(text3);
									bepInExErrorLogInterpolatedStringHandler.AppendLiteral(" ");
									bepInExErrorLogInterpolatedStringHandler.AppendLiteral("fromFound=");
									bepInExErrorLogInterpolatedStringHandler.AppendFormatted(text2 != null && (instance?.FindItemById(text2).Succeeded ?? false));
									bepInExErrorLogInterpolatedStringHandler.AppendLiteral(" ");
									bepInExErrorLogInterpolatedStringHandler.AppendLiteral("toFound=");
									bepInExErrorLogInterpolatedStringHandler.AppendFormatted(text3 != null && (instance?.FindItemById(text3).Succeeded ?? false));
								}
								logger6.LogError(bepInExErrorLogInterpolatedStringHandler);
							}
						}
						catch (System.Exception t)
						{
							ManualLogSource logger7 = _logger;
							bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(53, 1, out isEnabled);
							if (isEnabled)
							{
								bepInExErrorLogInterpolatedStringHandler.AppendLiteral("ItemControllerExecutePacket::Descriptor dump failed: ");
								bepInExErrorLogInterpolatedStringHandler.AppendFormatted(t);
							}
							logger7.LogError(bepInExErrorLogInterpolatedStringHandler);
						}
						SendGenericPacketToPeer(EGenericSubPacketType.OperationCallback, OperationCallbackPacket.FromValue(packet.NetId, packet.CallbackId, EOperationStatus.Failed, operationCreationResult.Error.ToString()), peer);
						SendInventoryResyncToPeer(packet.NetId, packet.CallbackId, peer);
						if (exfiltrationPoint != null)
						{
							ManualLogSource logger8 = _logger;
							BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(90, 5, out isEnabled);
							if (isEnabled)
							{
								bepInExWarningLogInterpolatedStringHandler.AppendLiteral("[CarExtract] the host could not rebuild the payment from ");
								bepInExWarningLogInterpolatedStringHandler.AppendFormatted(value.ProfileId);
								bepInExWarningLogInterpolatedStringHandler.AppendLiteral(" ");
								bepInExWarningLogInterpolatedStringHandler.AppendLiteral("for point '");
								bepInExWarningLogInterpolatedStringHandler.AppendFormatted(exfiltrationPoint.Settings.Name);
								bepInExWarningLogInterpolatedStringHandler.AppendLiteral("': ");
								bepInExWarningLogInterpolatedStringHandler.AppendFormatted(operationCreationResult.Error);
								bepInExWarningLogInterpolatedStringHandler.AppendLiteral(", ");
								bepInExWarningLogInterpolatedStringHandler.AppendLiteral("status ");
								bepInExWarningLogInterpolatedStringHandler.AppendFormatted(exfiltrationPoint.Status);
								bepInExWarningLogInterpolatedStringHandler.AppendLiteral(", queued ");
								bepInExWarningLogInterpolatedStringHandler.AppendFormatted(exfiltrationPoint.QueuedPlayers.Count);
							}
							logger8.LogWarning(bepInExWarningLogInterpolatedStringHandler);
						}
						ResyncInventoryIdPacket packet4 = CreateResyncInventoryIdPacket(value.NetId);
						SendDataToPeer(ref packet4, DeliveryMethod.ReliableOrdered, peer);
						return;
					}
					InventoryOperationHandler inventoryOperationHandler = _inventoryOperationHandlerPool.Get();
					inventoryOperationHandler.Set(operationCreationResult, packet.CallbackId, packet.NetId, peer, this);
					try
					{
						inventoryOperationHandler.SetRelayPayload(CreateInventoryRelayPayload(packet));
						SendGenericPacketToPeer(EGenericSubPacketType.OperationCallback, OperationCallbackPacket.FromValue(packet.NetId, packet.CallbackId, EOperationStatus.Started), peer);
						inventoryOperationHandler.OperationResult.Value.Execute(inventoryOperationHandler.HandleResultDelegate);
						if (exfiltrationPoint != null)
						{
							ManualLogSource logger9 = _logger;
							BepInExInfoLogInterpolatedStringHandler bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(77, 4, out isEnabled);
							if (isEnabled)
							{
								bepInExInfoLogInterpolatedStringHandler.AppendLiteral("[CarExtract] applied the payment from ");
								bepInExInfoLogInterpolatedStringHandler.AppendFormatted(value.ProfileId);
								bepInExInfoLogInterpolatedStringHandler.AppendLiteral(" on the host: ");
								bepInExInfoLogInterpolatedStringHandler.AppendLiteral("point '");
								bepInExInfoLogInterpolatedStringHandler.AppendFormatted(exfiltrationPoint.Settings.Name);
								bepInExInfoLogInterpolatedStringHandler.AppendLiteral("' status ");
								bepInExInfoLogInterpolatedStringHandler.AppendFormatted(exfiltrationPoint.Status);
								bepInExInfoLogInterpolatedStringHandler.AppendLiteral(", ");
								bepInExInfoLogInterpolatedStringHandler.AppendLiteral("queued ");
								bepInExInfoLogInterpolatedStringHandler.AppendFormatted(exfiltrationPoint.QueuedPlayers.Count);
							}
							logger9.LogInfo(bepInExInfoLogInterpolatedStringHandler);
						}
						return;
					}
					catch (System.Exception t2)
					{
						if (inventoryOperationHandler.TerminalStatusReported)
						{
							ManualLogSource logger10 = _logger;
							BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(49, 2, out isEnabled);
							if (isEnabled)
							{
								bepInExErrorLogInterpolatedStringHandler.AppendLiteral("Inventory operation threw after completion for ");
								bepInExErrorLogInterpolatedStringHandler.AppendFormatted(packet.NetId);
								bepInExErrorLogInterpolatedStringHandler.AppendLiteral(": ");
								bepInExErrorLogInterpolatedStringHandler.AppendFormatted(t2);
							}
							logger10.LogError(bepInExErrorLogInterpolatedStringHandler);
							return;
						}
						inventoryOperationHandler.Cancel();
						throw;
					}
					finally
					{
						inventoryOperationHandler.FinishDispatch();
					}
				}
				throw new InvalidTypeException("Inventory controller was not of type IOperationHandler!");
			}
			catch (System.Exception ex)
			{
				ManualLogSource logger11 = _logger;
				BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(47, 1, out isEnabled);
				if (isEnabled)
				{
					bepInExErrorLogInterpolatedStringHandler.AppendLiteral("ItemControllerExecutePacket::Exception thrown: ");
					bepInExErrorLogInterpolatedStringHandler.AppendFormatted(ex);
				}
				logger11.LogError(bepInExErrorLogInterpolatedStringHandler);
				SendGenericPacketToPeer(EGenericSubPacketType.OperationCallback, OperationCallbackPacket.FromValue(packet.NetId, packet.CallbackId, EOperationStatus.Failed, ex.Message), peer);
				SendInventoryResyncToPeer(packet.NetId, packet.CallbackId, peer);
				ResyncInventoryIdPacket packet5 = CreateResyncInventoryIdPacket(value.NetId);
				SendDataToPeer(ref packet5, DeliveryMethod.ReliableOrdered, peer);
			}
		}
	}

	private void OnWeaponPacketReceived(WeaponPacket packet, NetPeer peer)
	{
		if (!(peer.Player == null) && packet.NetId == peer.Player.NetId && _coopHandler.Players.TryGetValue(packet.NetId, out var value))
		{
			packet.Execute(value);
		}
	}

	public FikaServer(nint pointer)
		: base(pointer)
	{
	}

	public FikaServer()
		: this(ClassInjector.DerivedConstructorPointer<FikaServer>())
	{
		ClassInjector.DerivedConstructorBody(this);
	}

	public async Task Init()
	{
		_netServer = new NetManager(this)
		{
			BroadcastReceiveEnabled = true,
			UnconnectedMessagesEnabled = true,
			UpdateTime = 50,
			AutoRecycle = true,
			DisconnectTimeout = System.Math.Max(120, FikaPlugin.Instance.Settings.ConnectionTimeout.Value) * 1000,
			EnableStatistics = true,
			NatPunchEnabled = true,
			IPv6Enabled = FikaPlugin.Instance.Settings.UseIPv6.Value,
			ChannelsCount = 2,
			UseNativeSockets = NativeSocket.IsSupported,
			MaxEventsPerPoll = FikaPlugin.Instance.Settings.NetPollBudget.Value
		};
		AllowVOIP = FikaPlugin.Instance.Settings.AllowVOIP.Value;
		_packetProcessor = new NetPacketProcessor();
		_dataWriter = new NetDataWriter();
		_externalIp = NetUtils.GetLocalIp(LocalAddrType.IPv4);
		_statisticsCounter = 0f;
		_sendThreshold = 2f;
		_cachedConnections = new System.Collections.Generic.Dictionary<string, int>();
		_assignedPeerNetIds = new System.Collections.Generic.Dictionary<NetPeer, int>();
		_assignedPeerProfiles = new System.Collections.Generic.Dictionary<NetPeer, string>();
		_readyPeers = new System.Collections.Generic.HashSet<NetPeer>();
		_logger = BepInEx.Logging.Logger.CreateLogSource("Fika.Server");
		_startTime = System.DateTime.Now;
		_inventoryOperationHandlerPool = new InventoryOperationHandlerPool(8, InventoryOperationHandler.CreateInstance);
		BotInventoryOperationHandlerPool.Create();
		ObservedPlayers = new System.Collections.Generic.List<ObservedPlayer>();
		PlayerAmount = 1;
		StrictInventorySync = FikaPlugin.Instance.Settings.StrictInventorySync.Value;
		ResetReadyClients();
		TemporaryStash = Singleton<ItemFactory>.Instance.CreateFakeStash(new Il2CppSystem.Nullable<MongoID>());
		MaxMTU = NetConstants.PossibleMtu[0] - 1;
		TimeSinceLastPeerDisconnected = System.DateTime.Now.AddDays(1.0);
		_visualProfiles = new System.Collections.Generic.Dictionary<Profile, bool>();
		_rawVisualProfilePayloads.Clear();
		_rawCharacterProfilePayloads.Clear();
		if (!FikaBackendUtils.IsHeadless)
		{
			Profile liteProfile = FikaGlobals.GetLiteProfile(FikaBackendUtils.IsScav);
			if (liteProfile != null)
			{
				Profile lobbyProfile = FikaGlobals.GetLobbyProfile(liteProfile);
				if (lobbyProfile != null)
				{
					_visualProfiles.Add(lobbyProfile, value: true);
				}
			}
			else
			{
				_logger.LogError("Init: Own profile was null!");
			}
		}
		_sendRate = FikaPlugin.Instance.Settings.SendRate.Value.ToNumber();
		ManualLogSource logger = _logger;
		BepInExInfoLogInterpolatedStringHandler bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(31, 1, out var isEnabled);
		if (isEnabled)
		{
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral("Starting server with SendRate: ");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(_sendRate);
		}
		logger.LogInfo(bepInExInfoLogInterpolatedStringHandler);
		_port = FikaPlugin.Instance.Settings.UDPPort.Value;
		NetworkGameSession.Rtt = 0.0;
		NetworkGameSession.LossPercent = 0;
		_currentNetId = 2;
		NetId = 1;
		_genericPacket = new GenericPacket
		{
			NetId = NetId
		};
		await RegisterPacketsAndTypes();
		string nickname = (FikaBackendUtils.IsHeadless ? "Headless" : FikaBackendUtils.PMCName);
		LoadingScreenUI.Instance.AddPlayer(NetId, nickname);
		await NetManagerUtils.CreateCoopHandler();
		bool portMapped = false;
		if (FikaPlugin.Instance.Settings.UseUPnP.Value)
		{
			try
			{
				NatDiscoverer natDiscoverer = new NatDiscoverer();
				System.Threading.CancellationTokenSource cancellationTokenSource = new System.Threading.CancellationTokenSource(10000);
				NatDevice device = await natDiscoverer.DiscoverDeviceAsync(PortMapper.Pmp | PortMapper.Upnp, cancellationTokenSource);
				_externalIp = (await device.GetExternalIPAsync()).MapToIPv4().ToString();
				await device.CreatePortMapAsync(new Mapping(Protocol.Udp, _port, _port, 300, "Fika UDP"));
				_logger.LogInfo("Port Mapping Succeeded");
				portMapped = true;
			}
			catch (System.Exception ex)
			{
				ManualLogSource logger2 = _logger;
				BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(21, 1, out isEnabled);
				if (isEnabled)
				{
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Port Mapping Failed: ");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(ex.Message);
				}
				logger2.LogWarning(bepInExWarningLogInterpolatedStringHandler);
			}
		}
		else if (FikaPlugin.Instance.Settings.ForceIP.Value != "")
		{
			_externalIp = FikaPlugin.Instance.Settings.ForceIP.Value;
		}
		else if (FikaPlugin.Instance.WanIP == null)
		{
			FikaNotifications.DisplayMessageNotification("No WAN IP could be found, external players will not be able to join", ENotificationDurationType.Default, ENotificationIconType.Alert, new Il2CppSystem.Nullable<Color>(Color.red));
		}
		else
		{
			_externalIp = FikaPlugin.Instance.WanIP.ToString();
		}
		bool flag = !portMapped && FikaPlugin.Instance.Settings.UseNATPunching.Value && (FikaPlugin.Instance.NatPunchServerEnable || FikaPlugin.Instance.Settings.UseFikaNATPunchServer.Value);
		if (flag)
		{
			_logger.LogInfo("NAT Punching Enabled");
			_netServer.NatPunchModule.UnsyncedEvents = true;
			_netServer.NatPunchModule.Init(this);
			_netServer.Start();
			_cts = new System.Threading.CancellationTokenSource();
			string natPunchServerIP = FikaPlugin.Instance.NatPunchServerIP;
			ushort natPunchServerPort = FikaPlugin.Instance.NatPunchServerPort;
			if (FikaPlugin.Instance.Settings.UseFikaNATPunchServer.Value)
			{
				natPunchServerIP = "natpunch.project-fika.com";
				natPunchServerPort = 6790;
			}
			string token = $"Server:{FikaBackendUtils.ServerGuid}";
			Task.Run(() => NatIntroduceTask(natPunchServerIP, natPunchServerPort, token, _cts.Token));
		}
		else if (FikaPlugin.Instance.Settings.ForceBindIP.Value != "Disabled")
		{
			if (!IPAddress.TryParse(FikaPlugin.Instance.Settings.ForceBindIP.Value, out IPAddress address))
			{
				string message = FikaPlugin.Instance.Settings.ForceBindIP.Value + " could not be parsed into a valid IP, raid will not start";
				NotificationManager.DisplayWarningNotification(message, ENotificationDurationType.Long);
				throw new ParseException(message);
			}
			switch (address.AddressFamily)
			{
			case AddressFamily.InterNetwork:
				_logger.LogInfo("Hosting on IPv4");
				_netServer.Start(address, IPAddress.IPv6Any, _port);
				break;
			case AddressFamily.InterNetworkV6:
				_logger.LogInfo("Hosting on IPv4 and IPv6 (IPv6 bind address)");
				_netServer.Start(IPAddress.Any, address, _port);
				break;
			default:
				throw new System.NotSupportedException($"Unsupported address family: {address.AddressFamily}");
			}
		}
		else
		{
			_logger.LogInfo(FikaPlugin.Instance.Settings.UseIPv6.Value ? "Hosting on IPv4 and IPv6 (dual stack)" : "Hosting on IPv4 only (IPv6 disabled)");
			_netServer.Start(_port);
		}
		NetManagerUtils.ApplySimulationSettings(_netServer);
		_logger.LogInfo("Started Fika Server");
		FikaNotifications.DisplayMessageNotification(string.Format("F_Client_ServerStarted".Localized(), _port), ENotificationDurationType.Default, ENotificationIconType.EntryPoint);
		bool value = FikaPlugin.Instance.Settings.UseIPv6.Value;
		System.Collections.Generic.List<string> list = (string.IsNullOrWhiteSpace(_externalIp) ? new System.Collections.Generic.List<string>() : new System.Collections.Generic.List<string>(1) { _externalIp });
		for (int num = 0; num < FikaPlugin.Instance.LocalIPs.Length; num++)
		{
			string text = FikaPlugin.Instance.LocalIPs[num];
			if (!string.IsNullOrWhiteSpace(text) && !list.Contains(text) && (value || !IPAddress.TryParse(text, out IPAddress address2) || address2.AddressFamily != AddressFamily.InterNetworkV6) && NetworkUtils.ValidateIP(text))
			{
				list.Add(text);
			}
		}
		if (list.Count == 0)
		{
			FikaNotifications.DisplayMessageNotification("F_Client_CouldNotFindValidIP".Localized(), ENotificationDurationType.Default, ENotificationIconType.Alert);
		}
		SetHostRequest setHostRequest = new SetHostRequest(list.ToArray(), _port, flag, FikaPlugin.Instance.Settings.UseFikaNATPunchServer.Value, FikaBackendUtils.IsHeadless);
		LogHostAddressPublication(setHostRequest, list);
		try
		{
			FikaRequestHandler.UpdateSetHost(setHostRequest);
		}
		catch (System.Exception ex2)
		{
			string message2 = ex2.GetBaseException().Message;
			ManualLogSource logger3 = _logger;
			BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(101, 3, out isEnabled);
			if (isEnabled)
			{
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral("[HostAddress] publishing failed for serverId=");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(setHostRequest.ServerId);
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral(" on ");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(FikaRequestHandler.ServerHost);
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral(": ");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(message2);
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral("; other players will not be able to join this raid");
			}
			logger3.LogWarning(bepInExWarningLogInterpolatedStringHandler);
			throw;
		}
		if (!FikaBackendUtils.IsHeadless)
		{
			_raidAdminUIScript = RaidAdminUIScript.Create(this, _netServer);
		}
	}

	private void LogHostAddressPublication(SetHostRequest body, System.Collections.Generic.List<string> ipAddresses)
	{
		int num = 0;
		for (int i = 0; i < ipAddresses.Count; i++)
		{
			if (!string.IsNullOrWhiteSpace(ipAddresses[i]))
			{
				num++;
			}
		}
		string t = $"ips=[{DescribeAddressList(ipAddresses)}], port={body.Port}, natPunch={body.NatPunch}, useFikaNatPunchServer={body.UseFikaNatPunchServer}, isHeadless={body.IsHeadless}";
		bool isEnabled;
		if (num == 0 || body.Port == 0)
		{
			ManualLogSource logger = _logger;
			BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(135, 5, out isEnabled);
			if (isEnabled)
			{
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral("[HostAddress] publishing no usable address (");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(t);
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral("); externalIp=");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(_externalIp ?? "null");
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral(", ");
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral("wanIp=");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(FikaPlugin.Instance.WanIP);
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral(", forceIp='");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(FikaPlugin.Instance.Settings.ForceIP.Value);
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral("', ");
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral("upnp=");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(FikaPlugin.Instance.Settings.UseUPnP.Value);
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral(": other players will not be able to join this raid");
			}
			logger.LogWarning(bepInExWarningLogInterpolatedStringHandler);
		}
		else
		{
			ManualLogSource logger2 = _logger;
			BepInExInfoLogInterpolatedStringHandler bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(25, 1, out isEnabled);
			if (isEnabled)
			{
				bepInExInfoLogInterpolatedStringHandler.AppendLiteral("[HostAddress] publishing ");
				bepInExInfoLogInterpolatedStringHandler.AppendFormatted(t);
			}
			logger2.LogInfo(bepInExInfoLogInterpolatedStringHandler);
		}
	}

	private static string DescribeAddressList(System.Collections.Generic.List<string> addresses)
	{
		StringBuilder stringBuilder = new StringBuilder();
		for (int i = 0; i < addresses.Count; i++)
		{
			if (i > 0)
			{
				stringBuilder.Append(", ");
			}
			stringBuilder.Append(string.IsNullOrWhiteSpace(addresses[i]) ? "<blank>" : addresses[i]);
		}
		return stringBuilder.ToString();
	}

	public Task InitializeVOIP()
	{
		FikaVoiceSession voiceSession = _voiceSession;
		if (voiceSession != null && voiceSession.CanReuse)
		{
			return _voiceSession.InitializeAsync();
		}
		_voiceSession?.Dispose();
		_voiceSession = new FikaVoiceSession(this, FikaBackendUtils.IsHeadless);
		return _voiceSession.InitializeAsync();
	}

	internal void ShutdownVOIP()
	{
		_voiceSession?.Dispose();
		_voiceSession = null;
	}

	private Task RegisterPacketsAndTypes()
	{
		PoolUtils.CreateAll();
		RegisterCustomType(FikaSerializationExtensions.PutRagdollStruct, FikaSerializationExtensions.GetRagdollStruct);
		RegisterCustomType(FikaSerializationExtensions.PutArtilleryStruct, FikaSerializationExtensions.GetArtilleryStruct);
		RegisterCustomType(FikaSerializationExtensions.PutGrenadeStruct, FikaSerializationExtensions.GetGrenadeStruct);
		RegisterCustomType(FikaSerializationExtensions.PutAirplaneDataPacketStruct, FikaSerializationExtensions.GetAirplaneDataPacketStruct);
		RegisterCustomType(FikaSerializationExtensions.PutLootSyncStruct, FikaSerializationExtensions.GetLootSyncStruct);
		RegisterPacket<InformationPacket, NetPeer>(OnInformationPacketReceived);
		RegisterPacket<TextMessagePacket, NetPeer>(OnTextMessagePacketReceived);
		RegisterPacket<QuestConditionPacket, NetPeer>(OnQuestConditionPacketReceived);
		RegisterPacket<QuestItemPacket, NetPeer>(OnQuestItemPacketReceived);
		RegisterPacket<QuestDropItemPacket, NetPeer>(OnQuestDropItemPacketReceived);
		RegisterPacket<InteractableInitPacket, NetPeer>(OnInteractableInitPacketReceived);
		RegisterPacket<WorldLootPacket, NetPeer>(OnWorldLootPacketReceived);
		RegisterPacket<BTRInteractionPacket, NetPeer>(OnBTRInteractionPacketReceived);
		RegisterPacket<ResyncInventoryIdPacket, NetPeer>(OnResyncInventoryIdPacketReceived);
		RegisterPacket<InventoryRecoveryRequestPacket, NetPeer>(OnInventoryRecoveryRequestPacketReceived);
		RegisterPacket<SyncTransitControllersPacket, NetPeer>(OnSyncTransitControllersPacketReceived);
		TransitZonePresence.RegisterOnServer(this);
		FlareExfilActivationPacket.RegisterOnServer(this);
		FikaBotEventRelay.RegisterOnServer(this);
		RegisterPacket<TransitInteractPacket, NetPeer>(OnTransitInteractPacketReceived);
		RegisterPacket<BotStatePacket, NetPeer>(OnBotStatePacketReceived);
		RegisterPacket<LoadingProfilePacket, NetPeer>(OnLoadingProfilePacketReceived);
		RegisterPacket<SideEffectPacket, NetPeer>(OnSideEffectPacketReceived);
		RegisterPacket<RequestPacket, NetPeer>(OnRequestPacketReceived);
		RegisterPacket<NetworkSettingsPacket, NetPeer>(OnNetworkSettingsPacketReceived);
		RegisterPacket<InRaidQuestPacket, NetPeer>(OnInraidQuestPacketReceived);
		RegisterPacket<EventControllerInteractPacket, NetPeer>(OnEventControllerInteractPacketReceived);
		RegisterPacket<LoadingScreenPacket, NetPeer>(OnLoadingScreenPacketReceived);
		RegisterPacket<LoadingScreenPlayersPacket, NetPeer>(OnLoadingScreenPlayersPacketReceived);
		RegisterPacket<ClearSnapshotterPacket, NetPeer>(OnClearSnapshotterPacketReceived);
		RegisterPacket<ProceedRequestPacket, NetPeer>(OnProceedRequestPacketReceived);
		RegisterPacket<KnifeHitPacket, NetPeer>(OnKnifeHitPacketReceived);
		RegisterPacket<QuestSyncPacket, NetPeer>(OnQuestSyncPacketReceived);
		RegisterPacket<SpawnItemInInventoryPacket, NetPeer>(SpawnItemInInventoryPacketReceived);
		RegisterPacket<PasscodeInitPacket, NetPeer>(OnPasscodeInitPacketReceived);
		RegisterPacket<PasscodeAttemptPacket, NetPeer>(OnPasscodeAttemptPacketReceived);
		RegisterPacket<CutsceneSkipIntentionPacket, NetPeer>(OnCutsceneSkipIntentionPacketReceived);
		RegisterPacket<CutsceneViewCompletePacket, NetPeer>(OnCutsceneViewCompletePacketReceived);
		RegisterPacket<FinalMissionPacket, NetPeer>(OnFinalMissionPacketReceived);
		RegisterPacket<FinalMissionQuestPacket, NetPeer>(OnFinalMissionQuestPacketReceived);
		RegisterPacket<SentryAccessPacket, NetPeer>(OnSentryAccessPacketReceived);
		RegisterReusable<WorldPacket, NetPeer>(OnWorldPacketReceived);
		RegisterNetReusable<WeaponPacket, NetPeer>(OnWeaponPacketReceived);
		RegisterNetReusable<CommonPlayerPacket, NetPeer>(OnCommonPlayerPacketReceived);
		RegisterNetReusable<GenericPacket, NetPeer>(OnGenericPacketReceived);
		return Task.CompletedTask;
	}

	public void SendAirdropContainerData(EAirdropType containerType, Item item, int ObjectId)
	{
		MainThreadDispatcher.RunAsync(() => SendAirdropWhenReady(containerType, item, ObjectId)).Forget();
	}

	public void SendFlareSuccessEvent(string profileId, bool canSendAirdrop)
	{
		FlareSuccessPacket packet = new FlareSuccessPacket(profileId, canSendAirdrop);
		SendData(ref packet, DeliveryMethod.ReliableOrdered);
	}

	public int PopNetId()
	{
		int currentNetId = _currentNetId;
		_currentNetId++;
		return currentNetId;
	}

	public void SetupGameVariables(FikaPlayer fikaPlayer)
	{
		_hostPlayer = fikaPlayer;
	}

	public void CreateFikaChat()
	{
		if (FikaPlugin.Instance.Settings.EnableChat.Value)
		{
			_fikaChat = FikaChatUIScript.Create();
		}
	}

	private void Update()
	{
		//IL_009e: Unknown result type (might be due to invalid IL or missing references)
		//IL_00a3: Unknown result type (might be due to invalid IL or missing references)
		RaidInteractionSync.Tick();
		_netServer?.PollEvents();
		LoadingScreenUI.TickPeerStateHeartbeat();
		double networkTime = NetworkTimeSync.NetworkTime;
		for (int i = 0; i < ObservedPlayers.Count; i++)
		{
			ObservedPlayers[i].ManualStateUpdate(networkTime);
		}
		RelinkUnboundPeers();
		_statisticsCounter += Time.unscaledDeltaTime;
		if (_statisticsCounter > _sendThreshold)
		{
			_statisticsCounter -= _sendThreshold;
			SendStatisticsPacket();
		}
		if (!FikaBackendUtils.IsHeadless && (UnityEngine.Object)(object)_fikaChat != null)
		{
			KeyboardShortcut value = FikaPlugin.Instance.Settings.ChatKey.Value;
			if (Input.GetKeyDown(value.MainKey))
			{
				_fikaChat.ToggleChat();
			}
		}
	}

	private void RelinkUnboundPeers()
	{
		try
		{
			_peerRelinkCounter += Time.unscaledDeltaTime;
			if (_peerRelinkCounter < 1f)
			{
				return;
			}
			_peerRelinkCounter = 0f;
			CoopHandler coopHandler = _coopHandler;
			if (_netServer == null || coopHandler?.Players == null || _assignedPeerNetIds == null)
			{
				return;
			}
			_relinkPeers.Clear();
			_netServer.GetConnectedPeers(_relinkPeers);
			for (int i = 0; i < _relinkPeers.Count; i++)
			{
				NetPeer netPeer = _relinkPeers[i];
				if (!_assignedPeerNetIds.TryGetValue(netPeer, out var value) || value == 0 || !coopHandler.Players.TryGetValue(value, out var value2) || value2 == null || (_assignedPeerProfiles != null && _assignedPeerProfiles.TryGetValue(netPeer, out var value3) && value2.ProfileId != value3))
				{
					continue;
				}
				FikaPlayer player = netPeer.Player;
				if (!(player != null) || player.Pointer != value2.Pointer)
				{
					netPeer.Player = value2;
					ManualLogSource logger = _logger;
					BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(49, 4, out var isEnabled);
					if (isEnabled)
					{
						bepInExWarningLogInterpolatedStringHandler.AppendLiteral("[PeerRelink] bound peer ");
						bepInExWarningLogInterpolatedStringHandler.AppendFormatted(netPeer.Id);
						bepInExWarningLogInterpolatedStringHandler.AppendLiteral(" to player ");
						bepInExWarningLogInterpolatedStringHandler.AppendFormatted(value);
						bepInExWarningLogInterpolatedStringHandler.AppendLiteral(" (");
						bepInExWarningLogInterpolatedStringHandler.AppendFormatted(value2.ProfileId);
						bepInExWarningLogInterpolatedStringHandler.AppendLiteral("); ");
						bepInExWarningLogInterpolatedStringHandler.AppendLiteral("previous=");
						bepInExWarningLogInterpolatedStringHandler.AppendFormatted((player == null) ? "none" : (player.NetId + "/" + player.ProfileId));
					}
					logger.LogWarning(bepInExWarningLogInterpolatedStringHandler);
				}
			}
		}
		catch (System.Exception ex)
		{
			_logger.LogWarning("[PeerRelink] failed: " + ex.Message);
		}
	}

	private void SendStatisticsPacket()
	{
		if (_netServer != null)
		{
			int serverFps = Mathf.CeilToInt(1f / Time.unscaledDeltaTime);
			StatisticsPacket packet = new StatisticsPacket(serverFps);
			SendData(ref packet, DeliveryMethod.Unreliable);
		}
	}

	private void OnDestroy()
	{
		ShutdownVOIP();
		_netServer?.Stop();
		_genericPacket.Clear();
		PoolUtils.ReleaseAll();
		if ((UnityEngine.Object)(object)_fikaChat != null)
		{
			UnityEngine.Object.Destroy((UnityEngine.Object)(object)_fikaChat);
		}
		if ((UnityEngine.Object)(object)_raidAdminUIScript != null)
		{
			UnityEngine.Object.Destroy((UnityEngine.Object)(object)_raidAdminUIScript);
		}
		BotInventoryOperationHandlerPool.Clear();
		_rawVisualProfilePayloads.Clear();
		_rawCharacterProfilePayloads.Clear();
		FikaEventDispatcher.DispatchEvent(new FikaNetworkManagerDestroyedEvent(this));
	}

	public void SendData<T>(ref T packet, DeliveryMethod deliveryMethod, bool broadcast = false) where T : INetSerializable
	{
		if (_netServer == null || _netServer.ConnectedPeersCount == 0)
		{
			return;
		}
		_dataWriter.Reset();
		_dataWriter.PutEnum(NetworkUtils.EPacketType.Serializable);
		_packetProcessor.WriteNetSerializable(_dataWriter, ref packet);
		_netServer.SendToAll(_dataWriter.AsReadOnlySpan(), deliveryMethod, FikaChannels.For(ref packet));
	}

	public void SendGenericPacket(EGenericSubPacketType type, IPoolSubPacket subpacket, bool broadcast = false, NetPeer peerToIgnore = null)
	{
		RememberCharacterSyncTable(type, subpacket);
		GenericPacket packet = _genericPacket;
		packet.Type = type;
		packet.SubPacket = subpacket;
		SendNetReusable(ref packet, DeliveryMethod.ReliableOrdered, broadcast, peerToIgnore);
	}

	public void SendGenericPacketToPeer(EGenericSubPacketType type, IPoolSubPacket subpacket, NetPeer peer)
	{
		RememberCharacterSyncTable(type, subpacket);
		GenericPacket packet = _genericPacket;
		packet.Type = type;
		packet.SubPacket = subpacket;
		SendNetReusableToPeer(ref packet, DeliveryMethod.ReliableOrdered, peer);
	}

	private void RememberCharacterSyncTable(EGenericSubPacketType type, IPoolSubPacket subpacket)
	{
		if (type == EGenericSubPacketType.CharacterSync && subpacket is CharacterSyncPacket table)
		{
			_lastCharacterSyncVersion = table.Version;
			_lastCharacterSyncFingerprint = table.Fingerprint;
		}
	}

	internal byte[] CreateInventoryRelayPayload(InventoryPacket inventoryPacket)
	{
		GenericPacket packet = new GenericPacket
		{
			NetId = NetId,
			Type = EGenericSubPacketType.InventoryOperation,
			SubPacket = inventoryPacket
		};
		NetDataWriter netDataWriter = new NetDataWriter();
		netDataWriter.PutEnum(NetworkUtils.EPacketType.Serializable);
		_packetProcessor.WriteNetReusable(netDataWriter, ref packet);
		return netDataWriter.CopyData();
	}

	internal void RelayInventoryOperation(byte[] payload, NetPeer source)
	{
		if (payload != null)
		{
			_netServer.SendToAll(payload.AsSpan(), DeliveryMethod.ReliableOrdered, source, FikaChannels.Control);
		}
	}

	public void SendNetReusable<T>(ref T packet, DeliveryMethod deliveryMethod, bool broadcast = false, NetPeer peerToIgnore = null) where T : INetReusable
	{
		try
		{
			if (_netServer == null || _netServer.ConnectedPeersCount == 0)
			{
				return;
			}
			_dataWriter.Reset();
			_dataWriter.PutEnum(NetworkUtils.EPacketType.Serializable);
			_packetProcessor.WriteNetReusable(_dataWriter, ref packet);
			byte channel = packet is GenericPacket genericPacket ? FikaChannels.ForGeneric(genericPacket.Type) : (byte)0;
			_netServer.SendToAll(_dataWriter.AsReadOnlySpan(), deliveryMethod, peerToIgnore, channel);
		}
		finally
		{
			packet.Clear();
		}
	}

	public void SendNetReusableToPeer<T>(ref T packet, DeliveryMethod deliveryMethod, NetPeer peer) where T : INetReusable
	{
		try
		{
			_dataWriter.Reset();
			_dataWriter.PutEnum(NetworkUtils.EPacketType.Serializable);
			_packetProcessor.WriteNetReusable(_dataWriter, ref packet);
			byte channel = packet is GenericPacket genericPacket ? FikaChannels.ForGeneric(genericPacket.Type) : (byte)0;
			peer.Send(_dataWriter.AsReadOnlySpan(), deliveryMethod, channel);
		}
		finally
		{
			packet.Clear();
		}
	}

	public void SendData<T>(ref T packet, DeliveryMethod deliveryMethod, NetPeer peerToIgnore) where T : INetSerializable
	{
		if (_netServer == null || _netServer.ConnectedPeersCount == 0)
		{
			return;
		}
		_dataWriter.Reset();
		_dataWriter.PutEnum(NetworkUtils.EPacketType.Serializable);
		_packetProcessor.WriteNetSerializable(_dataWriter, ref packet);
		_netServer.SendToAll(_dataWriter.AsReadOnlySpan(), deliveryMethod, peerToIgnore, FikaChannels.For(ref packet));
	}

	public void SendPlayerState(ref PlayerStateData packet)
	{
		if (_netServer == null || _netServer.ConnectedPeersCount == 0)
		{
			return;
		}
		_dataWriter.Reset();
		_dataWriter.PutEnum(NetworkUtils.EPacketType.PlayerState);
		_dataWriter.Put(NetworkTimeSync.NetworkTime);
		_dataWriter.PutUnmanaged(packet);
		_netServer.SendToAll(_dataWriter.AsReadOnlySpan(), DeliveryMethod.Unreliable);
	}

	public void BatchSendStates(NetDataWriter writer)
	{
		_netServer.SendToAll(writer.AsReadOnlySpan(), DeliveryMethod.Unreliable);
	}

	public void SendDataToPeer<T>(ref T packet, DeliveryMethod deliveryMethod, NetPeer peer) where T : INetSerializable
	{
		_dataWriter.Reset();
		_dataWriter.PutEnum(NetworkUtils.EPacketType.Serializable);
		_packetProcessor.WriteNetSerializable(_dataWriter, ref packet);
		peer.Send(_dataWriter.AsReadOnlySpan(), deliveryMethod, FikaChannels.For(ref packet));
	}

	internal ResyncInventoryIdPacket CreateResyncInventoryIdPacket(int netId)
	{
		ResyncInventoryIdPacket result = new ResyncInventoryIdPacket(netId);
		bool isEnabled;
		try
		{
			if (_coopHandler != null && _coopHandler.Players.TryGetValue(netId, out var value) && value != null && value.InventoryController != null)
			{
				result.MongoId = value.InventoryController.CurrentId;
			}
		}
		catch (System.Exception ex)
		{
			ManualLogSource logger = _logger;
			if (logger != null)
			{
				BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(53, 2, out isEnabled);
				if (isEnabled)
				{
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("[Resync] could not read the inventory id for netId ");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(netId);
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral(": ");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(ex.Message);
				}
				logger.LogWarning(bepInExWarningLogInterpolatedStringHandler);
			}
		}
		if (result.MongoId == null)
		{
			ManualLogSource logger = _logger;
			if (logger != null)
			{
				BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(65, 1, out isEnabled);
				if (isEnabled)
				{
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("[Resync] sending the inventory id packet without an id for netId ");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(netId);
				}
				logger.LogWarning(bepInExWarningLogInterpolatedStringHandler);
			}
		}
		return result;
	}

	public void SendInventoryResyncToPeer(int netId, ushort callbackId, NetPeer peer)
	{
		CoopHandler coopHandler = _coopHandler;
		if ((object)coopHandler == null || !coopHandler.Players.TryGetValue(netId, out var value) || value?.InventoryController == null)
		{
			ManualLogSource logger = _logger;
			BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(76, 1, out var isEnabled);
			if (isEnabled)
			{
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral("Unable to create inventory resync for net id ");
				bepInExErrorLogInterpolatedStringHandler.AppendFormatted(netId);
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral(": player or inventory was null.");
			}
			logger.LogError(bepInExErrorLogInterpolatedStringHandler);
		}
		else
		{
			InventoryResyncPacket packet = new InventoryResyncPacket
			{
				NetId = netId,
				CallbackId = callbackId,
				Descriptor = new InventoryDescriptor(value.InventoryController.Inventory, FikaGlobals.SearchControllerSerializer)
			};
			SendDataToPeer(ref packet, DeliveryMethod.ReliableOrdered, peer);
		}
	}

	public void SendReusableToAll<T>(T packet, DeliveryMethod deliveryMethod, NetPeer peerToExlude = null) where T : class, IReusable, new()
	{
		if (_netServer == null || _netServer.ConnectedPeersCount == 0)
		{
			packet.Flush();
			return;
		}
		_dataWriter.Reset();
		_dataWriter.PutEnum(NetworkUtils.EPacketType.Serializable);
		_packetProcessor.Write(_dataWriter, packet);
		if (peerToExlude != null)
		{
			_netServer.SendToAll(_dataWriter.AsReadOnlySpan(), deliveryMethod, peerToExlude);
		}
		else
		{
			_netServer.SendToAll(_dataWriter.AsReadOnlySpan(), deliveryMethod);
		}
		packet.Flush();
	}

	public void SendVOIPData(System.ArraySegment<byte> data, DeliveryMethod deliveryMethod, NetPeer peer = null)
	{
		if (peer == null)
		{
			_logger.LogError("SendVOIPData: peer was null!");
			return;
		}
		_dataWriter.Reset();
		_dataWriter.PutEnum(NetworkUtils.EPacketType.VOIP);
		_dataWriter.Put((System.ReadOnlySpan<byte>)data.AsSpan());
		peer.Send(_dataWriter.AsReadOnlySpan(), deliveryMethod);
	}

	public void SendBTRPacket(ref ShapshotBTRMessage data)
	{
		if (_netServer == null || _netServer.ConnectedPeersCount == 0)
		{
			return;
		}
		_dataWriter.Reset();
		_dataWriter.PutEnum(NetworkUtils.EPacketType.BTR);
		_dataWriter.PutUnmanaged(data);
		_netServer.SendToAll(_dataWriter.AsReadOnlySpan(), DeliveryMethod.Unreliable);
	}

	public void SendStashes()
	{
		if (!Singleton<GameWorld>.Instantiated)
		{
			return;
		}
		StashesPacket packet = default;
		GameWorld instance = Singleton<GameWorld>.Instance;
		if (instance.BtrController?.TransferItemsController != null)
		{
			packet.HasBTR = true;
			int count = instance.BtrController.TransferItemsController._transferContainers.Count;
			packet.BTRStashes = new Stash[count];
			for (int i = 0; i < count; i++)
			{
				packet.BTRStashes[i] = instance.BtrController.TransferItemsController._transferContainers[i];
			}
		}
		if (instance.TransitController?.TransferItemsController != null)
		{
			packet.HasTransit = true;
			int count2 = instance.TransitController.TransferItemsController._transferContainers.Count;
			packet.TransitStashes = new Stash[count2];
			for (int j = 0; j < count2; j++)
			{
				packet.TransitStashes[j] = instance.TransitController.TransferItemsController._transferContainers[j];
			}
		}
		SendData(ref packet, DeliveryMethod.ReliableOrdered, broadcast: true);
	}

	public void OnPeerConnected(NetPeer peer)
	{
		FikaNotifications.DisplayMessageNotification(string.Format("F_Client_PeerConnected".Localized(), peer.Port), ENotificationDurationType.Default, ENotificationIconType.Friend);
		ManualLogSource logger = _logger;
		BepInExInfoLogInterpolatedStringHandler bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(35, 3, out var isEnabled);
		if (isEnabled)
		{
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral("Connection established with ");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(peer.Address);
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral(":");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(peer.Port);
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral(", id: ");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(peer.Id);
		}
		logger.LogInfo(bepInExInfoLogInterpolatedStringHandler);
		HasHadPeer = true;
		PlayerAmount++;
		FikaEventDispatcher.DispatchEvent(new PeerConnectedEvent(peer, this));
		SendGenericPacket(EGenericSubPacketType.UpdateBackendData, UpdateBackendData.FromValue(PlayerAmount), broadcast: true);
		LoadingScreenPlayersPacket packet = LoadingScreenUI.Instance.GetPlayersPacket();
		SendDataToPeer(ref packet, DeliveryMethod.ReliableUnordered, peer);
		LoadingScreenPacket[] latestStates = LoadingScreenUI.Instance.GetLatestStates();
		for (int i = 0; i < latestStates.Length; i++)
		{
			LoadingScreenPacket packet2 = latestStates[i];
			SendDataToPeer(ref packet2, DeliveryMethod.ReliableUnordered, peer);
		}
	}

	public void OnNetworkError(IPEndPoint endPoint, SocketError socketErrorCode)
	{
		_logger.LogError("[SERVER] error " + socketErrorCode);
	}

	public void OnNetworkReceiveUnconnected(IPEndPoint remoteEndPoint, NetPacketReader reader, UnconnectedMessageType messageType)
	{
		bool flag = false;
		if (_coopHandler != null && _coopHandler.LocalGameInstance != null && FikaSingleton<IFikaGame>.Instance.GameController.RaidStarted)
		{
			flag = true;
		}
		string result;
		if (messageType == UnconnectedMessageType.Broadcast)
		{
			_logger.LogInfo("[SERVER] Received discovery request. Send discovery response");
			NetDataWriter netDataWriter = new NetDataWriter();
			netDataWriter.Put(1);
			_netServer.SendUnconnectedMessage(netDataWriter.AsReadOnlySpan(), remoteEndPoint);
		}
		else if (reader.TryGetString(out result))
		{
			NetDataWriter netDataWriter2 = new NetDataWriter();
			string text = FikaBackendUtils.ServerGuid.ToString();
			if (result == text)
			{
				netDataWriter2.Put(flag ? "fika.inprogress" : "fika.hello");
				_netServer.SendUnconnectedMessage(netDataWriter2.AsReadOnlySpan(), remoteEndPoint);
				return;
			}
			ManualLogSource logger = _logger;
			BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(42, 1, out var isEnabled);
			if (isEnabled)
			{
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral("PingingRequest::Data was not as expected: ");
				bepInExErrorLogInterpolatedStringHandler.AppendFormatted(result);
			}
			logger.LogError(bepInExErrorLogInterpolatedStringHandler);
			netDataWriter2.Put("fika.reject");
			_netServer.SendUnconnectedMessage(netDataWriter2.AsReadOnlySpan(), remoteEndPoint);
		}
		else
		{
			_logger.LogError("PingingRequest: Could not parse string");
		}
	}

	public void OnNetworkLatencyUpdate(NetPeer peer, int latency)
	{
	}

	public void OnConnectionRequest(ConnectionRequest request)
	{
		bool raidStarted = _coopHandler != null && _coopHandler.LocalGameInstance != null && FikaSingleton<IFikaGame>.Instance.GameController.RaidStarted;
		if (FikaProtocol.TryReadConnection(request.Data, raidStarted, out var rejection, out var scavLateJoin))
		{
			NetPeer netPeer = request.Accept();
			if (scavLateJoin && netPeer != null)
			{
				_scavLateJoinPeers.Add(netPeer);
				ManualLogSource logger = _logger;
				BepInExInfoLogInterpolatedStringHandler bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(47, 1, out var isEnabled);
				if (isEnabled)
				{
					bepInExInfoLogInterpolatedStringHandler.AppendLiteral("Accepted a player scav into the running raid (");
					bepInExInfoLogInterpolatedStringHandler.AppendFormatted(netPeer.Address);
					bepInExInfoLogInterpolatedStringHandler.AppendLiteral(")");
				}
				logger.LogInfo(bepInExInfoLogInterpolatedStringHandler);
			}
		}
		else
		{
			_dataWriter.Reset();
			_dataWriter.Put(rejection);
			request.Reject(_dataWriter);
		}
	}

	public void OnPeerDisconnected(NetPeer peer, DisconnectInfo disconnectInfo)
	{
		if (_readyPeers.Remove(peer) && ReadyClients > 0)
		{
			ReadyClients--;
		}
		_scavLateJoinPeers.Remove(peer);
		_assignedPeerProfiles.Remove(peer);
		_assignedPeerNetIds.Remove(peer);
		RaidInteractionSync.OnDisconnected(peer.Player);
		ManualLogSource logger = _logger;
		BepInExInfoLogInterpolatedStringHandler bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(26, 2, out var isEnabled);
		if (isEnabled)
		{
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral("Peer disconnected ");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(peer.Port);
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral(", info: ");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(disconnectInfo.Reason);
		}
		logger.LogInfo(bepInExInfoLogInterpolatedStringHandler);
		if (disconnectInfo.Reason != DisconnectReason.RemoteConnectionClose)
		{
			string format = "F_Client_PeerDisconnected".Localized();
			InlineArray2<object> buffer = default;
			buffer[0] = peer.Port;
			buffer[1] = disconnectInfo.Reason;
			FikaNotifications.DisplayMessageNotification(string.Format(format, (System.ReadOnlySpan<object?>)buffer), ENotificationDurationType.Default, ENotificationIconType.Alert);
		}
		if (peer.Tag is string text)
		{
			ClientDisconnected clientDisconnected = ClientDisconnected.FromValue(text);
			clientDisconnected.Execute();
			SendGenericPacket(EGenericSubPacketType.ClientDisconnected, clientDisconnected, broadcast: true, peer);
		}
		PlayerAmount--;
		SendGenericPacket(EGenericSubPacketType.UpdateBackendData, UpdateBackendData.FromValue(PlayerAmount), broadcast: true);
		if (_netServer.ConnectedPeersCount == 0)
		{
			TimeSinceLastPeerDisconnected = System.DateTime.Now;
		}
		if (FikaBackendUtils.IsHeadless && _netServer.ConnectedPeersCount == 0)
		{
			AsyncWorker.RunInMainTread((System.Action)DisconnectHeadless);
		}
		FikaEventDispatcher.DispatchEvent(new PeerDisconnectedEvent(peer, this));
	}

	private void DisconnectHeadless()
	{
		if (_netServer.ConnectedPeersCount == 0)
		{
			if (!FikaSingleton<IFikaGame>.Instantiated)
			{
				_logger.LogError("Headless is trying to disconnect when there is no FikaGame started, stopping client...");
				Application.Quit();
			}
			else
			{
				FikaSingleton<IFikaGame>.Instance.Stop(null, ExitStatus.Survived, "");
			}
		}
	}

	public void OnNetworkReceive(NetPeer peer, NetPacketReader reader, byte channelNumber, DeliveryMethod deliveryMethod)
	{
		LoadSync.NotePeerPacket("host receive");
		bool flag = reader.GetByte() == 1;
		int position = reader.Position;
		switch (reader.GetEnum<NetworkUtils.EPacketType>())
		{
		case NetworkUtils.EPacketType.Serializable:
			while (reader.AvailableBytes > 0)
			{
				int position2 = reader.Position;
				ushort num = reader.PeekUShort();
				bool flag2 = flag && num != NetPacketProcessor.PacketId<FinalMissionPacket>() && num != NetPacketProcessor.PacketId<FinalMissionQuestPacket>() && num != NetPacketProcessor.PacketId<InRaidQuestPacket>() && num != NetPacketProcessor.PacketId<TextMessagePacket>() && num != NetPacketProcessor.PacketId<LoadingScreenPlayersPacket>() && num != NetPacketProcessor.PacketId<LoadingScreenPacket>() && num != NetPacketProcessor.PacketId<BotStatePacket>() && num != NetPacketProcessor.PacketId<BTRInteractionPacket>();
				if (num == NetPacketProcessor.PacketId<WorldPacket>() && peer.Player == null)
				{
					flag2 = false;
				}
				if (num == NetPacketProcessor.PacketId<QuestConditionPacket>() || num == NetPacketProcessor.PacketId<QuestItemPacket>() || num == NetPacketProcessor.PacketId<QuestDropItemPacket>())
				{
					flag2 = false;
				}
				if (num == NetPacketProcessor.PacketId<WeaponPacket>())
				{
					reader.GetUShort();
					flag2 = flag2 && peer.Player != null && reader.GetInt() == peer.Player.NetId;
					reader.SetPosition(position2);
				}
				if (num == NetPacketProcessor.PacketId<ClearSnapshotterPacket>())
				{
					reader.GetUShort();
					flag2 = flag2 && peer.Player != null && reader.GetInt() == peer.Player.NetId;
					reader.SetPosition(position2);
				}
				if (num == NetPacketProcessor.PacketId<GenericPacket>())
				{
					reader.GetUShort();
					int num2 = reader.GetInt();
					EGenericSubPacketType eGenericSubPacketType = reader.GetEnum<EGenericSubPacketType>();
					if (!_assignedPeerNetIds.TryGetValue(peer, out var value) || num2 != value || IsHostOnlyGenericPacket(eGenericSubPacketType) || eGenericSubPacketType == EGenericSubPacketType.SendCharacter)
					{
						flag2 = false;
					}
					else
					{
						switch (eGenericSubPacketType)
						{
						case EGenericSubPacketType.ClientExtract:
							flag2 = flag2 && peer.Player != null && reader.GetInt() == peer.Player.NetId;
							break;
						case EGenericSubPacketType.MuffledState:
							flag2 = flag2 && peer.Player != null && reader.GetInt() == peer.Player.NetId;
							break;
						case EGenericSubPacketType.InventoryOperation:
							flag2 = false;
							break;
						case EGenericSubPacketType.DialogEntry:
							flag2 = false;
							break;
						case EGenericSubPacketType.CharacterAck:
							flag2 = false;
							break;
						}
					}
					reader.SetPosition(position2);
				}
				if (num == NetPacketProcessor.PacketId<CommonPlayerPacket>())
				{
					reader.GetUShort();
					int netId = reader.GetInt();
					ECommonSubPacketType type = reader.GetEnum<ECommonSubPacketType>();
					flag2 = flag2 && CanPeerSendCommonPlayerPacket(peer, netId, type);
					reader.SetPosition(position2);
				}
				_packetProcessor.ReadPacket(reader, peer);
				if (flag2)
				{
					_dataWriter.Reset();
					_dataWriter.PutEnum(NetworkUtils.EPacketType.Serializable);
					_dataWriter.Put((System.ReadOnlySpan<byte>)reader.RawData.AsSpan(position2, reader.Position - position2));
					_netServer.SendToAll(_dataWriter.AsReadOnlySpan(), deliveryMethod, peer);
				}
			}
			break;
		case NetworkUtils.EPacketType.PlayerState:
		{
			double remoteTime = reader.GetDouble();
			double networkTime = NetworkTimeSync.NetworkTime;
			PlayerStateData packet = reader.GetUnmanaged<PlayerStateData>();
			if (!(peer.Player == null) && packet.NetId == peer.Player.NetId && _coopHandler.Players.TryGetValue(packet.NetId, out var value2))
			{
				PlayerStateSnapshot snapshot = new PlayerStateSnapshot(in packet, remoteTime, networkTime);
				value2.Snapshotter.AddSnapshot(in snapshot);
				if (flag)
				{
					_netServer.SendToAll(reader.RawData.AsSpan(position, reader.Position - position), deliveryMethod, peer);
				}
			}
			break;
		}
		case NetworkUtils.EPacketType.VOIP:
			if (VOIPServer != null)
			{
				VOIPServer.NetworkReceivedPacket(new FikaVOIPPeer(new RemotePeer(peer)), reader.GetRemainingBytesSegment().ToNative());
			}
			break;
		case NetworkUtils.EPacketType.BTR:
			break;
		}
	}

	private static bool IsHostOnlyGenericPacket(EGenericSubPacketType type)
	{
		switch (type)
		{
		case EGenericSubPacketType.ClientConnected:
		case EGenericSubPacketType.ClientDisconnected:
		case EGenericSubPacketType.UpdateBackendData:
		case EGenericSubPacketType.BorderZone:
		case EGenericSubPacketType.Mine:
		case EGenericSubPacketType.SpawnBTR:
		case EGenericSubPacketType.CharacterSync:
		case EGenericSubPacketType.OperationCallback:
		case EGenericSubPacketType.SyncableItem:
		case EGenericSubPacketType.SpawnAI:
			return true;
		default:
			return false;
		}
	}

	private bool CanPeerSendCommonPlayerPacket(NetPeer peer, int netId, ECommonSubPacketType type)
	{
		if (peer.Player == null)
		{
			return false;
		}
		if (peer.Player.NetId == netId)
		{
			return true;
		}
		if (type - 11 <= ECommonSubPacketType.WorldInteraction || type - 16 <= ECommonSubPacketType.WorldInteraction)
		{
			return true;
		}
		return false;
	}

	internal void ResetReadyClients()
	{
		ReadyClients = 0;
		_readyPeers?.Clear();
	}

	public void RegisterPacket<T>(System.Action<T> handle) where T : INetSerializable, new()
	{
		_packetProcessor.SubscribeNetSerializable(handle);
	}

	public void RegisterPacket<T, TUserData>(System.Action<T, TUserData> handle) where T : INetSerializable, new()
	{
		_packetProcessor.SubscribeNetSerializable(handle);
	}

	public void RegisterReusable<T>(System.Action<T> handle) where T : class, IReusable, new()
	{
		_packetProcessor.SubscribeReusable(handle);
	}

	public void RegisterReusable<T, TUserData>(System.Action<T, TUserData> handle) where T : class, IReusable, new()
	{
		_packetProcessor.SubscribeReusable(handle);
	}

	public void RegisterNetReusable<T>(System.Action<T> handle) where T : class, INetReusable, new()
	{
		_packetProcessor.SubscribeNetReusable(handle);
	}

	public void RegisterNetReusable<T, TUserData>(System.Action<T, TUserData> handle) where T : class, INetReusable, new()
	{
		_packetProcessor.SubscribeNetReusable(handle);
	}

	public void RegisterCustomType<T>(System.Action<NetDataWriter, T> writeDelegate, System.Func<NetDataReader, T> readDelegate)
	{
		_packetProcessor.RegisterNestedType(writeDelegate, readDelegate);
	}

	public void UnregisterPacket<T>() where T : INetSerializable
	{
		if (!_packetProcessor.RemoveSubscription<T>())
		{
			ManualLogSource logger = _logger;
			BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(51, 1, out var isEnabled);
			if (isEnabled)
			{
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral("Failed to remove ");
				bepInExErrorLogInterpolatedStringHandler.AppendFormatted(typeof(T).Name);
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral(" from the packet subscription list");
			}
			logger.LogError(bepInExErrorLogInterpolatedStringHandler);
		}
	}

	public void UnregisterNetReusable<T>() where T : INetReusable
	{
		if (!_packetProcessor.RemoveSubscription<T>())
		{
			ManualLogSource logger = _logger;
			BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(51, 1, out var isEnabled);
			if (isEnabled)
			{
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral("Failed to remove ");
				bepInExErrorLogInterpolatedStringHandler.AppendFormatted(typeof(T).Name);
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral(" from the packet subscription list");
			}
			logger.LogError(bepInExErrorLogInterpolatedStringHandler);
		}
	}

	public void PrintStatistics()
	{
		_logger.LogInfo("..:: Fika Server Session Statistics ::..");
		ManualLogSource logger = _logger;
		BepInExInfoLogInterpolatedStringHandler bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(14, 1, out var isEnabled);
		if (isEnabled)
		{
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral("Sent packets: ");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(_netServer.Statistics.PacketsSent);
		}
		logger.LogInfo(bepInExInfoLogInterpolatedStringHandler);
		ManualLogSource logger2 = _logger;
		bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(11, 1, out isEnabled);
		if (isEnabled)
		{
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral("Sent data: ");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(FikaGlobals.FormatFileSize(_netServer.Statistics.BytesSent));
		}
		logger2.LogInfo(bepInExInfoLogInterpolatedStringHandler);
		ManualLogSource logger3 = _logger;
		bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(18, 1, out isEnabled);
		if (isEnabled)
		{
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral("Received packets: ");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(_netServer.Statistics.PacketsReceived);
		}
		logger3.LogInfo(bepInExInfoLogInterpolatedStringHandler);
		ManualLogSource logger4 = _logger;
		bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(15, 1, out isEnabled);
		if (isEnabled)
		{
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral("Received data: ");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(FikaGlobals.FormatFileSize(_netServer.Statistics.BytesReceived));
		}
		logger4.LogInfo(bepInExInfoLogInterpolatedStringHandler);
		ManualLogSource logger5 = _logger;
		bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(14, 1, out isEnabled);
		if (isEnabled)
		{
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral("Packet loss: ");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(_netServer.Statistics.PacketLossPercent);
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral("%");
		}
		logger5.LogInfo(bepInExInfoLogInterpolatedStringHandler);
		ManualLogSource logger6 = _logger;
		bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(14, 1, out isEnabled);
		if (isEnabled)
		{
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral("Time in raid: ");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(_startTime - System.DateTime.Now, "hh\\h\\ mm\\m\\ ss\\s");
		}
		logger6.LogInfo(bepInExInfoLogInterpolatedStringHandler);
	}

	public void ToggleAdminUI()
	{
		if ((UnityEngine.Object)(object)_raidAdminUIScript != null)
		{
			_raidAdminUIScript.Toggle();
		}
	}

	public void OnNatIntroductionRequest(IPEndPoint localEndPoint, IPEndPoint remoteEndPoint, string token)
	{
	}

	public void OnNatIntroductionSuccess(IPEndPoint targetEndPoint, NatAddressType type, string token)
	{
	}

	public NetPeer GetPeerById(int id)
	{
		return (NetPeer)_netServer.GetPeerById(id);
	}

	internal int ConnectedPeersNotExtracted()
	{
		try
		{
			System.Collections.Generic.List<int> list = CoopHandler?.ExtractedPlayers;
			if (list == null)
			{
				return _netServer.ConnectedPeersCount;
			}
			int num = 0;
			foreach (NetPeer item in _netServer)
			{
				if (item != null)
				{
					NetPeer netPeer = item;
					if (netPeer.ConnectionState == ConnectionState.Connected && (_assignedPeerNetIds == null || !_assignedPeerNetIds.TryGetValue(netPeer, out var value) || !list.Contains(value)))
					{
						num++;
					}
				}
			}
			return num;
		}
		catch (System.Exception)
		{
			return _netServer.ConnectedPeersCount;
		}
	}

	public void StopNatIntroduceRoutine()
	{
		_cts?.Cancel();
	}

	internal bool AllPeersOnCurrentCharacterTable()
	{
		try
		{
			ushort current = CharacterSyncVersion.Current;
			foreach (System.Collections.Generic.KeyValuePair<NetPeer, ushort> characterSyncAck in _characterSyncAcks)
			{
				if (characterSyncAck.Value < current)
				{
					return false;
				}
			}
			return _netServer == null || _characterSyncAcks.Count >= _netServer.ConnectedPeersCount;
		}
		catch (System.Exception)
		{
			return true;
		}
	}

	internal void CacheRawCharacterPayload(int netId, RawProfilePayload raw)
	{
		if (netId > 0 && raw != null && raw.Compressed != null && raw.Compressed.Length != 0)
		{
			_rawCharacterPayloads[netId] = raw;
		}
	}

	internal bool TryGetRawCharacterPayload(int netId, out RawProfilePayload raw)
	{
		return _rawCharacterPayloads.TryGetValue(netId, out raw);
	}

	internal int ForgetRawCharacterPayload(int netId)
	{
		return _rawCharacterPayloads.Remove(netId) ? 1 : 0;
	}

	internal void ClearRawCharacterPayloads()
	{
		_rawCharacterPayloads.Clear();
	}

	private RawProfilePayload GetOrCreateVisualProfilePayload(Profile profile)
	{
		if (profile == null)
		{
			return null;
		}
		if (_rawVisualProfilePayloads.TryGetValue(profile, out RawProfilePayload raw) && raw != null)
		{
			return raw;
		}
		raw = FikaSerializationExtensions.CreateRawProfilePayload(profile);
		if (raw != null)
		{
			_rawVisualProfilePayloads[profile] = raw;
		}
		return raw;
	}

	private RawProfilePayload GetOrCreateCharacterProfilePayload(int netId, Profile profile, MongoID controllerId, ushort firstOperationId)
	{
		if (profile == null)
		{
			return null;
		}
		bool cacheAllowed = !IsRaidStarted();
		if (cacheAllowed && _rawCharacterProfilePayloads.TryGetValue(netId, out CachedCharacterProfilePayload cached) && cached != null && Il2CppSystem.Object.ReferenceEquals(cached.Profile, profile) && object.Equals(cached.ControllerId, controllerId) && cached.FirstOperationId == firstOperationId)
		{
			return cached.Raw;
		}
		RawProfilePayload raw = FikaSerializationExtensions.CreateRawProfilePayload(profile);
		if (cacheAllowed && raw != null)
		{
			_rawCharacterProfilePayloads[netId] = new CachedCharacterProfilePayload
			{
				Profile = profile,
				ControllerId = controllerId,
				FirstOperationId = firstOperationId,
				Raw = raw
			};
		}
		return raw;
	}

	private static bool IsRaidStarted()
	{
		IFikaGame game = FikaSingleton<IFikaGame>.Instance;
		return game != null && game.GameController != null && game.GameController.RaidStarted;
	}

	internal void NoteCharacterSyncAck(NetPeer peer, ushort version)
	{
		if (peer != null)
		{
			_characterSyncAcks[peer] = version;
		}
	}

	internal string ResetPerRaidSyncState(string reason)
	{
		string result = "acks=" + _characterSyncAcks.Count + " hostReady=" + HostReady + " raidInitialized=" + RaidInitialized + " locationReceived=" + LocationReceived + " readyClients=" + ReadyClients;
		_characterSyncAcks.Clear();
		_lastCharacterSyncVersion = 0;
		_lastCharacterSyncFingerprint = 0;
		CharacterSyncConfirmationActive = false;
		_rawCharacterPayloads.Clear();
		_rawVisualProfilePayloads.Clear();
		_rawCharacterProfilePayloads.Clear();
		HostReady = false;
		RaidInitialized = false;
		ResetReadyClients();
		LocationReceived = false;
		return result;
	}

	internal int ClientsNotSyncedToCurrent(out ushort current)
	{
		current = CharacterSyncVersion.Current;
		try
		{
			int num = 0;
			foreach (NetPeer item in _netServer)
			{
				if (item != null)
				{
					NetPeer netPeer = item;
					if (netPeer.ConnectionState == ConnectionState.Connected && (!_characterSyncAcks.TryGetValue(netPeer, out var value) || value < current))
					{
						num++;
					}
				}
			}
			return num;
		}
		catch (System.Exception)
		{
			return _netServer.ConnectedPeersCount;
		}
	}

	internal System.Collections.Generic.List<NetPeer> GetPeersNotSyncedToCurrent(out ushort current)
	{
		current = CharacterSyncVersion.Current;
		System.Collections.Generic.List<NetPeer> peers = new();
		try
		{
			if (_netServer == null)
			{
				return peers;
			}
			foreach (NetPeer item in _netServer)
			{
				if (item == null || item.ConnectionState != ConnectionState.Connected)
				{
					continue;
				}
				if (!_characterSyncAcks.TryGetValue(item, out ushort acked) || acked < current)
				{
					peers.Add(item);
				}
			}
		}
		catch (System.Exception)
		{
		}
		return peers;
	}

	internal int BroadcastAllCharacters(string reason)
	{
		return BroadcastAllCharacters(reason, null);
	}

	internal int BroadcastAllCharacters(string reason, System.Collections.Generic.List<NetPeer> onlyPeers)
	{
		CoopHandler coopHandler = CoopHandler;
		if (coopHandler?.Players == null || (onlyPeers != null && onlyPeers.Count == 0))
		{
			return 0;
		}
		int num = 0;
		foreach (System.Collections.Generic.KeyValuePair<int, FikaPlayer> player in coopHandler.Players)
		{
			try
			{
				FikaPlayer value = player.Value;
				if (value == null)
				{
					continue;
				}
				if (onlyPeers == null)
				{
					SendCharacterPacket sendCharacterPacket = CreateCharacterPacket(value);
					SendGenericPacket(EGenericSubPacketType.SendCharacter, sendCharacterPacket);
					num++;
					continue;
				}
				foreach (NetPeer peer in onlyPeers)
				{
					if (peer == null || peer.ConnectionState != ConnectionState.Connected)
					{
						continue;
					}
					try
					{
						SendCharacterPacket sendCharacterPacket = CreateCharacterPacket(value);
						SendGenericPacketToPeer(EGenericSubPacketType.SendCharacter, sendCharacterPacket, peer);
						num++;
					}
					catch (System.Exception ex)
					{
						FikaGlobals.LogWarning($"[CharSync] could not send character {player.Key} to peer {peer.Id}: {ex.GetType().Name}: {ex.Message}", "BroadcastAllCharacters");
					}
				}
			}
			catch (System.Exception ex)
			{
				FikaGlobals.LogWarning($"[CharSync] could not broadcast character {player.Key}: {ex.GetType().Name}: {ex.Message}", "BroadcastAllCharacters");
			}
		}
		string target = onlyPeers == null ? "everyone" : onlyPeers.Count + " unsynced peer(s)";
		FikaGlobals.LogInfo($"[CharSync] host pushed {num} character packet(s) to {target} - {reason}", "BroadcastAllCharacters");
		return num;
	}

	private SendCharacterPacket CreateCharacterPacket(FikaPlayer value)
	{
		MongoID controllerId = value.InventoryController.CurrentId;
		ushort firstOperationId = value.InventoryController.NextOperationId;
		SendCharacterPacket sendCharacterPacket = SendCharacterPacket.FromValue(new PlayerInfoPacket
		{
			Profile = value.Profile,
			RawProfile = GetOrCreateCharacterProfilePayload(value.NetId, value.Profile, controllerId, firstOperationId),
			ControllerId = controllerId,
			FirstOperationId = firstOperationId
		}, value.HealthController.IsAlive, value.IsAI, value.Transform.position, value.NetId, value.CaptureRevivalState());
		if (value.ActiveHealthController != null)
		{
			sendCharacterPacket.PlayerInfoPacket.HealthByteArray = value.ActiveHealthController.SerializeState();
		}
		else
		{
			ObservedPlayer observedPlayer = value.TryCast<ObservedPlayer>();
			if ((object)observedPlayer != null)
			{
				sendCharacterPacket.PlayerInfoPacket.HealthByteArray = observedPlayer.NetworkHealthController.Store().SerializeHealthInfo();
			}
			else
			{
				sendCharacterPacket.PlayerInfoPacket.HealthByteArray = value.Profile.Health.SerializeHealthInfo();
			}
		}
		if (value.HandsController != null)
		{
			sendCharacterPacket.PlayerInfoPacket.ControllerType = HandsControllerTypeConvert.FromController(value.HandsController);
			sendCharacterPacket.PlayerInfoPacket.ItemId = value.HandsController.Item?.Id;
			sendCharacterPacket.PlayerInfoPacket.IsStationary = value.MovementContext.IsStationaryWeaponInHands;
		}
		return sendCharacterPacket;
	}

	private async Task NatIntroduceTask(string natPunchServerIP, int natPunchServerPort, string token, System.Threading.CancellationToken ct = default(System.Threading.CancellationToken))
	{
		_logger.LogInfo("Send NAT Introduce Request task started.");
		while (!ct.IsCancellationRequested)
		{
			_netServer.NatPunchModule.SendNatIntroduceRequest(natPunchServerIP, natPunchServerPort, token);
			await Task.Delay(System.TimeSpan.FromSeconds(15L));
		}
		_logger.LogInfo("Send NAT Introduce Request task stopped.");
	}

	public InventoryOperationHandler GetHandler()
	{
		return _inventoryOperationHandlerPool.Get();
	}

	public void ReturnHandler(InventoryOperationHandler handler)
	{
		_inventoryOperationHandlerPool.ReturnHandler(handler);
	}

	internal void BroadcastBtrSpawn(BtrSpawnOnThePathEvent spawn)
	{
		GameWorld instance = Singleton<GameWorld>.Instance;
		if (!(instance == null))
		{
			if (_btrSpawnWorld == null || _btrSpawnWorld.Pointer != instance.Pointer)
			{
				_btrSpawnGeneration = 0u;
			}
			_btrSpawnWorld = instance;
			_btrSpawnGeneration++;
			_btrSpawnPlayerRaidId = spawn.PlayerRaidId;
			_btrSpawnPosition = spawn.Position;
			_btrSpawnRotation = spawn.Rotation;
			SendGenericPacket(EGenericSubPacketType.SpawnBTR, BtrSpawn.FromValue(spawn.Position, spawn.Rotation, spawn.PlayerRaidId, _btrSpawnGeneration), broadcast: true);
		}
	}

	private void SendMapStateSnapshot(Player player, NetPeer peer)
	{
		GameWorld instance = Singleton<GameWorld>.Instance;
		TransitController transitController = instance?.TransitController;
		if (transitController != null)
		{
			if (transitController.summonedTransits.TryGetValue(player.ProfileId, out var value))
			{
				SyncTransitControllersPacket packet = new SyncTransitControllersPacket
				{
					ProfileId = player.ProfileId,
					RaidId = value.raidId,
					Count = value.count,
					Maps = value.maps,
					Events = value.events
				};
				SendDataToPeer(ref packet, DeliveryMethod.ReliableOrdered, peer);
			}
			TransitEventPacket packet2 = FikaWorldControllers.Find<FikaHostTransitController>(transitController)?.CreateInitialization(player) ?? CreateNativeTransitInitialization(transitController, player, (FikaSingleton<IFikaGame>.Instance?.GameController?.RaidSettings?.SelectedDateTime).GetValueOrDefault());
			if (packet2 != null)
			{
				SendDataToPeer(ref packet2, DeliveryMethod.ReliableOrdered, peer);
			}
			else
			{
				ManualLogSource logger = _logger;
				BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(106, 1, out var isEnabled);
				if (isEnabled)
				{
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("[Transit] No initialization snapshot could be built for ");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(player?.ProfileId);
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("; the peer keeps its locally created transit state");
				}
				logger.LogWarning(bepInExWarningLogInterpolatedStringHandler);
			}
			foreach (TransitPoint value4 in transitController.pointsById.Values)
			{
				if (transitController.transitPlayers.ContainsKey(player.ProfileId) && value4._playerGroups.TryGetValue(player.ProfileId, out var value2))
				{
					value4.SendTimer(player.ProfileId, value2);
					if (value4._groupSize.TryGetValue(value2, out var value3))
					{
						Il2CppSystem.Collections.Generic.Dictionary<int, byte> dictionary = new Il2CppSystem.Collections.Generic.Dictionary<int, byte>();
						dictionary.Add(player.RaidId, (byte)System.Math.Clamp(value3, 0, 255));
						TransitEventPacket packet3 = new TransitEventPacket
						{
							EventType = TransitEventPacket.ETransitEventType.GroupSize,
							TransitEvent = new TransitGroupSizeEvent
							{
								PointId = value4.parameters.id,
								Sizes = dictionary
							}
						};
						SendDataToPeer(ref packet3, DeliveryMethod.ReliableOrdered, peer);
					}
				}
			}
		}
		HostRunddansController hostRunddansController = FikaWorldControllers.Find<HostRunddansController>(instance.RunddansController);
		if (hostRunddansController != null)
		{
			EventControllerEventPacket packet4 = hostRunddansController.CreateSnapshot();
			SendDataToPeer(ref packet4, DeliveryMethod.ReliableOrdered, peer);
			if (hostRunddansController.EventStarted)
			{
				EventControllerEventPacket packet5 = new EventControllerEventPacket
				{
					Type = EventControllerEventPacket.EEventType.StartedEvent
				};
				SendDataToPeer(ref packet5, DeliveryMethod.ReliableOrdered, peer);
			}
		}
		KolotunController kolotunController = instance.KolotunController;
		if ((object)kolotunController != null)
		{
			KolotunStatePacket packet6 = new KolotunStatePacket
			{
				IsActive = kolotunController.IsActive,
				EventStage = kolotunController.EventStage
			};
			SendDataToPeer(ref packet6, DeliveryMethod.ReliableOrdered, peer);
		}
		if (_btrSpawnGeneration != 0 && _btrSpawnWorld != null && _btrSpawnWorld.Pointer == instance.Pointer)
		{
			BtrController btrController = instance.BtrController;
			if ((object)btrController != null)
			{
				BTRView btrView = btrController.BtrView;
				Vector3 position = ((btrView != null) ? btrView.transform.position : _btrSpawnPosition);
				Quaternion rotation = ((btrView != null) ? btrView.transform.rotation : _btrSpawnRotation);
				SendGenericPacketToPeer(EGenericSubPacketType.SpawnBTR, BtrSpawn.FromValue(position, rotation, _btrSpawnPlayerRaidId, _btrSpawnGeneration), peer);
				_dataWriter.Reset();
				_dataWriter.PutEnum(NetworkUtils.EPacketType.BTR);
				_dataWriter.PutUnmanaged(btrController._offlineSyncPacket);
				peer.Send(_dataWriter.AsReadOnlySpan(), DeliveryMethod.ReliableOrdered);
			}
		}
	}

	private TransitEventPacket CreateNativeTransitInitialization(TransitController transit, Player player, EDateTime fallbackTime)
	{
		if (player == null || transit == null)
		{
			return null;
		}
		ushort num;
		bool flag;
		if (transit.summonedTransits.TryGetValue(player.ProfileId, out var value))
		{
			num = (ushort)System.Math.Clamp(value.count, 0, 65535);
			flag = value.events;
		}
		else
		{
			TransitSettings transitData = FikaBackendUtils.TransitData;
			num = (ushort)System.Math.Clamp(transitData?.transitionCount ?? 0, 0, 65535);
			flag = transitData != null && transitData.transitionType.HasFlagNoBox(ELocationTransition.Event);
			ManualLogSource logger = _logger;
			BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(127, 3, out var isEnabled);
			if (isEnabled)
			{
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral("[Transit] No host side transit history for ");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(player.ProfileId);
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral("; sending an initialization snapshot from the raid transition state (count=");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(num);
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral(", event=");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(flag);
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral(")");
			}
			logger.LogWarning(bepInExWarningLogInterpolatedStringHandler);
		}
		Il2CppSystem.Collections.Generic.Dictionary<int, LocationSettings.Location.TransitParameters> dictionary = new Il2CppSystem.Collections.Generic.Dictionary<int, LocationSettings.Location.TransitParameters>();
		Il2CppSystem.Collections.Generic.Dictionary<int, bool> dictionary2 = new Il2CppSystem.Collections.Generic.Dictionary<int, bool>();
		System.Collections.Generic.List<int> list = new System.Collections.Generic.List<int>();
		int registeredPointId = -1;
		foreach (Il2CppSystem.Collections.Generic.KeyValuePair<int, TransitPoint> item in transit.pointsById)
		{
			TransitPoint value2 = item.Value;
			if (value2.parameters.active)
			{
				dictionary.Add(item.Key, value2.parameters);
			}
			dictionary2.Add(item.Key, value: true);
			if (value2.Enabled)
			{
				list.Add(item.Key);
			}
			if (transit.transitPlayers.ContainsKey(player.ProfileId) && value2._playerGroups.ContainsKey(player.ProfileId))
			{
				registeredPointId = item.Key;
			}
		}
		transit.profileKeys.TryGetValue(player.ProfileId, out var value3);
		EDateTime selectedTime = (transit.profileTime.TryGetValue(player.ProfileId, out var value4) ? value4 : fallbackTime);
		return new TransitEventPacket
		{
			EventType = TransitEventPacket.ETransitEventType.Init,
			TransitEvent = new TransitInitEvent
			{
				PlayerRaidId = player.RaidId,
				Points = dictionary,
				CompletedQuestRequirementMetByPointId = dictionary2,
				TransitionCount = num,
				EventPlayer = flag
			},
			EnabledPointIds = list.ToArray(),
			RegisteredPointId = registeredPointId,
			KeyId = value3,
			SelectedTime = selectedTime
		};
	}

	private void OnFinalMissionPacketReceived(FinalMissionPacket packet, NetPeer peer)
	{
		FikaFinalMissionDirector.HandleCompletion(packet, peer.Player, peer);
	}

	private void OnFinalMissionQuestPacketReceived(FinalMissionQuestPacket packet, NetPeer peer)
	{
		FikaFinalMissionDirector.ReceiveQuestStates(packet, peer.Player);
	}

	private void OnSentryAccessPacketReceived(SentryAccessPacket packet, NetPeer peer)
	{
		FikaSentryAccess.Receive(packet.ProfileId, packet.RaidId, packet.Granted, fromClient: true, packet.HostAccessYes, packet.HostAccessNo, packet.HostAllies);
	}

	private void OnPasscodeInitPacketReceived(PasscodeInitPacket packet, NetPeer peer)
	{
		if (packet.IsRequest)
		{
			RaidInteractionSync.RequestSnapshot(peer);
		}
	}

	private void OnPasscodeAttemptPacketReceived(PasscodeAttemptPacket packet, NetPeer peer)
	{
		FikaPlayer player = peer.Player;
		if (player == null || packet.NetId != player.NetId)
		{
			return;
		}
		IHealthController healthController = player.HealthController;
		if (healthController == null || !healthController.IsAlive || string.IsNullOrEmpty(packet.PasscodeId) || packet.Input == null || packet.Input.Length > 128)
		{
			return;
		}
		ClientLocalPasscodeController clientLocalPasscodeController = RaidInteractionSync.World?.PasscodeController?.TryCast<ClientLocalPasscodeController>();
		if ((object)clientLocalPasscodeController == null)
		{
			AnswerAttempt(peer, player.NetId, packet);
			return;
		}
		if (!clientLocalPasscodeController._passcodeTerminals.TryGetValue(packet.PasscodeId, out var value))
		{
			AnswerAttempt(peer, player.NetId, packet);
			return;
		}
		foreach (PasscodeTerminal item in value)
		{
			if (!(item == null) && item.NetId == packet.TerminalNetId)
			{
				if (!item.IsInteractable || Vector3.Distance(player.Position, item.transform.position) > System.Math.Max(3f, item._maxDistance))
				{
					AnswerAttempt(peer, player.NetId, packet);
					return;
				}
				clientLocalPasscodeController.HandleSubmitPasscode(player, item, packet.Input);
				bool successful = clientLocalPasscodeController._generatedPasscodes.TryGetValue(packet.PasscodeId, out var value2) && string.Equals(value2, packet.Input, System.StringComparison.Ordinal);
				item.PlayResultSound(successful, playAsLocal: false);
				return;
			}
		}
		AnswerAttempt(peer, player.NetId, packet);
	}

	private void AnswerAttempt(NetPeer peer, int netId, PasscodeAttemptPacket packet)
	{
		PasscodeResultPacket packet2 = new PasscodeResultPacket
		{
			NetId = netId,
			PasscodeId = packet.PasscodeId,
			TerminalNetId = packet.TerminalNetId,
			Successful = false
		};
		SendDataToPeer(ref packet2, DeliveryMethod.ReliableOrdered, peer);
	}

	private void OnCutsceneSkipIntentionPacketReceived(CutsceneSkipIntentionPacket packet, NetPeer peer)
	{
		if (peer.Player != null && peer.Player.NetId == packet.NetId)
		{
			RaidInteractionSync.HandleSkip(packet, peer.Player);
		}
	}

	private void OnCutsceneViewCompletePacketReceived(CutsceneViewCompletePacket packet, NetPeer peer)
	{
		if (peer.Player != null && peer.Player.NetId == packet.NetId)
		{
			RaidInteractionSync.HandleComplete(packet, peer.Player);
		}
	}

	private void OnDialogEntryPacketReceived(DialogEntryPacket packet, NetPeer peer)
	{
		if (packet.Operation == EDialogEntryOperation.RequestFullState)
		{
			SendGenericPacketToPeer(EGenericSubPacketType.DialogEntry, DialogEntryPacket.FullState(new System.Collections.Generic.Dictionary<string, int>(DialogEntryOccupancy.Current)), peer);
			return;
		}
		FikaPlayer player = peer.Player;
		if (player == null || packet.OccupantId != player.NetId || string.IsNullOrEmpty(packet.PointId))
		{
			return;
		}
		if (packet.Operation == EDialogEntryOperation.Release)
		{
			DialogEntryOccupancy.HandleReleaseRequest(packet.PointId, player.NetId);
		}
		else
		{
			if (packet.Operation != EDialogEntryOperation.Claim)
			{
				return;
			}
			IHealthController healthController = player.HealthController;
			if (healthController != null && healthController.IsAlive && !CoopHandler.ExtractedPlayers.Contains(player.NetId))
			{
				foreach (RaidDialogEntryPoint item in UnityEngine.Object.FindObjectsOfType<RaidDialogEntryPoint>(includeInactive: true))
				{
					if (item.PointId == packet.PointId && item.isActiveAndEnabled && item.DistanceCheck(player.Position))
					{
						DialogEntryOccupancy.HandleClaimRequest(packet.PointId, player.NetId);
						break;
					}
				}
			}
			DialogEntryOccupancy.Current.TryGetValue(packet.PointId, out var value);
			SendGenericPacketToPeer(EGenericSubPacketType.DialogEntry, DialogEntryPacket.Occupancy(packet.PointId, value), peer);
		}
	}

	private static SpawnSyncObjectPacket CaptureAirdrop(AirdropSynchronizableObject obj, Item item = null)
	{
		LootableContainer componentInChildren = ((Component)(object)obj).GetComponentInChildren<LootableContainer>(true);
		item = componentInChildren?.ItemOwner?.RootItem ?? item;
		if (componentInChildren == null || item == null)
		{
			return null;
		}
		if (string.IsNullOrEmpty(componentInChildren.Id))
		{
			componentInChildren.Id = item.Id;
		}
		Singleton<GameWorld>.Instance.RegisterWorldInteractionObject(componentInChildren);
		if (componentInChildren.NetId == 0)
		{
			return null;
		}
		return new SpawnSyncObjectPacket
		{
			ObjectType = SynchronizableObjectType.AirDrop,
			SubPacket = new SpawnSyncObjectSubPackets.SpawnAirdrop
			{
				ObjectId = obj.ObjectId,
				IsStatic = obj.IsStatic,
				Position = ((Component)(object)obj).transform.position,
				Rotation = ((Component)(object)obj).transform.rotation,
				AirdropType = obj.AirdropType,
				AirdropItem = item,
				ContainerId = new MongoID(componentInChildren.Id),
				NetId = componentInChildren.NetId
			}
		};
	}

	private async Task SendAirdropWhenReady(EAirdropType type, Item item, int id)
	{
		GameWorld world = Singleton<GameWorld>.Instance;
		for (int attempt = 0; attempt < 40; attempt++)
		{
			if (!(world != null))
			{
				break;
			}
			if (Singleton<GameWorld>.Instance?.Pointer != world.Pointer)
			{
				break;
			}
			AirdropSynchronizableObject airdropSynchronizableObject = ((Il2CppObjectBase)(object)WorldSyncSpawnQueue.Find(world.SynchronizableObjectLogicProcessor, SynchronizableObjectType.AirDrop, id))?.TryCast<AirdropSynchronizableObject>();
			SpawnSyncObjectPacket packet = (((UnityEngine.Object)(object)airdropSynchronizableObject == null) ? null : CaptureAirdrop(airdropSynchronizableObject, item));
			if (packet != null)
			{
				SendData(ref packet, DeliveryMethod.ReliableOrdered);
				return;
			}
			await Task.Delay(250);
		}
		if (world != null && Singleton<GameWorld>.Instance?.Pointer == world.Pointer)
		{
			ManualLogSource logger = _logger;
			BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(54, 2, out var isEnabled);
			if (isEnabled)
			{
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral("Airdrop ");
				bepInExErrorLogInterpolatedStringHandler.AppendFormatted(id);
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral(" (");
				bepInExErrorLogInterpolatedStringHandler.AppendFormatted(type);
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral(") never acquired a registered loot container");
			}
			logger.LogError(bepInExErrorLogInterpolatedStringHandler);
		}
	}
}
