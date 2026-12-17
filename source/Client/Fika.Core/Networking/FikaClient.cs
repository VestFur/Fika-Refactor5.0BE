using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using BepInEx.Configuration;
using BepInEx.Core.Logging.Interpolation;
using BepInEx.Logging;
using BitPacking;
using Comfort.Common;
using CommonAssets.Scripts.Cutscenes;
using Diz.Jobs;
using Diz.LanguageExtensions;
using EFT;
using EFT.BufferZone;
using EFT.Communications;
using EFT.GlobalEvents;
using EFT.Interactive;
using EFT.InventoryLogic;
using EFT.InventoryLogic.Operations;
using EFT.Passcodes;
using EFT.Vehicle;
using Fika.Core.Main.BaseClasses;
using Fika.Core.Main.ClientClasses;
using Fika.Core.Main.Components;
using Fika.Core.Main.Factories;
using Fika.Core.Main.GameMode;
using Fika.Core.Main.ObservedClasses;
using Fika.Core.Main.Players;
using Fika.Core.Main.Utils;
using Fika.Core.Modding;
using Fika.Core.Modding.Events;
using Fika.Core.Networking.LiteNetLib;
using Fika.Core.Networking.LiteNetLib.Utils;
using Fika.Core.Networking.Packets;
using Fika.Core.Networking.Packets.Backend;
using Fika.Core.Networking.Packets.Communication;
using Fika.Core.Networking.Packets.Debug;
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
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppSystem;
using Il2CppSystem.Collections.Generic;
using Il2CppSystem.Threading;
using JsonType;
using UnityEngine;
using UnityEngine.Playables;

namespace Fika.Core.Networking;

public sealed class FikaClient : MonoBehaviour, INetEventListener, IFikaNetworkManager
{
	private sealed class PendingWorldPacket
	{
		internal byte[] Payload;

		internal float QueuedAt;

		internal string Origin;
	}

	private sealed class MissingCharacterRequestState
	{
		internal int Attempts;

		internal float NextAt;

		internal bool CapLogged;
	}

	private long _lastCharacterReannounce;

	private const long CharacterReannounceIntervalMs = 3000L;

	private const int MaxMissingCharacterRequestsPerId = 8;

	private const float MissingCharacterRetryBaseSeconds = 1f;

	private const float MissingCharacterRetryMaxSeconds = 15f;

	private bool _lastHostReceivedLocation;

	private bool _lastHostLoaded;

	private bool _lastHostReady;

	private bool _hostStateReported;

	public FikaPlayer MyPlayer;

	public int Ping;

	public int ServerFPS;

	public int ReadyClients;

	public bool HostReady;

	public bool HostLoaded;

	public bool HostReceivedLocation;

	private NetPacketProcessor _packetProcessor;

	private int _sendRate;

	private NetManager _netClient;

	private CoopHandler _coopHandler;

	private ManualLogSource _logger;

	private NetDataWriter _dataWriter;

	private FikaChatUIScript _fikaChat;

	private string _myProfileId;

	private const int MaxEmptyLootDescriptors = 30;

	private int _emptyLootDescriptors;

	private System.Collections.Generic.Queue<EFT.InventoryLogic.Operations.AbstractOperation> _inventoryOperations;

	private readonly System.Collections.Generic.Queue<(TransitEventPacket Packet, int Generation)> _pendingTransitEvents = new System.Collections.Generic.Queue<(TransitEventPacket, int)>();

	internal const int MaxPendingWorldPackets = 256;

	private const float WorldPacketQueueMaxAgeSeconds = 15f;

	internal const int MaxPendingTransitEvents = 256;

	private readonly System.Collections.Generic.Queue<PendingWorldPacket> _pendingWorldPackets = new System.Collections.Generic.Queue<PendingWorldPacket>();

	private bool _worldPacketQueueArmed;

	private int _worldPacketsDropped;

	private float _worldPacketDropReportedAt;

	private System.Collections.Generic.List<int> _missingIds;

	private readonly System.Collections.Generic.Dictionary<int, MissingCharacterRequestState> _missingCharacterRequests = new System.Collections.Generic.Dictionary<int, MissingCharacterRequestState>();

	private readonly System.Collections.Generic.HashSet<int> _lastCharacterTableIds = new System.Collections.Generic.HashSet<int>();

	private ushort _lastCharacterTableVersion;

	private ulong _lastCharacterTableFingerprint;

	private bool _lastCharacterTableRequiresConfirmation;

	private ushort _acknowledgedCharacterTableVersion;

	private ushort _fullCharacterRequestVersion;

	private GenericPacket _genericPacket;

	private System.DateTime _startTime;

	private Callback _handleInventoryOperationCallback;

	private FikaVoiceSession _voiceSession;

	private const int PollBurstReportThreshold = 48;

	private float _nextPollBurstReport;

	private int _pollBursts;

	private GameWorld _mapStateWorld;

	private Stash[] _pendingBtrStashes;

	private Stash[] _pendingTransitStashes;

	private float _stashDeadline;

	private BtrSpawn _pendingBtrSpawn;

	private uint _appliedBtrGeneration;

	private BTRView _readyBtrView;

	private ShapshotBTRMessage _pendingBtrState;

	private bool _hasBtrState;

	private RunddansStateEvent _pendingRunddans;

	private System.Collections.Generic.Dictionary<int, float> _pendingRunddansDurability;

	private System.Collections.Generic.Dictionary<int, long> _pendingRunddansDateTimes;

	private bool _pendingRunddansStarted;

	private KolotunStatePacket? _pendingKolotunState;

	private float _kolotunStateDeadline;

	private readonly System.Collections.Generic.Queue<EventControllerEventPacket> _pendingRunddansMessages = new System.Collections.Generic.Queue<EventControllerEventPacket>();

	private SyncTransitControllersPacket? _pendingTransitHistory;

	private int _pendingTransitHistoryGeneration;

	private readonly System.Collections.Generic.Dictionary<(int NetId, string ItemId), float> _pendingEventItems = new System.Collections.Generic.Dictionary<(int, string), float>();

	private int _pendingEventItemsDropped;

	private float _pendingEventItemsDropReportedAt;

	private int _mapStateGeneration;

	private int _transitQueueReceivedThisWindow;

	private int _transitQueueDroppedThisWindow;

	private readonly System.Collections.Generic.Dictionary<string, int> _transitQueueTypesThisWindow = new System.Collections.Generic.Dictionary<string, int>();

	private PasscodeInitPacket? _pendingPasscodes;

	private readonly System.Collections.Generic.Queue<PasscodeResultPacket> _pendingPasscodeResults = new System.Collections.Generic.Queue<PasscodeResultPacket>();

	private int _pendingPasscodeResultsDropped;

	private float _pendingPasscodeResultsDropReportedAt;

	private readonly System.Collections.Generic.Queue<(object Packet, float Received)> _pendingCutscenes = new System.Collections.Generic.Queue<(object, float)>();

	private readonly System.Collections.Generic.Dictionary<int, string> _activeCutscenes = new System.Collections.Generic.Dictionary<int, string>();

	private readonly System.Collections.Generic.HashSet<int> _skippedCutscenes = new System.Collections.Generic.HashSet<int>();

	private int _drainBlock = -1;

	public bool CharacterAcknowledged { get; private set; }

	public NetPeer ServerConnection { get; private set; }

	public NetManager NetClient => _netClient;

	public NetDataWriter Writer => _dataWriter;

	public bool Started
	{
		get
		{
			if (_netClient == null)
			{
				return false;
			}
			return _netClient.IsRunning;
		}
	}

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

	public System.Collections.Generic.Queue<EFT.InventoryLogic.Operations.AbstractOperation> InventoryOperations => _inventoryOperations;

	internal FikaVOIPClient VOIPClient { get; set; }

	public int NetId { get; set; }

	public FikaClientWorld FikaClientWorld { get; set; }

	public ESideType RaidSide { get; set; }

	public bool AllowVOIP { get; set; }

	public System.Collections.Generic.List<ObservedPlayer> ObservedPlayers { get; set; }

	public int PlayerAmount { get; set; }

	public int HostResponseCount { get; private set; }

	internal int ObservedPlayerCount => ObservedPlayers?.Count ?? 0;

	internal int PendingWorldPacketCount => _pendingWorldPackets.Count;

	internal int PendingTransitEventCount => _pendingTransitEvents.Count;

	internal int PendingInventoryOperationCount => _inventoryOperations?.Count ?? 0;

	public ushort LastCharacterSyncVersion { get; private set; }

	internal bool HasPendingMapLoads
	{
		get
		{
			if (_pendingBtrStashes == null && _pendingTransitStashes == null && _pendingBtrSpawn == null && !_hasBtrState && !(_pendingRunddans != null) && !_pendingRunddansStarted && _pendingRunddansMessages.Count <= 0 && !_pendingKolotunState.HasValue && !_pendingTransitHistory.HasValue)
			{
				return _pendingEventItems.Count > 0;
			}
			return true;
		}
	}

	private void SpawnItemInInventoryPacketReceived(SpawnItemInInventoryPacket packet)
	{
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
		Singleton<ObjectsFactory>.Instance.LoadBundlesAndCreatePools(ObjectsFactory.PoolsCategory.Raid, ObjectsFactory.AssemblyType.Online, list, JobYieldPriority.Immediate, null, new CancellationToken()).HandleExceptions();
	}

	private void OnProceedResponsePacketReceived(ProceedResponsePacket packet)
	{
		if (!string.IsNullOrEmpty(packet.Error) && (packet.Error.Contains("unbound player", System.StringComparison.Ordinal) || packet.Error.Contains("Could not find player with id", System.StringComparison.Ordinal)) && System.Environment.TickCount64 - _lastCharacterReannounce >= 3000)
		{
			_lastCharacterReannounce = System.Environment.TickCount64;
			FikaGlobals.LogWarning("The host has no player for us yet, re-announcing our character", "OnProceedResponsePacketReceived");
			CoopGame.ReannounceLocalCharacter();
		}
		MyPlayer.HandleCallbackResponse(packet.CallbackId, packet.Error);
	}

	private void OnClearSnapshotterPacketReceived(ClearSnapshotterPacket packet)
	{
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

	private void OnSyncEventPacketReceived(SyncEventPacket packet)
	{
		ManualLogSource logger = _logger;
		BepInExInfoLogInterpolatedStringHandler bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(21, 1, out var isEnabled);
		if (isEnabled)
		{
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral("Received sync event: ");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(packet.Type);
		}
		logger.LogInfo(bepInExInfoLogInterpolatedStringHandler);
		IBitReaderStream readerStream = NetworkUtils.EventDataReader;
		readerStream.Reset();
		System.Array.Copy(packet.Data, (byte[]?)readerStream.Buffer, packet.Data.Length);
		switch (packet.Type)
		{
		case 0:
		{
			TransitInitEvent transitInitEvent = new TransitInitEvent();
			transitInitEvent.Deserialize(ref readerStream);
			transitInitEvent.Invoke();
			break;
		}
		case 1:
		{
			TransitUpdateEvent transitUpdateEvent = new TransitUpdateEvent();
			transitUpdateEvent.Deserialize(ref readerStream);
			transitUpdateEvent.Invoke();
			break;
		}
		case 2:
		{
			BtrServicePurchaseEvent btrServicePurchaseEvent = new BtrServicePurchaseEvent();
			btrServicePurchaseEvent.Deserialize(ref readerStream);
			btrServicePurchaseEvent.Invoke(btrServicePurchaseEvent.PlayerRaidIds, btrServicePurchaseEvent.ServiceType);
			break;
		}
		}
	}

	private void OnLoadingScreenPlayersPacketReceived(LoadingScreenPlayersPacket packet)
	{
		if (LoadingScreenUI.Instance != null)
		{
			for (int i = 0; i < packet.NetIds.Length; i++)
			{
				LoadingScreenUI.Instance.AddPlayer(packet.NetIds[i], packet.Nicknames[i]);
			}
		}
	}

	private void OnLoadingScreenPacketReceived(LoadingScreenPacket packet)
	{
		if (LoadingScreenUI.Instance != null)
		{
			LoadingScreenUI.Instance.ApplyPeerProgress(packet.NetId, packet.Progress, "host");
		}
	}

	private void OnStashesPacketReceived(StashesPacket packet)
	{
		QueueStashes(packet);
	}

	private void OnSyncTrapsPacketReceived(SyncTrapsPacket packet)
	{
		BitReaderStream readerStream = new BitReaderStream(packet.Data);
		GameWorld instance = Singleton<GameWorld>.Instance;
		if (instance.SyncModule != null)
		{
			instance.SyncModule.Deserialize(readerStream);
		}
		else
		{
			_logger.LogError("Received SyncTrapsPacket but the SyncModule was null!");
		}
	}

	private void OnEventControllerInteractPacketReceived(EventControllerInteractPacket packet)
	{
		_logger.LogWarning("Ignored client-direction Runddans interaction; item changes require a host acknowledgement");
	}

	private void OnEventControllerEventPacketReceived(EventControllerEventPacket packet)
	{
		if (packet.Type == EventControllerEventPacket.EEventType.StartedEvent)
		{
			Fika.Core.Main.ClientClasses.ClientTransitController clientTransitController = FikaWorldControllers.Find<Fika.Core.Main.ClientClasses.ClientTransitController>(Singleton<GameWorld>.Instance?.TransitController);
			if (clientTransitController != null)
			{
				clientTransitController.Native.EnablePoints(exceptEvents: false);
				clientTransitController.UpdateTimers();
			}
			else
			{
				QueueRunddansStarted();
			}
			return;
		}
		if (packet.Type == EventControllerEventPacket.EEventType.RemoveItem)
		{
			QueueEventItemRemoval(packet.NetId, packet.ItemId);
			return;
		}
		GameWorld instance = Singleton<GameWorld>.Instance;
		if (instance != null)
		{
			if (packet.Type == EventControllerEventPacket.EEventType.StateEvent && packet.Event != null)
			{
				QueueRunddansState(packet);
			}
			else if (packet.Type == EventControllerEventPacket.EEventType.MessageEvent && packet.Event != null)
			{
				if (FikaWorldControllers.Find<Fika.Core.Main.ClientClasses.ClientRunddansController>(instance.RunddansController) != null)
				{
					packet.Event.Invoke();
				}
				else
				{
					QueueRunddansMessage(packet);
				}
			}
		}
		else if (packet.Type == EventControllerEventPacket.EEventType.StateEvent && packet.Event != null)
		{
			QueueRunddansState(packet);
		}
		else if (packet.Type == EventControllerEventPacket.EEventType.MessageEvent && packet.Event != null)
		{
			QueueRunddansMessage(packet);
		}
	}

	private void OnInraidQuestPacketReceived(InRaidQuestPacket packet)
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
		MainThreadDispatcher.RunAsync(async () =>
		{
			try
			{
				await controller.HandleInraidQuestPacketAsync(packet);
			}
			catch (System.Exception t)
			{
				ManualLogSource logger = _logger;
				BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(45, 2, out var isEnabled);
				if (isEnabled)
				{
					bepInExErrorLogInterpolatedStringHandler.AppendLiteral("Quest inventory synchronization failed for ");
					bepInExErrorLogInterpolatedStringHandler.AppendFormatted(packet.NetId);
					bepInExErrorLogInterpolatedStringHandler.AppendLiteral(": ");
					bepInExErrorLogInterpolatedStringHandler.AppendFormatted(t);
				}
				logger.LogError(bepInExErrorLogInterpolatedStringHandler);
			}
		}).Forget();
	}

	public void OnCharacterSyncPacketReceived(CharacterSyncPacket packet)
	{
		_missingIds.Clear();
		if (_coopHandler == null || packet.PlayerIds == null)
		{
			return;
		}
		_lastCharacterTableVersion = packet.Version;
		_lastCharacterTableFingerprint = packet.Fingerprint;
		_lastCharacterTableRequiresConfirmation = packet.RequiresConfirmation;
		_coopHandler.CheckIds(packet.PlayerIds, _missingIds);
		ReconcileMissingCharacterRequests(packet);
		if (NetId != 0 && !packet.PlayerIds.Contains(NetId) && System.Environment.TickCount64 - _lastCharacterReannounce >= 3000)
		{
			_lastCharacterReannounce = System.Environment.TickCount64;
			FikaGlobals.LogWarning($"The host's character list does not contain us (netId {NetId}), re-announcing our character", "OnCharacterSyncPacketReceived");
			CoopGame.ReannounceLocalCharacter();
		}
		if (_missingIds.Count > 0)
		{
			RequestMissingCharacters(_missingIds, "host character table v" + packet.Version + " lists " + _missingIds.Count + " character(s) that are not queued or registered locally");
		}
		MaybeConfirmCharacterRoster("character table v" + packet.Version);
	}

	/// <summary>
	/// 客机对角色名册做小确认：本地已收到所有名册成员后，按 netId 与关键字段计算指纹；
	/// 与主机下发的期望值一致才回小确认包，不一致则向主机请求整份角色表重发。
	/// </summary>
	internal void MaybeConfirmCharacterRoster(string reason)
	{
		if (_coopHandler == null || _lastCharacterTableIds.Count == 0 ||
			!_lastCharacterTableRequiresConfirmation || _lastCharacterTableFingerprint == 0)
		{
			return;
		}

		ulong localFingerprint = CharacterSyncFingerprint.ComputeFromCoopHandler(_coopHandler,
			_lastCharacterTableIds, out int missing);
		if (missing > 0)
		{
			return;
		}

		if (localFingerprint == _lastCharacterTableFingerprint)
		{
			if (_acknowledgedCharacterTableVersion == _lastCharacterTableVersion)
			{
				return;
			}
			try
			{
				NoteCharacterSyncAck(_lastCharacterTableVersion);
				SendGenericPacket(EGenericSubPacketType.CharacterSyncAck,
					CharacterSyncAckPacket.FromValue(_lastCharacterTableVersion, localFingerprint), broadcast: true);
				_acknowledgedCharacterTableVersion = _lastCharacterTableVersion;
				FikaGlobals.LogInfo($"[CharSync] confirmed character roster v{_lastCharacterTableVersion} fingerprint={localFingerprint:X16} ({reason})",
					"MaybeConfirmCharacterRoster");
			}
			catch (System.Exception ex)
			{
				FikaGlobals.LogWarning($"[CharSync] could not confirm character roster v{_lastCharacterTableVersion}: {ex.GetType().Name}: {ex.Message}",
					"MaybeConfirmCharacterRoster");
			}
			return;
		}

		if (_fullCharacterRequestVersion == _lastCharacterTableVersion)
		{
			return;
		}
		_fullCharacterRequestVersion = _lastCharacterTableVersion;
		System.Collections.Generic.List<int> ids = new(_lastCharacterTableIds);
		ids.Sort();
		RequestPacket request = new RequestPacket
		{
			Type = ERequestSubPacketType.CharacterSync,
			RequestSubPacket = new RequestSubPackets.RequestCharactersPacket(ids)
		};
		try
		{
			SendData(ref request, DeliveryMethod.ReliableOrdered);
			FikaGlobals.LogWarning($"[CharSync] roster fingerprint mismatch v{_lastCharacterTableVersion}: local={localFingerprint:X16} expected={_lastCharacterTableFingerprint:X16}; requested all {ids.Count} character(s) again ({reason})",
				"MaybeConfirmCharacterRoster");
		}
		catch (System.Exception ex)
		{
			FikaGlobals.LogWarning($"[CharSync] could not request a full character roster: {ex.GetType().Name}: {ex.Message}",
				"MaybeConfirmCharacterRoster");
		}
	}

	private void ReconcileMissingCharacterRequests(CharacterSyncPacket packet)
	{
		if (_missingCharacterRequests.Count > 0)
		{
			System.Collections.Generic.List<int> resetIds = null;
			foreach (int trackedId in _missingCharacterRequests.Keys)
			{
				if (!packet.PlayerIds.Contains(trackedId))
				{
					continue;
				}
				bool wasInLastTable = _lastCharacterTableIds.Contains(trackedId);
				bool stillMissing = _missingIds.Contains(trackedId);
				if (!wasInLastTable || !stillMissing)
				{
					if (resetIds == null)
					{
						resetIds = new System.Collections.Generic.List<int>();
					}
					resetIds.Add(trackedId);
				}
			}
			if (resetIds != null)
			{
				foreach (int resetId in resetIds)
				{
					_missingCharacterRequests.Remove(resetId);
				}
			}
		}
		_lastCharacterTableIds.Clear();
		foreach (int playerId in packet.PlayerIds)
		{
			_lastCharacterTableIds.Add(playerId);
		}
	}

	public void OnCharacterAckReceived(int netId)
	{
		if (!CharacterAcknowledged)
		{
			if (netId != 0 && netId != NetId)
			{
				FikaGlobals.LogWarning($"Ignored a character acknowledgement for netId {netId} (ours is {NetId})", "OnCharacterAckReceived");
			}
			else
			{
				NoteCharacterAcknowledged();
				FikaGlobals.LogInfo($"The host acknowledged our character announcement (netId {netId}); " + "the load barrier will stop re-announcing it", "OnCharacterAckReceived");
			}
		}
	}

	internal bool RequestMissingCharacters(System.Collections.Generic.List<int> missingIds, string reason)
	{
		if (missingIds == null || missingIds.Count == 0)
		{
			return false;
		}
		try
		{
			float now = Time.realtimeSinceStartup;
			System.Collections.Generic.List<int> dueIds = new System.Collections.Generic.List<int>(missingIds.Count);
			System.Collections.Generic.List<int> cappedIds = null;
			for (int i = 0; i < missingIds.Count; i++)
			{
				int missingId = missingIds[i];
				if (!_missingCharacterRequests.TryGetValue(missingId, out MissingCharacterRequestState state))
				{
					state = new MissingCharacterRequestState();
					_missingCharacterRequests[missingId] = state;
				}
				if (state.Attempts >= MaxMissingCharacterRequestsPerId)
				{
					if (!state.CapLogged)
					{
						state.CapLogged = true;
						if (cappedIds == null)
						{
							cappedIds = new System.Collections.Generic.List<int>();
						}
						cappedIds.Add(missingId);
					}
					continue;
				}
				if (now < state.NextAt)
				{
					continue;
				}
				dueIds.Add(missingId);
			}
			if (cappedIds != null)
			{
				FikaGlobals.LogWarning($"[CharSync] stopped automatic character requests for {cappedIds.Count} character(s) (netId {string.Join(",", cappedIds)}) after {MaxMissingCharacterRequestsPerId} attempts each; they stay missing until the host's character table changes or the character is delivered ({reason})", "RequestMissingCharacters");
			}
			if (dueIds.Count == 0)
			{
				return false;
			}
			RequestPacket packet = new RequestPacket
			{
				Type = ERequestSubPacketType.CharacterSync,
				RequestSubPacket = new RequestSubPackets.RequestCharactersPacket(dueIds)
			};
			SendData(ref packet, DeliveryMethod.ReliableOrdered);
			int minAttempt = int.MaxValue;
			int maxAttempt = 0;
			foreach (int dueId in dueIds)
			{
				MissingCharacterRequestState state = _missingCharacterRequests[dueId];
				state.Attempts++;
				float backoff = MissingCharacterRetryBaseSeconds * (float)System.Math.Pow(2.0, state.Attempts - 1);
				if (backoff > MissingCharacterRetryMaxSeconds)
				{
					backoff = MissingCharacterRetryMaxSeconds;
				}
				state.NextAt = now + backoff;
				minAttempt = System.Math.Min(minAttempt, state.Attempts);
				maxAttempt = System.Math.Max(maxAttempt, state.Attempts);
			}
			string attemptRange = (minAttempt == maxAttempt) ? minAttempt.ToString() : (minAttempt + "-" + maxAttempt);
			FikaGlobals.LogWarning($"[CharSync] asked the host for {dueIds.Count} missing character(s) (netId {string.Join(",", dueIds)}) - {reason} (attempt {attemptRange}/{MaxMissingCharacterRequestsPerId})", "RequestMissingCharacters");
			return true;
		}
		catch (System.Exception ex)
		{
			FikaGlobals.LogError("[CharSync] could not ask the host for the missing characters: " + ex.Message, "RequestMissingCharacters");
			return false;
		}
	}

	private void OnRequestPacketReceived(RequestPacket packet)
	{
		packet.RequestSubPacket.HandleResponse();
	}

	private void OnWorldPacketReceived(WorldPacket packet)
	{
		GameWorld instance = Singleton<GameWorld>.Instance;
		if (instance == null)
		{
			if (TryQueueWorldPacket(ref packet, "OnWorldPacketReceived"))
			{
				packet?.Flush();
			}
			else
			{
				ReportDroppedWorldPacket("OnWorldPacketReceived");
			}
			return;
		}
		if (packet.RagdollPackets != null)
		{
			foreach (CorpseSyncPacket ragdollPacket in packet.RagdollPackets)
			{
				if (instance.ObservedPlayersCorpses.TryGetValue(ragdollPacket.Id, out var value) && value.HasRagdoll)
				{
					value.ApplyNetPacket(ragdollPacket, Time.time);
					if (ragdollPacket.Done)
					{
						CorpseTransformSyncs transformSyncs = ragdollPacket.TransformSyncs;
						value.ApplyTransformSyncs(ref transformSyncs);
					}
				}
				else if (FikaClientWorld != null)
				{
					FikaClientWorld.RagdollPackets.Add(ragdollPacket);
				}
			}
		}
		if (packet.ArtilleryPackets.Count > 0)
		{
			Il2CppSystem.Collections.Generic.List<ArtilleryProjectileSyncPacket> packets = new Il2CppSystem.Collections.Generic.List<ArtilleryProjectileSyncPacket>();
			foreach (ArtilleryProjectileSyncPacket artilleryPacket in packet.ArtilleryPackets)
			{
				packets.Add(artilleryPacket);
			}
			instance.ClientShellingController.SyncProjectilesStates(ref packets);
		}
		for (int i = 0; i < packet.GrenadePackets.Count; i++)
		{
			GrenadeSyncPacket grenadeSyncPacket = packet.GrenadePackets[i];
			if (instance.Grenades.TryGetByKey(grenadeSyncPacket.Id, out var value2))
			{
				value2.ApplyNetPacket(grenadeSyncPacket, packet.RemoteTime);
			}
		}
		FikaClientWorld.SyncObjectPackets.AddRange(packet.SyncObjectPackets);
		FikaClientWorld.LootSyncPackets.AddRange(packet.LootSyncStructs);
		packet.Flush();
	}

	private void OnSideEffectPacketReceived(SideEffectPacket packet)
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

	private void OnLoadingProfilePacketReceived(LoadingProfilePacket packet)
	{
		if (packet.Profiles != null)
		{
			FikaBackendUtils.AddPartyMembers(packet.Profiles);
		}
		else
		{
			_logger.LogWarning("OnLoadingProfilePacketReceived: Profiles was null!");
		}
	}

	private void OnPingPacketReceived(PingPacket packet)
	{
		if (FikaPlugin.Instance.Settings.UsePingSystem.Value)
		{
			PingFactory.ReceivePing(packet.PingLocation, packet.PingType, packet.PingColor, packet.Nickname, packet.LocaleId);
		}
	}

	private void OnBotStatePacketReceived(BotStatePacket packet)
	{
		if (_coopHandler == null || !_coopHandler.Players.TryGetValue(packet.NetId, out var value))
		{
			return;
		}
		bool isEnabled;
		switch (packet.Type)
		{
		case BotStatePacket.EStateType.DisposeBot:
			if (!value.gameObject.activeSelf)
			{
				value.gameObject.SetActive(value: true);
			}
			if (_coopHandler.Players.Remove(packet.NetId))
			{
				value.Dispose();
				FikaPoolRelease.ReturnToPool(value.gameObject, "bot-removed");
			}
			else
			{
				_logger.LogWarning("Unable to dispose of bot: " + packet.NetId);
			}
			break;
		case BotStatePacket.EStateType.EnableBot:
		{
			if (!value.gameObject.activeSelf)
			{
				value.gameObject.SetActive(value: true);
				break;
			}
			ManualLogSource logger2 = _logger;
			BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(67, 2, out isEnabled);
			if (isEnabled)
			{
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Received packet to enable ");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(value.ProfileId);
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral(", netId ");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(packet.NetId);
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral(" but the bot was already enabled!");
			}
			logger2.LogWarning(bepInExWarningLogInterpolatedStringHandler);
			break;
		}
		case BotStatePacket.EStateType.DisableBot:
		{
			if (value.gameObject.activeSelf)
			{
				value.gameObject.SetActive(value: false);
				break;
			}
			ManualLogSource logger = _logger;
			BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(69, 2, out isEnabled);
			if (isEnabled)
			{
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Received packet to disable ");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(value.ProfileId);
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral(", netId ");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(packet.NetId);
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral(" but the bot was already disabled!");
			}
			logger.LogWarning(bepInExWarningLogInterpolatedStringHandler);
			break;
		}
		}
	}

	private void OnTransitEventPacketReceived(TransitEventPacket packet)
	{
		if (!TransitReloadGate.HandlePacket(packet))
		{
			Fika.Core.Main.ClientClasses.ClientTransitController clientTransitController = FikaWorldControllers.Find<Fika.Core.Main.ClientClasses.ClientTransitController>(Singleton<GameWorld>.Instance?.TransitController);
			if (clientTransitController == null)
			{
				QueueTransitEvent(packet);
			}
			else if (packet.EventType == TransitEventPacket.ETransitEventType.Init)
			{
				clientTransitController.ReceiveSnapshot(packet);
			}
			else
			{
				clientTransitController.ReceiveEvent(packet);
			}
		}
	}

	private void OnSyncTransitControllersPacketReceived(SyncTransitControllersPacket packet)
	{
		TransitController transitController = Singleton<GameWorld>.Instance?.TransitController;
		if (transitController != null)
		{
			transitController.summonedTransits[packet.ProfileId] = new Transit(packet.RaidId, packet.Count, packet.Maps, packet.Events);
		}
		else
		{
			QueueTransitHistory(packet);
		}
	}

	private void OnSpawnItemPacketReceived(SpawnItemPacket packet)
	{
		if (_coopHandler.Players.TryGetValue(packet.NetId, out var value))
		{
			FikaGlobals.SpawnItemInWorld(packet.Item, value);
		}
	}

	private void OnNetworkSettingsPacketReceived(NetworkSettingsPacket packet)
	{
		ManualLogSource logger = _logger;
		BepInExInfoLogInterpolatedStringHandler bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(63, 3, out var isEnabled);
		if (isEnabled)
		{
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral("Received settings from server. SendRate: ");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(packet.SendRate);
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral(", NetId: ");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(packet.NetId);
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral(", AllowVOIP: ");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(packet.AllowVOIP);
		}
		logger.LogInfo(bepInExInfoLogInterpolatedStringHandler);
		_sendRate = packet.SendRate;
		NetId = packet.NetId;
		AllowVOIP = packet.AllowVOIP;
		StrictInventorySync = packet.StrictSync;
		_genericPacket.NetId = packet.NetId;
		LoadingScreenUI.Instance.AddPlayer(NetId, FikaBackendUtils.PMCName);
		LoadingScreenPlayersPacket packet2 = new LoadingScreenPlayersPacket
		{
			NetIds = new int[1] { NetId },
			Nicknames = new string[1] { FikaBackendUtils.PMCName }
		};
		SendData(ref packet2, DeliveryMethod.ReliableUnordered, broadcast: true);
	}

	private void OnResyncInventoryIdPacketReceived(ResyncInventoryIdPacket packet)
	{
		if (_coopHandler.Players.TryGetValue(packet.NetId, out var value))
		{
			ObservedPlayer observedPlayer = value.TryCast<ObservedPlayer>();
			if ((object)observedPlayer != null)
			{
				(observedPlayer.InventoryController?.TryCast<ObservedInventoryController>())?.SetNewID(packet.MongoId);
			}
			else if (value.IsYourPlayer)
			{
				ResyncInventoryIdPacket resyncInventoryIdPacket = new ResyncInventoryIdPacket(value.NetId);
				resyncInventoryIdPacket.MongoId = value.InventoryController.CurrentId;
				ResyncInventoryIdPacket packet2 = resyncInventoryIdPacket;
				SendData(ref packet2, DeliveryMethod.ReliableOrdered, broadcast: true);
			}
		}
	}

	private void OnInventoryResyncPacketReceived(InventoryResyncPacket packet)
	{
		CoopHandler coopHandler = _coopHandler;
		if ((object)coopHandler != null && coopHandler.Players.TryGetValue(packet.NetId, out var value) && value.IsYourPlayer)
		{
			(value.InventoryController?.TryCast<ClientInventoryController>())?.ReceiveInventoryResync(packet);
		}
	}

	private void OnInventoryRecoveryPacketReceived(InventoryRecoveryPacket packet)
	{
		CoopHandler coopHandler = _coopHandler;
		if ((object)coopHandler != null && coopHandler.Players.TryGetValue(packet.NetId, out var value) && value.IsYourPlayer)
		{
			(value.InventoryController?.TryCast<ClientInventoryController>())?.ReceiveAuthoritativeInventoryRecovery(packet.RequestId, packet.Descriptor);
		}
	}

	private void OnBufferZonePacketReceived(BufferZonePacket packet)
	{
		switch (packet.Status)
		{
		case EBufferZoneData.Availability:
		case EBufferZoneData.DisableByZryachiyDead:
		case EBufferZoneData.DisableByPlayerDead:
			BufferZoneController.Instance.SetInnerZoneAvailabilityStatus(packet.Available, packet.Status);
			break;
		case EBufferZoneData.PlayerAccessStatus:
		{
			Player alivePlayerByProfileID2 = Singleton<GameWorld>.Instance.GetAlivePlayerByProfileID(packet.ProfileId);
			if (alivePlayerByProfileID2 != null)
			{
				BufferZoneController.Instance.SetPlayerAccessStatus(alivePlayerByProfileID2.RaidId, packet.Available);
			}
			break;
		}
		case EBufferZoneData.PlayerInZoneStatusChange:
		{
			Player alivePlayerByProfileID = Singleton<GameWorld>.Instance.GetAlivePlayerByProfileID(packet.ProfileId);
			if (alivePlayerByProfileID != null)
			{
				BufferZoneController.Instance.SetPlayerInZoneStatus(alivePlayerByProfileID.RaidId, packet.Available);
			}
			break;
		}
		}
	}

	private void OnSentryAccessPacketReceived(SentryAccessPacket packet)
	{
		FikaSentryAccess.Receive(packet.ProfileId, packet.RaidId, packet.Granted, packet.FromClient != 0, packet.HostAccessYes, packet.HostAccessNo, packet.HostAllies);
	}

	private void OnFlareSuccessPacketReceived(FlareSuccessPacket packet)
	{
		if (Singleton<GameWorld>.Instance.MainPlayer.ProfileId == packet.ProfileId && !packet.Success)
		{
			NotificationManager.DisplayNotification(new CustomNotification("AirplaneDelayMessage".Localized(), ENotificationDurationType.Default, ENotificationIconType.Default, new Il2CppSystem.Nullable<Color>()));
		}
	}

	private void OnBTRInteractionPacketReceived(BTRInteractionPacket packet)
	{
		if (!_coopHandler.Players.TryGetValue(packet.NetId, out var value))
		{
			return;
		}
		GameWorld instance = Singleton<GameWorld>.Instance;
		if (!(instance.BtrController != null) || !(instance.BtrController.BtrView != null))
		{
			return;
		}
		if (packet.IsResponse && packet.Status != EBtrInteractionStatus.Confirmed)
		{
			if (packet.Status - 1 <= EBtrInteractionStatus.BusySide && value.IsYourPlayer)
			{
				GlobalEventsController.CreateEvent<BtrNotificationInteractionMessageEvent>().Invoke(value.RaidId, packet.Status);
			}
		}
		else
		{
			instance.BtrController.BtrView.Interaction(value, packet.Data);
		}
	}

	private void OnSpawnSyncObjectPacketReceived(SpawnSyncObjectPacket packet)
	{
		packet.SubPacket.Execute();
	}

	private void OnWorldLootPacketReceived(WorldLootPacket packet)
	{
		IFikaGame instance = FikaSingleton<IFikaGame>.Instance;
		if (instance == null)
		{
			return;
		}
		bool isEnabled;
		if (packet.Data == null || packet.Data.Length == 0)
		{
			_emptyLootDescriptors++;
			ManualLogSource logger = _logger;
			BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(51, 2, out isEnabled);
			if (isEnabled)
			{
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Host has no loot descriptor ready yet ");
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral("(");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(_emptyLootDescriptors);
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral("/");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(30);
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral("), retrying");
			}
			logger.LogWarning(bepInExWarningLogInterpolatedStringHandler);
			return;
		}
		LootData lootData = ItemBinarySerializer.DeserializeLootData(new NetDataReader(packet.Data).GetEFTLootDataDescriptor());
		if (lootData == null)
		{
			_logger.LogError("Host returned a null loot descriptor");
			return;
		}
		if (lootData.Count < 1)
		{
			_emptyLootDescriptors++;
			if (_emptyLootDescriptors < 30)
			{
				ManualLogSource logger2 = _logger;
				BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(52, 2, out isEnabled);
				if (isEnabled)
				{
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Host returned an empty loot descriptor ");
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("(");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(_emptyLootDescriptors);
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("/");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(30);
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("), retrying");
				}
				logger2.LogWarning(bepInExWarningLogInterpolatedStringHandler);
				return;
			}
			ManualLogSource logger3 = _logger;
			BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(91, 1, out isEnabled);
			if (isEnabled)
			{
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral("Host kept returning an empty loot descriptor after ");
				bepInExErrorLogInterpolatedStringHandler.AppendFormatted(30);
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral(" attempts, continuing without world loot");
			}
			logger3.LogError(bepInExErrorLogInterpolatedStringHandler);
		}
		instance.GameController.LootItems = lootData;
		if (instance.GameController is ClientGameController clientGameController)
		{
			clientGameController.HasReceivedLoot = true;
		}
	}

	private void OnStatisticsPacketReceived(StatisticsPacket packet)
	{
		ServerFPS = packet.ServerFPS;
	}

	private void OnInteractableInitPacketReceived(InteractableInitPacket packet)
	{
		if (packet.IsRequest)
		{
			return;
		}
		World world = Singleton<GameWorld>.Instance.World;
		if (world.Interactables != null)
		{
			return;
		}
		Il2CppSystem.Collections.Generic.Dictionary<string, int> dictionary = new Il2CppSystem.Collections.Generic.Dictionary<string, int>();
		foreach (System.Collections.Generic.KeyValuePair<string, int> interactable in packet.Interactables)
		{
			dictionary[interactable.Key] = interactable.Value;
		}
		world.RegisterNetworkInteractionObjects(dictionary);
		IFikaGame instance = FikaSingleton<IFikaGame>.Instance;
		if (instance != null && instance.GameController is ClientGameController clientGameController)
		{
			clientGameController.InteractablesInitialized = true;
		}
	}

	private void OnQuestDropItemPacketReceived(QuestDropItemPacket packet)
	{
		if (!(MyPlayer == null) && MyPlayer.HealthController.IsAlive && MyPlayer.FikaQuests is ClientSharedQuestController clientSharedQuestController)
		{
			clientSharedQuestController.ReceiveQuestDropItemPacket(packet);
		}
	}

	private void OnQuestItemPacketReceived(QuestItemPacket packet)
	{
		if (!(MyPlayer == null) && MyPlayer.HealthController.IsAlive && MyPlayer.FikaQuests is ClientSharedQuestController clientSharedQuestController)
		{
			clientSharedQuestController.ReceiveQuestItemPacket(packet);
		}
	}

	private void OnQuestConditionPacketReceived(QuestConditionPacket packet)
	{
		if (!(MyPlayer == null) && MyPlayer.HealthController.IsAlive && MyPlayer.FikaQuests is ClientSharedQuestController clientSharedQuestController)
		{
			clientSharedQuestController.ReceiveQuestPacket(packet);
		}
	}

	private void OnTextMessagePacketReceived(TextMessagePacket packet)
	{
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
	}

	private void OnOperationCallbackPacketReceived(OperationCallbackPacket packet)
	{
		if (_coopHandler.Players.TryGetValue(packet.NetId, out var value) && value.IsYourPlayer)
		{
			if (!value.HandleCallbackFromServer(packet))
			{
				FikaGlobals.LogError($"Could not find CallbackId: {packet.CallbackId}!", "HandleCallbackFromServer");
				(value.InventoryController?.TryCast<ClientInventoryController>())?.RequestInventoryRecoveryFromUnknownCallback(packet.CallbackId);
			}
		}
	}

	private void OnGenericPacketReceived(GenericPacket packet)
	{
		if (packet.Type == EGenericSubPacketType.InventoryOperation)
		{
			OnInventoryPacketReceived((InventoryPacket)packet.SubPacket);
		}
		else if (packet.Type == EGenericSubPacketType.OperationCallback)
		{
			OnOperationCallbackPacketReceived((OperationCallbackPacket)packet.SubPacket);
		}
		else
		{
			packet.Execute();
		}
	}

	private void OnInformationPacketReceived(InformationPacket packet)
	{
		NoteHostResponse();
		ReportHostState(packet);
		if (_coopHandler != null)
		{
			IFikaGame instance = FikaSingleton<IFikaGame>.Instance;
			if (instance != null)
			{
				instance.GameController.RaidStarted = packet.RaidStarted;
				if (packet.HostReady)
				{
					instance.GameController.SetClientTime(packet.GameTime, packet.SessionTime, packet.GameDateTime);
				}
			}
		}
		ReadyClients = packet.ReadyPlayers;
		HostReady = packet.HostReady;
		HostLoaded = packet.HostLoaded;
		HostReceivedLocation = packet.HostReceivedLocation;
		if (packet.AmountOfPeers > 0)
		{
			FikaSingleton<IFikaNetworkManager>.Instance.PlayerAmount = packet.AmountOfPeers;
		}
	}

	private void ReportHostState(InformationPacket packet)
	{
		if (!_hostStateReported || _lastHostReceivedLocation != packet.HostReceivedLocation || _lastHostLoaded != packet.HostLoaded || _lastHostReady != packet.HostReady)
		{
			_hostStateReported = true;
			_lastHostReceivedLocation = packet.HostReceivedLocation;
			_lastHostLoaded = packet.HostLoaded;
			_lastHostReady = packet.HostReady;
		}
	}

	private void OnCommonPlayerPacketReceived(CommonPlayerPacket packet)
	{
		if (!_coopHandler.QueueSpawningPlayerState(packet) && _coopHandler.Players.TryGetValue(packet.NetId, out var value))
		{
			packet.Execute(value);
		}
	}

	private void OnInventoryPacketReceived(InventoryPacket packet)
	{
		if (_coopHandler.Players.TryGetValue(packet.NetId, out var value))
		{
			HandleInventoryPacket(packet, value);
		}
	}

	private void OnWeaponPacketReceived(WeaponPacket packet)
	{
		if (_coopHandler.Players.TryGetValue(packet.NetId, out var value))
		{
			packet.Execute(value);
		}
	}

	private void OnHalloweenEventPacketReceived(HalloweenEventPacket packet)
	{
		if (HalloweenEventController.Instance == null)
		{
			_logger.LogError("OnHalloweenEventPacketReceived: controller was null!");
		}
		else if (packet.SyncEvent == null)
		{
			_logger.LogError("OnHalloweenEventPacketReceived: event was null!");
		}
		else
		{
			packet.SyncEvent.Invoke();
		}
	}

	private void OnKolotunStatePacketReceived(KolotunStatePacket packet)
	{
		QueueKolotunState(packet);
	}

	private void OnMessagePacketReceived(MessagePacket packet)
	{
		FikaNotifications.DisplayMessageNotification(packet.Message.Localized(), packet.NotificationDurationType, packet.NotificationIconType, new Il2CppSystem.Nullable<Color>(packet.Color));
	}

	public FikaClient(nint pointer)
		: base(pointer)
	{
	}

	public FikaClient()
		: this(ClassInjector.DerivedConstructorPointer<FikaClient>())
	{
		ClassInjector.DerivedConstructorBody(this);
	}

	internal void NoteHostResponse()
	{
		HostResponseCount++;
	}

	internal void NoteCharacterAcknowledged()
	{
		CharacterAcknowledged = true;
	}

	internal void NoteCharacterAnnounced()
	{
		CharacterAcknowledged = false;
	}

	internal void NoteCharacterSyncAck(ushort version)
	{
		if (version > LastCharacterSyncVersion)
		{
			LastCharacterSyncVersion = version;
		}
	}

	internal void ArmWorldPacketQueue(string reason)
	{
		_pendingWorldPackets.Clear();
		_worldPacketQueueArmed = true;
	}

	internal string ResetPerRaidSyncState(string reason)
	{
		string result = "readyClients=" + ReadyClients + " hostReady=" + HostReady + " hostLoaded=" + HostLoaded + " responses=" + HostResponseCount + " hostLocation=" + HostReceivedLocation + " characterAck=" + CharacterAcknowledged + " players=" + PlayerAmount + " syncVersion=" + LastCharacterSyncVersion;
		ReadyClients = 0;
		HostReady = false;
		HostLoaded = false;
		HostReceivedLocation = false;
		HostResponseCount = 0;
		CharacterAcknowledged = false;
		LastCharacterSyncVersion = 0;
		_missingCharacterRequests.Clear();
		_lastCharacterTableIds.Clear();
		_lastCharacterTableVersion = 0;
		_lastCharacterTableFingerprint = 0;
		_lastCharacterTableRequiresConfirmation = false;
		_acknowledgedCharacterTableVersion = 0;
		_fullCharacterRequestVersion = 0;
		return result;
	}

	internal bool TryQueueWorldPacket(ref WorldPacket packet, string origin)
	{
		if (!_worldPacketQueueArmed)
		{
			return false;
		}
		try
		{
			if (packet == null)
			{
				return true;
			}
			NetDataWriter netDataWriter = new NetDataWriter();
			_packetProcessor.Write(netDataWriter, packet);
			byte[] array = netDataWriter.CopyData();
			if (array == null || array.Length == 0)
			{
				return false;
			}
			while (_pendingWorldPackets.Count >= 256)
			{
				PendingWorldPacket pendingWorldPacket = _pendingWorldPackets.Dequeue();
				_worldPacketsDropped++;
				LoadSync.Warn("FikaClient.TryQueueWorldPacket", "the world packet queue is full (" + 256 + "): dropped the oldest entry of " + pendingWorldPacket.Origin + " => the world it carried is lost, raise the cap only with a reason");
			}
			_pendingWorldPackets.Enqueue(new PendingWorldPacket
			{
				Payload = array,
				QueuedAt = Time.realtimeSinceStartup,
				Origin = origin
			});
			return true;
		}
		catch (System.Exception ex)
		{
			ManualLogSource logger = _logger;
			BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(35, 2, out var isEnabled);
			if (isEnabled)
			{
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral("Could not queue a world packet (");
				bepInExErrorLogInterpolatedStringHandler.AppendFormatted(origin);
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral("): ");
				bepInExErrorLogInterpolatedStringHandler.AppendFormatted(ex.Message);
			}
			logger.LogError(bepInExErrorLogInterpolatedStringHandler);
			return false;
		}
	}

	private void FlushPendingWorldPackets()
	{
		if (_pendingWorldPackets.Count == 0)
		{
			if (LoadSync.WorldReady && _worldPacketQueueArmed)
			{
				_worldPacketQueueArmed = false;
			}
			return;
		}
		float realtimeSinceStartup = Time.realtimeSinceStartup;
		bool worldReady = LoadSync.WorldReady;
		if (!worldReady && realtimeSinceStartup - _pendingWorldPackets.Peek().QueuedAt < 15f)
		{
			return;
		}
		int num = 0;
		int num2 = 0;
		while (_pendingWorldPackets.Count > 0)
		{
			PendingWorldPacket pendingWorldPacket = _pendingWorldPackets.Dequeue();
			if (!worldReady || realtimeSinceStartup - pendingWorldPacket.QueuedAt > 15f)
			{
				num2++;
				continue;
			}
			try
			{
				_packetProcessor.ReadPacket(new NetDataReader(pendingWorldPacket.Payload), null);
				num++;
			}
			catch (System.Exception ex)
			{
				ManualLogSource logger = _logger;
				BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(43, 2, out var isEnabled);
				if (isEnabled)
				{
					bepInExErrorLogInterpolatedStringHandler.AppendLiteral("Could not replay a queued world packet (");
					bepInExErrorLogInterpolatedStringHandler.AppendFormatted(pendingWorldPacket.Origin);
					bepInExErrorLogInterpolatedStringHandler.AppendLiteral("): ");
					bepInExErrorLogInterpolatedStringHandler.AppendFormatted(ex.Message);
				}
				logger.LogError(bepInExErrorLogInterpolatedStringHandler);
			}
		}
		_worldPacketQueueArmed = false;
	}

	internal void ReportDroppedWorldPacket(string origin)
	{
		_worldPacketsDropped++;
		float realtimeSinceStartup = Time.realtimeSinceStartup;
		if (!(realtimeSinceStartup - _worldPacketDropReportedAt < 1f))
		{
			_worldPacketDropReportedAt = realtimeSinceStartup;
			LoadSync.Warn("FikaClient.ReportDroppedWorldPacket", "world packet dropped without a world: " + _worldPacketsDropped + " packet(s) so far, last origin=" + origin + ", queueArmed=" + _worldPacketQueueArmed + " => " + (FikaBackendUtils.IsTransit ? "this is a transit swap: the packets belong to the raid that is being replaced" : "no raid is being loaded, the packets belong to a previous raid and must not be applied"));
		}
	}

	public async Task Init()
	{
		_netClient = new NetManager(this)
		{
			UnconnectedMessagesEnabled = true,
			UpdateTime = 50,
			NatPunchEnabled = false,
			AutoRecycle = true,
			IPv6Enabled = FikaPlugin.Instance.Settings.UseIPv6.Value,
			DisconnectTimeout = System.Math.Max(120, FikaPlugin.Instance.Settings.ConnectionTimeout.Value) * 1000,
			EnableStatistics = true,
			MaxConnectAttempts = 5,
			ReconnectDelay = 1000,
			ChannelsCount = 2,
			UseNativeSockets = NativeSocket.IsSupported
		};
		_netClient.MaxEventsPerPoll = FikaPlugin.Instance.Settings.NetPollBudget.Value;
		_packetProcessor = new NetPacketProcessor();
		_dataWriter = new NetDataWriter();
		_logger = BepInEx.Logging.Logger.CreateLogSource("Fika.Client");
		_inventoryOperations = new System.Collections.Generic.Queue<EFT.InventoryLogic.Operations.AbstractOperation>(8);
		_missingIds = new System.Collections.Generic.List<int>();
		_missingCharacterRequests.Clear();
		_lastCharacterTableIds.Clear();
		_lastCharacterTableVersion = 0;
		_lastCharacterTableFingerprint = 0;
		_lastCharacterTableRequiresConfirmation = false;
		_acknowledgedCharacterTableVersion = 0;
		_fullCharacterRequestVersion = 0;
		_startTime = System.DateTime.Now;
		_handleInventoryOperationCallback = (System.Action<IResult>)HandleResult;
		ObservedPlayers = new System.Collections.Generic.List<ObservedPlayer>();
		PlayerAmount = 1;
		Ping = 0;
		ServerFPS = 0;
		ReadyClients = 0;
		TemporaryStash = Singleton<ItemFactory>.Instance.CreateFakeStash(new Il2CppSystem.Nullable<MongoID>());
		NetworkGameSession.Rtt = 0.0;
		NetworkGameSession.LossPercent = 0;
		_myProfileId = FikaBackendUtils.Profile.ProfileId;
		_genericPacket = new GenericPacket();
		await RegisterPacketsAndTypes();
		await NetManagerUtils.CreateCoopHandler();
		NetManagerUtils.ApplySimulationSettings(_netClient);
		if (FikaBackendUtils.IsHostNatPunch)
		{
			_netClient.Start(FikaBackendUtils.LocalPort);
		}
		else
		{
			_netClient.Start();
		}
		IPEndPoint remoteEndPoint = FikaBackendUtils.RemoteEndPoint;
		string key = FikaProtocol.ConnectionKey(FikaBackendUtils.IsScavLateJoin);
		if (remoteEndPoint == null)
		{
			throw new System.InvalidOperationException("The host address was never resolved (the ping handshake did not complete), so the raid cannot be joined.");
		}
		if (remoteEndPoint.Address == null)
		{
			throw new System.InvalidOperationException("The host address was empty when the raid was joined.");
		}
		ServerConnection = _netClient.Connect(remoteEndPoint, key);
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
		RegisterPacket<InformationPacket>(OnInformationPacketReceived);
		RegisterPacket<TextMessagePacket>(OnTextMessagePacketReceived);
		RegisterPacket<QuestConditionPacket>(OnQuestConditionPacketReceived);
		RegisterPacket<QuestItemPacket>(OnQuestItemPacketReceived);
		RegisterPacket<QuestDropItemPacket>(OnQuestDropItemPacketReceived);
		RegisterPacket<HalloweenEventPacket>(OnHalloweenEventPacketReceived);
		RegisterPacket<KolotunStatePacket>(OnKolotunStatePacketReceived);
		RegisterPacket<InteractableInitPacket>(OnInteractableInitPacketReceived);
		RegisterPacket<StatisticsPacket>(OnStatisticsPacketReceived);
		RegisterPacket<WorldLootPacket>(OnWorldLootPacketReceived);
		RegisterPacket<SpawnSyncObjectPacket>(OnSpawnSyncObjectPacketReceived);
		RegisterPacket<BTRInteractionPacket>(OnBTRInteractionPacketReceived);
		RegisterPacket<FlareSuccessPacket>(OnFlareSuccessPacketReceived);
		RegisterPacket<BufferZonePacket>(OnBufferZonePacketReceived);
		RegisterPacket<SentryAccessPacket>(OnSentryAccessPacketReceived);
		RegisterPacket<ResyncInventoryIdPacket>(OnResyncInventoryIdPacketReceived);
		RegisterPacket<InventoryResyncPacket>(OnInventoryResyncPacketReceived);
		RegisterPacket<InventoryRecoveryPacket>(OnInventoryRecoveryPacketReceived);
		RegisterPacket<NetworkSettingsPacket>(OnNetworkSettingsPacketReceived);
		RegisterPacket<SyncTransitControllersPacket>(OnSyncTransitControllersPacketReceived);
		TransitZonePresence.RegisterOnClient(this);
		FlareExfilActivationPacket.RegisterOnClient(this);
		FikaBotEventRelay.RegisterOnClient(this);
		RegisterPacket<TransitEventPacket>(OnTransitEventPacketReceived);
		RegisterPacket<BotStatePacket>(OnBotStatePacketReceived);
		RegisterPacket<LoadingProfilePacket>(OnLoadingProfilePacketReceived);
		RegisterPacket<SideEffectPacket>(OnSideEffectPacketReceived);
		RegisterPacket<RequestPacket>(OnRequestPacketReceived);
		RegisterPacket<InRaidQuestPacket>(OnInraidQuestPacketReceived);
		RegisterPacket<EventControllerEventPacket>(OnEventControllerEventPacketReceived);
		RegisterPacket<EventControllerInteractPacket>(OnEventControllerInteractPacketReceived);
		RegisterPacket<SyncTrapsPacket>(OnSyncTrapsPacketReceived);
		RegisterPacket<StashesPacket>(OnStashesPacketReceived);
		RegisterPacket<MessagePacket>(OnMessagePacketReceived);
		RegisterPacket<LoadingScreenPacket>(OnLoadingScreenPacketReceived);
		RegisterPacket<LoadingScreenPlayersPacket>(OnLoadingScreenPlayersPacketReceived);
		RegisterPacket<SyncEventPacket>(OnSyncEventPacketReceived);
		RegisterPacket<ClearSnapshotterPacket>(OnClearSnapshotterPacketReceived);
		RegisterPacket<ProceedResponsePacket>(OnProceedResponsePacketReceived);
		RegisterPacket<SpawnItemInInventoryPacket>(SpawnItemInInventoryPacketReceived);
		RegisterPacket<PasscodeInitPacket>(OnPasscodeInitPacketReceived);
		RegisterPacket<PasscodeResultPacket>(OnPasscodeResultPacketReceived);
		RegisterPacket<CutsceneStartPacket>(OnCutsceneStartPacketReceived);
		RegisterPacket<CutsceneSkipPacket>(OnCutsceneSkipPacketReceived);
		RegisterPacket<CutsceneEndPacket>(OnCutsceneEndPacketReceived);
		RegisterPacket<CutsceneTimePacket>(OnCutsceneTimePacketReceived);
		RegisterPacket<FinalMissionPacket>(OnFinalMissionPacketReceived);
		RegisterReusable<WorldPacket>(OnWorldPacketReceived);
		RegisterNetReusable<WeaponPacket>(OnWeaponPacketReceived);
		RegisterNetReusable<CommonPlayerPacket>(OnCommonPlayerPacketReceived);
		RegisterNetReusable<GenericPacket>(OnGenericPacketReceived);
		return Task.CompletedTask;
	}

	public void SetupGameVariables(FikaPlayer fikaPlayer)
	{
		MyPlayer = fikaPlayer;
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
		//IL_007b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0080: Unknown result type (might be due to invalid IL or missing references)
		RaidInteractionSync.Tick();
		_netClient?.PollEvents();
		if (MyPlayer != null)
		{
			(MyPlayer.InventoryController?.TryCast<ClientInventoryController>())?.TickInventoryRecovery();
		}
		ReportPollBurst();
		ApplyPendingRaidInteractions();
		ApplyPendingMapState();
		FlushPendingTransitEvents();
		FlushPendingWorldPackets();
		LoadingScreenUI.TickPeerStateHeartbeat();
		double networkTime = NetworkTimeSync.NetworkTime;
		System.Collections.Generic.List<ObservedPlayer> observedPlayers = ObservedPlayers;
		int count = observedPlayers.Count;
		for (int i = 0; i < count; i++)
		{
			observedPlayers[i].ManualStateUpdate(networkTime);
		}
		HandleInventoryOperations();
		if ((UnityEngine.Object)(object)_fikaChat != null)
		{
			KeyboardShortcut value = FikaPlugin.Instance.Settings.ChatKey.Value;
			if (Input.GetKeyDown(value.MainKey))
			{
				_fikaChat.ToggleChat();
			}
		}
	}

	private void ReportPollBurst()
	{
		try
		{
			NetManager netClient = _netClient;
			if (netClient == null)
			{
				return;
			}
			int lastPollEventCount = netClient.LastPollEventCount;
			if (lastPollEventCount >= 48)
			{
				_pollBursts++;
				float realtimeSinceStartup = Time.realtimeSinceStartup;
				if (!(realtimeSinceStartup < _nextPollBurstReport))
				{
					_nextPollBurstReport = realtimeSinceStartup + 2f;
					FikaGlobals.LogWarning("[NetPoll] one frame delivered " + lastPollEventCount + " network event(s) in a row (bursts=" + _pollBursts + ", max=" + netClient.MaxPollEventCount + ", deferredTotal=" + netClient.DeferredEventCount + ", budget=" + netClient.MaxEventsPerPoll + ") => every arrived event of every peer is parsed and applied inside that frame; a budget above 0 spreads the next burst over the following frames", "ReportPollBurst");
				}
			}
		}
		catch (System.Exception)
		{
		}
	}

	private void QueueTransitEvent(TransitEventPacket packet)
	{
		if (packet != null)
		{
			if (_pendingTransitEvents.Count >= 256)
			{
				_logger.LogError("Transit startup event queue exceeded its limit");
				return;
			}
			NoteTransitEventQueued(packet.EventType);
			_pendingTransitEvents.Enqueue((new TransitEventPacket
			{
				EventType = packet.EventType,
				TransitEvent = packet.TransitEvent,
				TransitId = packet.TransitId,
				PlayerId = packet.PlayerId,
				Destination = packet.Destination,
				EnabledPointIds = packet.EnabledPointIds,
				RegisteredPointId = packet.RegisteredPointId,
				KeyId = packet.KeyId,
				SelectedTime = packet.SelectedTime
			}, _mapStateGeneration));
		}
	}

	private void FlushPendingTransitEvents()
	{
		Fika.Core.Main.ClientClasses.ClientTransitController clientTransitController = FikaWorldControllers.Find<Fika.Core.Main.ClientClasses.ClientTransitController>(Singleton<GameWorld>.Instance?.TransitController);
		if (clientTransitController == null)
		{
			return;
		}
		(TransitEventPacket, int) result;
		while (_pendingTransitEvents.TryDequeue(out result))
		{
			if (!IsTransitEventGenerationCurrent(result.Item2))
			{
				DropStaleTransitEvent(result.Item1, result.Item2, "the flush of the new raid");
				continue;
			}
			var (transitEventPacket, _) = result;
			if (transitEventPacket.EventType == TransitEventPacket.ETransitEventType.Init)
			{
				clientTransitController.ReceiveSnapshot(transitEventPacket);
			}
			else
			{
				clientTransitController.ReceiveEvent(transitEventPacket);
			}
		}
		clientTransitController.ProcessPendingInitialization();
	}

	private void HandleInventoryOperations()
	{
		while (_inventoryOperations.Count > 0 && !_inventoryOperations.Peek().WaitingForForeignEvents())
		{
			_inventoryOperations.Dequeue().Execute(_handleInventoryOperationCallback);
		}
	}

	private void OnDestroy()
	{
		ShutdownVOIP();
		ClearRaidInteractions();
		ClearMapState();
		_pendingTransitEvents.Clear();
		_pendingWorldPackets.Clear();
		_worldPacketQueueArmed = false;
		_netClient?.Stop();
		_genericPacket.Clear();
		PoolUtils.ReleaseAll();
		if ((UnityEngine.Object)(object)_fikaChat != null)
		{
			UnityEngine.Object.Destroy((UnityEngine.Object)(object)_fikaChat);
		}
		FikaEventDispatcher.DispatchEvent(new FikaNetworkManagerDestroyedEvent(this));
	}

	public void SendData<T>(ref T packet, DeliveryMethod deliveryMethod, bool broadcast = false) where T : INetSerializable
	{
		NetPeer netPeer = ServerConnection ?? _netClient?.FirstPeer;
		if (netPeer == null)
		{
			_logger.LogError("SendData<" + typeof(T).Name + "> was dropped: no host connection is cached. The client would stall on the next server response.");
			return;
		}
		if (ServerConnection == null)
		{
			NetPeer netPeer2 = (ServerConnection = netPeer);
		}
		_dataWriter.Reset();
		_dataWriter.Put(broadcast);
		_dataWriter.PutEnum(NetworkUtils.EPacketType.Serializable);
		_packetProcessor.WriteNetSerializable(_dataWriter, ref packet);
		netPeer.Send(_dataWriter.AsReadOnlySpan(), deliveryMethod, FikaChannels.For(ref packet));
	}

	public void SendPlayerState(ref PlayerStateData packet)
	{
		if (_netClient == null || _netClient.ConnectedPeersCount == 0)
		{
			return;
		}
		_dataWriter.Reset();
		_dataWriter.Put(value: true);
		_dataWriter.PutEnum(NetworkUtils.EPacketType.PlayerState);
		_dataWriter.Put(NetworkTimeSync.NetworkTime);
		_dataWriter.PutUnmanaged(packet);
		_netClient.SendToAll(_dataWriter.AsReadOnlySpan(), DeliveryMethod.Unreliable);
	}

	public void SendGenericPacket(EGenericSubPacketType type, IPoolSubPacket subpacket, bool broadcast = false, NetPeer peerToIgnore = null)
	{
		GenericPacket packet = _genericPacket;
		packet.Type = type;
		packet.SubPacket = subpacket;
		SendNetReusable(ref packet, DeliveryMethod.ReliableOrdered, broadcast);
	}

	public void SendNetReusable<T>(ref T packet, DeliveryMethod deliveryMethod, bool broadcast = false, NetPeer peerToIgnore = null) where T : INetReusable
	{
		try
		{
			_dataWriter.Reset();
			_dataWriter.Put(broadcast);
			_dataWriter.PutEnum(NetworkUtils.EPacketType.Serializable);
			_packetProcessor.WriteNetReusable(_dataWriter, ref packet);
			byte channel = packet is GenericPacket genericPacket ? FikaChannels.ForGeneric(genericPacket.Type) : (byte)0;
			_netClient.SendToAll(_dataWriter.AsReadOnlySpan(), deliveryMethod, channel);
		}
		finally
		{
			packet.Clear();
		}
	}

	public void SendDataToPeer<T>(ref T packet, DeliveryMethod deliveryMethod, NetPeer peer) where T : INetSerializable
	{
		_dataWriter.Reset();
		_dataWriter.Put(value: false);
		_dataWriter.PutEnum(NetworkUtils.EPacketType.Serializable);
		_packetProcessor.WriteNetSerializable(_dataWriter, ref packet);
		peer.Send(_dataWriter.AsReadOnlySpan(), deliveryMethod, FikaChannels.For(ref packet));
	}

	public void SendVOIPData(System.ArraySegment<byte> data, DeliveryMethod deliveryMethod, NetPeer peer = null)
	{
		NetPeer firstPeer = _netClient.FirstPeer;
		if (firstPeer != null)
		{
			_dataWriter.Reset();
			_dataWriter.Put(value: false);
			_dataWriter.PutEnum(NetworkUtils.EPacketType.VOIP);
			_dataWriter.Put((System.ReadOnlySpan<byte>)data.AsSpan());
			firstPeer.Send(_dataWriter.AsReadOnlySpan(), deliveryMethod);
		}
	}

	public void SendReusable<T>(T packet, DeliveryMethod deliveryMethod) where T : class, IReusable, new()
	{
		NetPeer firstPeer = _netClient.FirstPeer;
		if (firstPeer != null)
		{
			_dataWriter.Reset();
			_dataWriter.Put(value: true);
			_dataWriter.PutEnum(NetworkUtils.EPacketType.Serializable);
			_packetProcessor.Write(_dataWriter, packet);
			firstPeer.Send(_dataWriter.AsReadOnlySpan(), deliveryMethod);
		}
		packet.Flush();
	}

	public void OnPeerConnected(NetPeer peer)
	{
		FikaNotifications.DisplayMessageNotification(string.Format("F_Client_ConnectedToServer".Localized(), FikaBackendUtils.RemoteEndPoint.Port), ENotificationDurationType.Default, ENotificationIconType.Friend);
		Profile liteProfile = FikaGlobals.GetLiteProfile(FikaBackendUtils.IsScav);
		if (liteProfile == null)
		{
			_logger.LogError("OnPeerConnected: Own profile was null!");
			return;
		}
		NetworkSettingsPacket packet = new NetworkSettingsPacket
		{
			ProfileId = liteProfile.ProfileId
		};
		SendData(ref packet, DeliveryMethod.ReliableOrdered);
		liteProfile.Info.SetProfileNickname(FikaBackendUtils.PMCName ?? liteProfile.Nickname);
		System.Collections.Generic.Dictionary<Profile, bool> dictionary = new System.Collections.Generic.Dictionary<Profile, bool>();
		dictionary.Add(liteProfile, value: false);
		LoadingProfilePacket packet2 = new LoadingProfilePacket
		{
			Profiles = dictionary
		};
		SendData(ref packet2, DeliveryMethod.ReliableOrdered);
		FikaEventDispatcher.DispatchEvent(new PeerConnectedEvent(peer, this));
	}

	public void OnNetworkError(IPEndPoint endPoint, SocketError socketErrorCode)
	{
		_logger.LogError("[CLIENT] We received error " + socketErrorCode);
	}

	public void OnNetworkReceive(NetPeer peer, NetPacketReader reader, byte channelNumber, DeliveryMethod deliveryMethod)
	{
		LoadSync.NotePeerPacket("client receive");
		switch (reader.GetEnum<NetworkUtils.EPacketType>())
		{
		case NetworkUtils.EPacketType.Serializable:
			_packetProcessor.ReadAllPackets(reader, peer);
			break;
		case NetworkUtils.EPacketType.PlayerState:
		{
			double remoteTime = reader.GetDouble();
			double networkTime = NetworkTimeSync.NetworkTime;
			System.ReadOnlySpan<PlayerStateData> readOnlySpan = MemoryMarshal.Cast<byte, PlayerStateData>(reader.GetRemainingBytesSpan());
			for (int i = 0; i < readOnlySpan.Length; i++)
			{
				ref readonly PlayerStateData reference = ref readOnlySpan[i];
				if (_coopHandler.Players.TryGetValue(reference.NetId, out var value))
				{
					PlayerStateSnapshot snapshot = new PlayerStateSnapshot(in reference, remoteTime, networkTime);
					value.Snapshotter.AddSnapshot(in snapshot);
				}
			}
			break;
		}
		case NetworkUtils.EPacketType.BTR:
		{
			ShapshotBTRMessage unmanaged = reader.GetUnmanaged<ShapshotBTRMessage>();
			QueueBtrState(unmanaged);
			break;
		}
		case NetworkUtils.EPacketType.VOIP:
			if (VOIPClient != null)
			{
				VOIPClient.NetworkReceivedPacket(reader.GetRemainingBytesSegment().ToNative());
			}
			break;
		}
	}

	public void OnNetworkReceiveUnconnected(IPEndPoint remoteEndPoint, NetPacketReader reader, UnconnectedMessageType messageType)
	{
		if (messageType == UnconnectedMessageType.BasicMessage && _netClient.ConnectedPeersCount == 0 && reader.GetInt() == 1)
		{
			_logger.LogInfo("[CLIENT] Received discovery response. Connecting to: " + remoteEndPoint);
			ServerConnection = _netClient.Connect(remoteEndPoint, NetDataWriter.FromString(FikaProtocol.ConnectionKey(FikaBackendUtils.IsScavLateJoin)).AsReadOnlySpan());
		}
	}

	public void OnNetworkLatencyUpdate(NetPeer peer, int latency)
	{
		Ping = latency;
		NetworkGameSession.Rtt = peer.RoundTripTime;
		NetworkGameSession.LossPercent = (int)NetClient.Statistics.PacketLossPercent;
	}

	public void OnConnectionRequest(ConnectionRequest request)
	{
	}

	public void OnPeerDisconnected(NetPeer peer, DisconnectInfo disconnectInfo)
	{
		_logger.LogInfo("[CLIENT] We disconnected because " + disconnectInfo.Reason);
		if (disconnectInfo.Reason == DisconnectReason.Timeout)
		{
			NotificationManager.DisplayWarningNotification("F_Client_LostConnection".Localized());
			bool isEnabled;
			try
			{
				MyPlayer?.PacketSender?.DestroyThis();
			}
			catch (System.Exception t)
			{
				ManualLogSource logger = _logger;
				BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(53, 1, out isEnabled);
				if (isEnabled)
				{
					bepInExErrorLogInterpolatedStringHandler.AppendLiteral("Could not stop the timed-out player's packet sender: ");
					bepInExErrorLogInterpolatedStringHandler.AppendFormatted(t);
				}
				logger.LogError(bepInExErrorLogInterpolatedStringHandler);
			}
			finally
			{
				try
				{
					UnityEngine.Object.Destroy(this);
				}
				catch (System.Exception t2)
				{
					ManualLogSource logger2 = _logger;
					BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(40, 1, out isEnabled);
					if (isEnabled)
					{
						bepInExErrorLogInterpolatedStringHandler.AppendLiteral("Could not destroy the timed-out client: ");
						bepInExErrorLogInterpolatedStringHandler.AppendFormatted(t2);
					}
					logger2.LogError(bepInExErrorLogInterpolatedStringHandler);
				}
				try
				{
					FikaSingleton<FikaClient>.TryRelease(this);
				}
				catch (System.Exception t3)
				{
					ManualLogSource logger3 = _logger;
					BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(50, 1, out isEnabled);
					if (isEnabled)
					{
						bepInExErrorLogInterpolatedStringHandler.AppendLiteral("Could not release the timed-out client singleton: ");
						bepInExErrorLogInterpolatedStringHandler.AppendFormatted(t3);
					}
					logger3.LogError(bepInExErrorLogInterpolatedStringHandler);
				}
			}
		}
		if (disconnectInfo.Reason == DisconnectReason.ConnectionRejected)
		{
			string text = disconnectInfo.AdditionalData.GetString();
			if (!string.IsNullOrEmpty(text))
			{
				NotificationManager.DisplayWarningNotification(text);
				return;
			}
			_logger.LogError("OnPeerDisconnected: Rejected connection but no reason");
		}
		try
		{
			if (FikaSingleton<IFikaGame>.Instantiated && FikaSingleton<IFikaGame>.Instance is CoopGame { Status: GameStatus.Running } coopGame)
			{
				_logger.LogWarning("[CLIENT] the host connection is gone (" + disconnectInfo.Reason.ToString() + "): ending the raid locally so this client does not stay stuck");
				coopGame.Stop(FikaBackendUtils.Profile.ProfileId, ExitStatus.Runner, null);
			}
		}
		catch (System.Exception ex)
		{
			_logger.LogError("[CLIENT] could not end the raid after the host disconnected: " + ex.GetType().Name + ": " + ex.Message);
		}
		FikaEventDispatcher.DispatchEvent(new PeerDisconnectedEvent(peer, this));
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
		_logger.LogInfo("..:: Fika Client Session Statistics ::..");
		ManualLogSource logger = _logger;
		BepInExInfoLogInterpolatedStringHandler bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(14, 1, out var isEnabled);
		if (isEnabled)
		{
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral("Sent packets: ");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(_netClient.Statistics.PacketsSent);
		}
		logger.LogInfo(bepInExInfoLogInterpolatedStringHandler);
		ManualLogSource logger2 = _logger;
		bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(11, 1, out isEnabled);
		if (isEnabled)
		{
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral("Sent data: ");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(FikaGlobals.FormatFileSize(_netClient.Statistics.BytesSent));
		}
		logger2.LogInfo(bepInExInfoLogInterpolatedStringHandler);
		ManualLogSource logger3 = _logger;
		bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(18, 1, out isEnabled);
		if (isEnabled)
		{
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral("Received packets: ");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(_netClient.Statistics.PacketsReceived);
		}
		logger3.LogInfo(bepInExInfoLogInterpolatedStringHandler);
		ManualLogSource logger4 = _logger;
		bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(15, 1, out isEnabled);
		if (isEnabled)
		{
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral("Received data: ");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(FikaGlobals.FormatFileSize(_netClient.Statistics.BytesReceived));
		}
		logger4.LogInfo(bepInExInfoLogInterpolatedStringHandler);
		ManualLogSource logger5 = _logger;
		bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(14, 1, out isEnabled);
		if (isEnabled)
		{
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral("Packet loss: ");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(_netClient.Statistics.PacketLossPercent);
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

	public NetPeer GetPeerById(int id)
	{
		return (NetPeer)_netClient.GetPeerById(id);
	}

	private void HandleInventoryPacket(InventoryPacket packet, FikaPlayer player)
	{
		if (packet.Descriptor == null)
		{
			_logger.LogError("HandleInventoryPacket::Descriptor was null!");
			return;
		}
		InventoryController inventoryController = player.InventoryController;
		bool isEnabled;
		if (inventoryController != null)
		{
			try
			{
				if (inventoryController is IOperationHandler operationHandler)
				{
					OperationCreationResult operationCreationResult = operationHandler.CreateOperationFromDescriptor(packet.Descriptor);
					if (!operationCreationResult.Succeeded)
					{
						ManualLogSource logger = _logger;
						BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(101, 5, out isEnabled);
						if (isEnabled)
						{
							bepInExErrorLogInterpolatedStringHandler.AppendLiteral("HandleInventoryPacket::Unable to process descriptor from netId ");
							bepInExErrorLogInterpolatedStringHandler.AppendFormatted(packet.NetId);
							bepInExErrorLogInterpolatedStringHandler.AppendLiteral(", ");
							bepInExErrorLogInterpolatedStringHandler.AppendLiteral("operation: ");
							bepInExErrorLogInterpolatedStringHandler.AppendFormatted(packet.Descriptor.GetIl2CppType().FullName);
							bepInExErrorLogInterpolatedStringHandler.AppendLiteral(" #");
							bepInExErrorLogInterpolatedStringHandler.AppendFormatted(packet.Descriptor.OperationId);
							bepInExErrorLogInterpolatedStringHandler.AppendLiteral(", ");
							bepInExErrorLogInterpolatedStringHandler.AppendLiteral("descriptor: ");
							bepInExErrorLogInterpolatedStringHandler.AppendFormatted(packet.Descriptor.ToString());
							bepInExErrorLogInterpolatedStringHandler.AppendLiteral(", error: ");
							bepInExErrorLogInterpolatedStringHandler.AppendFormatted(operationCreationResult.Error?.ToString());
						}
						logger.LogError(bepInExErrorLogInterpolatedStringHandler);
					}
					else
					{
						_inventoryOperations.Enqueue(operationCreationResult.Value);
						HandleInventoryOperations();
					}
				}
				else
				{
					ManualLogSource logger2 = _logger;
					BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(67, 2, out isEnabled);
					if (isEnabled)
					{
						bepInExErrorLogInterpolatedStringHandler.AppendLiteral("Player ");
						bepInExErrorLogInterpolatedStringHandler.AppendFormatted(player.Profile.GetCorrectedNickname());
						bepInExErrorLogInterpolatedStringHandler.AppendLiteral(" is not allowed to process inventory operations. Operation: ");
						bepInExErrorLogInterpolatedStringHandler.AppendFormatted(packet.Descriptor.GetType().Name);
					}
					logger2.LogError(bepInExErrorLogInterpolatedStringHandler);
				}
				return;
			}
			catch (System.Exception t)
			{
				ManualLogSource logger3 = _logger;
				BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(41, 1, out isEnabled);
				if (isEnabled)
				{
					bepInExErrorLogInterpolatedStringHandler.AppendLiteral("HandleInventoryPacket::Exception thrown: ");
					bepInExErrorLogInterpolatedStringHandler.AppendFormatted(t);
				}
				logger3.LogError(bepInExErrorLogInterpolatedStringHandler);
				return;
			}
		}
		_logger.LogError("HandleInventoryPacket: inventory was null!");
	}

	private void HandleResult(IResult result)
	{
		if (result.Failed)
		{
			ManualLogSource logger = _logger;
			BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(20, 1, out var isEnabled);
			if (isEnabled)
			{
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral("Error in operation: ");
				bepInExErrorLogInterpolatedStringHandler.AppendFormatted(result.Error);
			}
			logger.LogError(bepInExErrorLogInterpolatedStringHandler);
		}
	}

	private bool BindMapWorld()
	{
		GameWorld instance = Singleton<GameWorld>.Instance;
		if (instance == null)
		{
			return false;
		}
		if (_mapStateWorld != null && _mapStateWorld.Pointer != instance.Pointer)
		{
			ClearMapState();
		}
		if ((object)_mapStateWorld == null)
		{
			_mapStateWorld = instance;
		}
		return true;
	}

	private void ClearMapState()
	{
		_mapStateWorld = null;
		_pendingBtrStashes = (_pendingTransitStashes = null);
		_pendingBtrSpawn = null;
		_readyBtrView = null;
		_hasBtrState = false;
		_appliedBtrGeneration = 0u;
		_pendingRunddans = null;
		_pendingRunddansDurability = null;
		_pendingRunddansDateTimes = null;
		_pendingRunddansStarted = false;
		_pendingRunddansMessages.Clear();
		_pendingKolotunState = null;
		_kolotunStateDeadline = 0f;
		_mapStateGeneration++;
		int num = DropStaleTransitQueue(_mapStateGeneration);
		if (_pendingTransitHistory.HasValue && _pendingTransitHistoryGeneration < _mapStateGeneration - 1)
		{
			num++;
			_pendingTransitHistory = null;
		}
		ReportTransitQueueAtWorldSwap(_mapStateGeneration, num);
		_pendingEventItems.Clear();
	}

	private int DropStaleTransitQueue(int generation)
	{
		if (_pendingTransitEvents.Count == 0)
		{
			return 0;
		}
		System.Collections.Generic.List<(TransitEventPacket, int)> list = new System.Collections.Generic.List<(TransitEventPacket, int)>(_pendingTransitEvents.Count);
		int num = 0;
		(TransitEventPacket, int) result;
		while (_pendingTransitEvents.TryDequeue(out result))
		{
			if (result.Item2 < generation - 1)
			{
				num++;
				DropStaleTransitEvent(result.Item1, result.Item2, "a world swap");
			}
			else
			{
				list.Add(result);
			}
		}
		foreach (var item in list)
		{
			_pendingTransitEvents.Enqueue(item);
		}
		return num;
	}

	private bool IsTransitEventGenerationCurrent(int generation)
	{
		return generation >= _mapStateGeneration - 1;
	}

	private void DropStaleTransitEvent(TransitEventPacket packet, int generation, string site)
	{
		_transitQueueDroppedThisWindow++;
	}

	private void ReportTransitQueueAtWorldSwap(int generation, int droppedAtSwap)
	{
		int count = _pendingTransitEvents.Count;
		_ = _pendingTransitHistory.HasValue;
		if (_transitQueueReceivedThisWindow == 0 && count == 0 && droppedAtSwap == 0 && !_pendingTransitHistory.HasValue)
		{
			return;
		}
		StringBuilder stringBuilder = new StringBuilder();
		foreach (System.Collections.Generic.KeyValuePair<string, int> item in _transitQueueTypesThisWindow)
		{
			if (stringBuilder.Length > 0)
			{
				stringBuilder.Append(',');
			}
			stringBuilder.Append(item.Key).Append('=').Append(item.Value);
		}
		_transitQueueReceivedThisWindow = 0;
		_transitQueueDroppedThisWindow = 0;
		_transitQueueTypesThisWindow.Clear();
	}

	internal void NoteTransitEventQueued(TransitEventPacket.ETransitEventType type)
	{
		_transitQueueReceivedThisWindow++;
		string key = type.ToString();
		_transitQueueTypesThisWindow.TryGetValue(key, out var value);
		_transitQueueTypesThisWindow[key] = value + 1;
	}

	private void QueueStashes(StashesPacket packet)
	{
		if (packet.HasBTR)
		{
			_pendingBtrStashes = packet.BTRStashes;
		}
		if (packet.HasTransit)
		{
			_pendingTransitStashes = packet.TransitStashes;
		}
		_stashDeadline = Time.unscaledTime + 60f;
	}

	internal void QueueBtrSpawn(BtrSpawn packet)
	{
		if (packet.Generation > _appliedBtrGeneration && (_pendingBtrSpawn == null || packet.Generation >= _pendingBtrSpawn.Generation))
		{
			_pendingBtrSpawn = BtrSpawn.CreateInstance();
			_pendingBtrSpawn.Position = packet.Position;
			_pendingBtrSpawn.Rotation = packet.Rotation;
			_pendingBtrSpawn.PlayerRaidId = packet.PlayerRaidId;
			_pendingBtrSpawn.Generation = packet.Generation;
		}
	}

	internal void MarkBtrViewReady(BTRView view)
	{
		if (!(view == null))
		{
			if (Singleton<GameWorld>.Instance != null)
			{
				BindMapWorld();
			}
			_readyBtrView = view;
		}
	}

	private static void EnsureBtrViewVisible(BTRView view)
	{
		try
		{
			if (!(view == null) && !view._viewVisible)
			{
				view.ShowView();
				FikaGlobals.LogInfo("[BtrDiag] view shown by Fika (the native client path never calls ShowView)", "EnsureBtrViewVisible");
			}
		}
		catch (System.Exception value)
		{
			FikaGlobals.LogError($"BTR view could not be shown: {value}", "EnsureBtrViewVisible");
		}
	}

	private void QueueBtrState(ShapshotBTRMessage state)
	{
		_pendingBtrState = state;
		_hasBtrState = true;
	}

	private void QueueRunddansState(EventControllerEventPacket packet)
	{
		_pendingRunddans = packet.Event?.TryCast<RunddansStateEvent>();
		_pendingRunddansDurability = packet.Durability;
		_pendingRunddansDateTimes = packet.DateTimeTicks;
		if (!(_pendingRunddans?.Objects != null))
		{
			return;
		}
		foreach (Il2CppSystem.Collections.Generic.KeyValuePair<int, EventObject.EState> @object in _pendingRunddans.Objects)
		{
			if (@object.Value == EventObject.EState.Running)
			{
				_pendingRunddansStarted = true;
				break;
			}
		}
	}

	private void QueueKolotunState(KolotunStatePacket packet)
	{
		if (Singleton<GameWorld>.Instance != null)
		{
			BindMapWorld();
		}
		_pendingKolotunState = packet;
		_kolotunStateDeadline = Time.unscaledTime + 60f;
	}

	private void QueueRunddansStarted()
	{
		_pendingRunddansStarted = true;
		BindMapWorld();
	}

	private void QueueRunddansMessage(EventControllerEventPacket packet)
	{
		if (!(packet.Event == null))
		{
			BindMapWorld();
			if (_pendingRunddansMessages.Count >= 256)
			{
				_logger.LogError("Too many pending Runddans messages");
			}
			else
			{
				_pendingRunddansMessages.Enqueue(packet);
			}
		}
	}

	private void QueueTransitHistory(SyncTransitControllersPacket packet)
	{
		_pendingTransitHistory = packet;
		_pendingTransitHistoryGeneration = _mapStateGeneration;
		BindMapWorld();
	}

	private void QueueEventItemRemoval(int netId, string itemId)
	{
		if (!string.IsNullOrEmpty(itemId))
		{
			if (_pendingEventItems.Count >= 256)
			{
				_pendingEventItemsDropped++;
				float unscaledTime = Time.unscaledTime;
				if (unscaledTime - _pendingEventItemsDropReportedAt >= 1f)
				{
					_pendingEventItemsDropReportedAt = unscaledTime;
					_logger.LogWarning("Event item removal dropped: the pending queue is full (256), dropped " + _pendingEventItemsDropped + " so far");
				}
				return;
			}
			_pendingEventItems.TryAdd((netId, itemId), Time.unscaledTime + 60f);
		}
	}

	private void ApplyPendingMapState()
	{
		GameWorld instance = Singleton<GameWorld>.Instance;
		if (instance == null || !BindMapWorld())
		{
			return;
		}
		if (instance.Pointer != _mapStateWorld.Pointer)
		{
			ClearMapState();
			_mapStateWorld = instance;
			return;
		}
		bool isEnabled;
		try
		{
			SyncTransitControllersPacket? pendingTransitHistory = _pendingTransitHistory;
			if (pendingTransitHistory.HasValue)
			{
				SyncTransitControllersPacket valueOrDefault = pendingTransitHistory.GetValueOrDefault();
				if (instance.TransitController != null)
				{
					if (!IsTransitEventGenerationCurrent(_pendingTransitHistoryGeneration))
					{
						LoadSync.Warn("FikaClient.ApplyPendingMapState", "the pending transit history for " + valueOrDefault.ProfileId + " was dropped: it was queued in map-state generation " + _pendingTransitHistoryGeneration + " and this world is generation " + _mapStateGeneration);
						_pendingTransitHistory = null;
					}
					else
					{
						instance.TransitController.summonedTransits[valueOrDefault.ProfileId] = new Transit(valueOrDefault.RaidId, valueOrDefault.Count, valueOrDefault.Maps, valueOrDefault.Events);
						_pendingTransitHistory = null;
					}
				}
			}
			if (_pendingBtrStashes != null && ApplyTransferStashes(instance.BtrController?.TransferItemsController, _pendingBtrStashes, "BTR"))
			{
				_pendingBtrStashes = null;
			}
			if (_pendingTransitStashes != null && ApplyTransferStashes(instance.TransitController?.TransferItemsController, _pendingTransitStashes, "BTR"))
			{
				_pendingTransitStashes = null;
			}
			if ((_pendingBtrStashes != null || _pendingTransitStashes != null) && Time.unscaledTime > _stashDeadline)
			{
				_logger.LogError("Transfer stash initialization timed out waiting for map controllers");
				_pendingBtrStashes = (_pendingTransitStashes = null);
			}
			BtrController btrController = instance.BtrController;
			if (_readyBtrView != null && btrController?.BtrView != null && btrController.BtrView.Pointer == _readyBtrView.Pointer)
			{
				if (_pendingBtrSpawn != null)
				{
					BtrSpawn pendingBtrSpawn = _pendingBtrSpawn;
					_pendingBtrSpawn = null;
					GlobalEventsController.CreateEvent<BtrSpawnOnThePathEvent>().Invoke(pendingBtrSpawn.Position, pendingBtrSpawn.Rotation, pendingBtrSpawn.PlayerRaidId);
					_appliedBtrGeneration = pendingBtrSpawn.Generation;
					EnsureBtrViewVisible(btrController.BtrView);
				}
				if (_hasBtrState && _appliedBtrGeneration != 0)
				{
					_readyBtrView.SyncViewFromServer(ref _pendingBtrState);
					EnsureBtrViewVisible(_readyBtrView);
					_hasBtrState = false;
				}
			}
			if (_pendingRunddans != null && MyPlayer != null)
			{
				Fika.Core.Main.ClientClasses.ClientRunddansController clientRunddansController = FikaWorldControllers.Find<Fika.Core.Main.ClientClasses.ClientRunddansController>(instance.RunddansController);
				if (clientRunddansController != null)
				{
					_pendingRunddans.PlayerRaidId = MyPlayer.RaidId;
					clientRunddansController.Native.State(_pendingRunddans);
					Il2CppSystem.Collections.Generic.Dictionary<int, EventObject> objects = clientRunddansController.Native.Objects;
					if ((object)objects != null)
					{
						foreach (System.Collections.Generic.KeyValuePair<int, float> item in _pendingRunddansDurability ?? new System.Collections.Generic.Dictionary<int, float>())
						{
							if (objects.TryGetValue(item.Key, out var value))
							{
								value._durability = item.Value;
								System.Collections.Generic.Dictionary<int, long> pendingRunddansDateTimes = _pendingRunddansDateTimes;
								if (pendingRunddansDateTimes != null && pendingRunddansDateTimes.TryGetValue(item.Key, out var value2) && value2 != 0L)
								{
									value._dateTime = new Il2CppSystem.DateTime(value2);
								}
							}
						}
					}
					_pendingRunddans = null;
					_pendingRunddansDurability = null;
					_pendingRunddansDateTimes = null;
				}
			}
			KolotunStatePacket? pendingKolotunState = _pendingKolotunState;
			if (pendingKolotunState.HasValue)
			{
				KolotunStatePacket valueOrDefault2 = pendingKolotunState.GetValueOrDefault();
				if (instance.KolotunController != null)
				{
					GlobalEventsController.CreateEvent<KolotunStateEvent>().Invoke(valueOrDefault2.IsActive, valueOrDefault2.EventStage);
					_pendingKolotunState = null;
					goto IL_041c;
				}
			}
			if (_pendingKolotunState.HasValue && Time.unscaledTime > _kolotunStateDeadline)
			{
				_logger.LogError("Kolotun state timed out waiting for the map controller");
				_pendingKolotunState = null;
			}
			goto IL_041c;
			IL_041c:
			if (FikaWorldControllers.Find<Fika.Core.Main.ClientClasses.ClientRunddansController>(instance.RunddansController) != null)
			{
				if (_pendingRunddansStarted)
				{
					Fika.Core.Main.ClientClasses.ClientTransitController clientTransitController = FikaWorldControllers.Find<Fika.Core.Main.ClientClasses.ClientTransitController>(instance.TransitController);
					if (clientTransitController != null)
					{
						clientTransitController.Native.EnablePoints(exceptEvents: false);
						clientTransitController.UpdateTimers();
						_pendingRunddansStarted = false;
					}
					else if (instance.TransitController == null)
					{
						_pendingRunddansStarted = false;
					}
				}
				while (_pendingRunddansMessages.Count > 0)
				{
					_pendingRunddansMessages.Dequeue().Event?.Invoke();
				}
			}
			if (_pendingEventItems.Count <= 0)
			{
				return;
			}
			Fika.Core.Main.ClientClasses.ClientRunddansController clientRunddansController2 = FikaWorldControllers.Find<Fika.Core.Main.ClientClasses.ClientRunddansController>(instance.RunddansController);
			if (clientRunddansController2 == null)
			{
				return;
			}
			foreach (System.Collections.Generic.KeyValuePair<(int, string), float> item2 in new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<(int, string), float>>(_pendingEventItems))
			{
				if (_coopHandler.Players.TryGetValue(item2.Key.Item1, out var value3))
				{
					clientRunddansController2.DestroyItem(value3, item2.Key.Item2);
					_pendingEventItems.Remove(item2.Key);
				}
				else if (Time.unscaledTime > item2.Value)
				{
					ManualLogSource logger = _logger;
					BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(53, 2, out isEnabled);
					if (isEnabled)
					{
						bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Event item removal expired for missing player ");
						bepInExWarningLogInterpolatedStringHandler.AppendFormatted(item2.Key.Item1);
						bepInExWarningLogInterpolatedStringHandler.AppendLiteral(", item ");
						bepInExWarningLogInterpolatedStringHandler.AppendFormatted(item2.Key.Item2);
					}
					logger.LogWarning(bepInExWarningLogInterpolatedStringHandler);
					_pendingEventItems.Remove(item2.Key);
				}
			}
		}
		catch (System.Exception t)
		{
			ManualLogSource logger2 = _logger;
			BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(33, 1, out isEnabled);
			if (isEnabled)
			{
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral("Map state initialization failed: ");
				bepInExErrorLogInterpolatedStringHandler.AppendFormatted(t);
			}
			logger2.LogError(bepInExErrorLogInterpolatedStringHandler);
			ClearMapState();
		}
	}

	private static bool ApplyTransferStashes(TransferItemsController controller, Stash[] stashes, string name)
	{
		if (controller?.Stash == null)
		{
			return false;
		}
		foreach (Stash stash in stashes)
		{
			bool flag = false;
			foreach (Stash transferContainer in controller._transferContainers)
			{
				if (transferContainer.Id == stash.Id)
				{
					flag = true;
					break;
				}
			}
			if (!flag)
			{
				controller.InitTransferContainer(stash, name);
			}
			System.Collections.Generic.List<EFT.InventoryLogic.Grid> list = new System.Collections.Generic.List<EFT.InventoryLogic.Grid>();
			bool flag2 = false;
			foreach (EFT.InventoryLogic.Grid grid in controller.Stash.Grids)
			{
				if (grid.ID == stash.Id)
				{
					if (flag2)
					{
						continue;
					}
					flag2 = true;
				}
				list.Add(grid);
			}
			if (!flag2)
			{
				list.Add(new EFT.InventoryLogic.Grid(stash.Id, 10, 10, canStretchVertically: true, canStretchHorizontally: false, new Il2CppReferenceArray<ItemFilter>(0), controller.Stash));
			}
			controller.Stash.Grids = list.ToArray();
		}
		return true;
	}

	private void OnFinalMissionPacketReceived(FinalMissionPacket packet)
	{
		if (packet.Message != FinalMissionMessage.Complete)
		{
			FikaFinalMissionDirector.Receive(packet);
		}
	}

	private void OnPasscodeInitPacketReceived(PasscodeInitPacket packet)
	{
		if (!packet.IsRequest)
		{
			_pendingPasscodes = packet;
			KeypadCodeSync.NoteHostSnapshot(packet.Codes, packet.Entries, packet.Hints);
			RaidInteractionSync.NoteHostPasscodeEntries(packet.Entries);
			RaidInteractionSync.NoteHostPasscodeSnapshot(packet.Hints?.Count ?? 0);
		}
	}

	private void OnPasscodeResultPacketReceived(PasscodeResultPacket packet)
	{
		if (_pendingPasscodeResults.Count >= 256)
		{
			_pendingPasscodeResultsDropped++;
			float unscaledTime = Time.unscaledTime;
			if (unscaledTime - _pendingPasscodeResultsDropReportedAt >= 1f)
			{
				_pendingPasscodeResultsDropReportedAt = unscaledTime;
				_logger.LogWarning("Passcode result dropped: the startup queue is full (256), dropped " + _pendingPasscodeResultsDropped + " so far");
			}
			return;
		}
		_pendingPasscodeResults.Enqueue(packet);
	}

	private void OnCutsceneStartPacketReceived(CutsceneStartPacket packet)
	{
		FikaLocalCutsceneTrigger.NoteHostStart(packet.CutsceneId);
		QueueCutscene(packet);
	}

	private void OnCutsceneSkipPacketReceived(CutsceneSkipPacket packet)
	{
		QueueCutscene(packet);
	}

	private void OnCutsceneEndPacketReceived(CutsceneEndPacket packet)
	{
		QueueCutscene(packet);
	}

	private void OnCutsceneTimePacketReceived(CutsceneTimePacket packet)
	{
		QueueCutscene(packet);
	}

	private void QueueCutscene(object packet)
	{
		if (_pendingCutscenes.Count >= 256)
		{
			_pendingCutscenes.Dequeue();
		}
		_pendingCutscenes.Enqueue((packet, Time.unscaledTime));
	}

	internal void DropRaidScopedInteractionCache()
	{
		_pendingPasscodes = null;
		_pendingPasscodeResults.Clear();
	}

	internal void ClearRaidInteractions()
	{
		_pendingPasscodes = null;
		_pendingPasscodeResults.Clear();
		_pendingCutscenes.Clear();
		_activeCutscenes.Clear();
		_skippedCutscenes.Clear();
		_drainBlock = -1;
	}

	private void ApplyPendingRaidInteractions()
	{
		GameWorld world = RaidInteractionSync.World;
		CutsceneBoundary.Tick(world);
		if (!RaidInteractionSync.Ready)
		{
			return;
		}
		int num;
		if (!(world == null))
		{
			if (!(CoopHandler?.MyPlayer == null))
			{
				goto IL_0043;
			}
			num = 3;
		}
		else
		{
			num = 2;
		}
		if (num != 0)
		{
			return;
		}
		goto IL_0043;
		IL_0043:
		ClientPasscodeController clientPasscodeController = world.PasscodeController?.TryCast<ClientPasscodeController>();
		if ((object)clientPasscodeController != null)
		{
			PasscodeInitPacket? pendingPasscodes = _pendingPasscodes;
			if (pendingPasscodes.HasValue)
			{
				PasscodeInitPacket valueOrDefault = pendingPasscodes.GetValueOrDefault();
				Il2CppSystem.Collections.Generic.Dictionary<string, Il2CppSystem.Collections.Generic.List<string>> dictionary = new Il2CppSystem.Collections.Generic.Dictionary<string, Il2CppSystem.Collections.Generic.List<string>>();
				foreach (System.Collections.Generic.KeyValuePair<string, string[]> hint in valueOrDefault.Hints)
				{
					Il2CppSystem.Collections.Generic.List<string> list = new Il2CppSystem.Collections.Generic.List<string>();
					string[] value = hint.Value;
					foreach (string item in value)
					{
						list.Add(item);
					}
					dictionary.Add(hint.Key, list);
				}
				GlobalEventsController.CreateEvent<PasscodeInitSyncEvent>().Invoke(CoopHandler.MyPlayer.RaidId, dictionary.Cast<Il2CppSystem.Collections.Generic.IReadOnlyDictionary<string, Il2CppSystem.Collections.Generic.List<string>>>());
				_pendingPasscodes = null;
				RaidInteractionSync.NotePasscodeInitApplied(valueOrDefault.Hints?.Count ?? 0);
			}
			PasscodeResultPacket result;
			while (_pendingPasscodeResults.TryDequeue(out result))
			{
				GlobalEventsController.CreateEvent<PasscodeAttemptResultEvent>().Invoke(RaidInteractionSync.ToRaidId(result.NetId), result.PasscodeId, result.Successful, result.TerminalNetId);
				if (!result.Successful || !clientPasscodeController._passcodeTerminals.TryGetValue(result.PasscodeId, out var value2))
				{
					continue;
				}
				foreach (PasscodeTerminal item2 in value2)
				{
					if (item2.NetId != result.TerminalNetId)
					{
						continue;
					}
					Unlock(item2.ObjectToUnlock);
					if (!(item2.AdditionalObjectsToUnlock != null))
					{
						continue;
					}
					foreach (WorldInteractiveObject item3 in item2.AdditionalObjectsToUnlock)
					{
						Unlock(item3);
					}
				}
			}
		}
		CutscenesClientController cutscenesClientController = world.CutscenesClientController;
		int num2;
		if (!(cutscenesClientController?._timelinesMapBank == null))
		{
			if (CoopHandler.ShouldSync)
			{
				goto IL_0251;
			}
			num2 = 6;
		}
		else
		{
			num2 = 5;
		}
		if (num2 != 0)
		{
			return;
		}
		goto IL_0251;
		IL_0251:
		(object, float) result2;
		while (_pendingCutscenes.TryDequeue(out result2))
		{
			var (obj, _) = result2;
			if (!(obj is CutsceneStartPacket cutsceneStartPacket))
			{
				if (!(obj is CutsceneSkipPacket cutsceneSkipPacket))
				{
					string value4;
					if (!(obj is CutsceneTimePacket cutsceneTimePacket))
					{
						if (obj is CutsceneEndPacket cutsceneEndPacket && _activeCutscenes.Remove(cutsceneEndPacket.ProcessId, out var value3))
						{
							GlobalEventsController.CreateEvent<CutSceneEndEvent>().Invoke(value3);
							RaidInteractionSync.RestoreLocalDamageAfterCutscene("CutsceneEndPacket");
							RaidInteractionSync.ReleaseLocalSniperImmunity("CutsceneEndPacket");
							if (!_skippedCutscenes.Remove(cutsceneEndPacket.ProcessId) && cutscenesClientController._cutsceneProcessId == cutsceneEndPacket.ProcessId && cutscenesClientController._cutsceneId == value3 && TryGetDirector(cutscenesClientController, value3, out var director))
							{
								cutscenesClientController.StopCutscene(director);
							}
						}
					}
					else if (_activeCutscenes.TryGetValue(cutsceneTimePacket.ProcessId, out value4) && value4 == cutsceneTimePacket.CutsceneId)
					{
						GlobalEventsController.CreateEvent<CorrectCutsceneTimerEvent>().Invoke(cutsceneTimePacket.ElapsedTime + System.Math.Max(0f, Time.unscaledTime - result2.Item2), cutsceneTimePacket.CutsceneId, cutsceneTimePacket.ProcessId);
					}
				}
				else
				{
					if (!_activeCutscenes.ContainsKey(cutsceneSkipPacket.ProcessId))
					{
						continue;
					}
					if (cutsceneSkipPacket.Skip)
					{
						if (_skippedCutscenes.Add(cutsceneSkipPacket.ProcessId))
						{
							GlobalEventsController.CreateEvent<CutsceneSkipEventFromServer>().Invoke(cutsceneSkipPacket.ProcessId);
						}
					}
					else
					{
						GlobalEventsController.CreateEvent<CutsceneSkipIntentionEventFromServer>().Invoke(cutsceneSkipPacket.ProcessId, cutsceneSkipPacket.PlayersCount, cutsceneSkipPacket.SkippingNetIds.Select(RaidInteractionSync.ToPlayerId).ToArray());
					}
				}
			}
			else
			{
				if (_activeCutscenes.ContainsKey(cutsceneStartPacket.ProcessId))
				{
					continue;
				}
				_activeCutscenes.Add(cutsceneStartPacket.ProcessId, cutsceneStartPacket.CutsceneId);
				if (!FikaLocalCutsceneTrigger.HasPlayedLocally(cutsceneStartPacket.CutsceneId))
				{
					float num3 = System.Math.Max(0f, Time.unscaledTime - result2.Item2);
					int[] array = cutsceneStartPacket.NetIds.Select(RaidInteractionSync.ToPlayerId).ToArray();
					int localPlayerId = RaidInteractionSync.LocalPlayerId;
					if ((localPlayerId <= 0 || !array.Contains(localPlayerId)) && CutsceneBoundary.JoinSharedCutscene && localPlayerId > 0)
					{
						int[] array2 = new int[array.Length + 1];
						System.Array.Copy(array, array2, array.Length);
						array2[array.Length] = localPlayerId;
						array = array2;
					}
					GlobalEventsController.CreateEvent<CutSceneStartEvent>().Invoke(cutsceneStartPacket.CutsceneId, cutsceneStartPacket.ProcessId, array, cutsceneStartPacket.InitTime + num3, currentSkip: true);
				}
			}
		}
	}

	private static bool TryGetDirector(CutscenesClientController controller, string cutsceneId, out PlayableDirector director)
	{
		director = null;
		if (controller._directorsByScene == null || string.IsNullOrEmpty(cutsceneId))
		{
			return false;
		}
		if (controller._directorsByScene.TryGetValue(cutsceneId, out director) && director != null)
		{
			return true;
		}
		Il2CppSystem.Collections.Generic.List<MapTimelineData> list = controller._timelinesMapBank?.timelines;
		for (int i = 0; i < (list?.Count ?? 0); i++)
		{
			MapTimelineData mapTimelineData = list[i];
			if (!(mapTimelineData.cutsceneId != cutsceneId) && !string.IsNullOrEmpty(mapTimelineData.sceneName) && controller._directorsByScene.TryGetValue(mapTimelineData.sceneName, out director) && director != null)
			{
				return true;
			}
		}
		if (controller._currentTimelineData.cutsceneId == cutsceneId && !string.IsNullOrEmpty(controller._currentTimelineData.sceneName) && controller._directorsByScene.TryGetValue(controller._currentTimelineData.sceneName, out director) && director != null)
		{
			return true;
		}
		director = null;
		return false;
	}

	private static void Unlock(WorldInteractiveObject door)
	{
		if (door != null && door.DoorState == EDoorState.Locked)
		{
			door.Interact(EInteractionType.Unlock);
		}
	}
}
