using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using BepInEx.Configuration;
using BepInEx.Core.Logging.Interpolation;
using BepInEx.Logging;
using Comfort.Common;
using Diz.Jobs;
using EFT;
using EFT.Communications;
using EFT.HealthSystem;
using EFT.InventoryLogic;
using EFT.UI;
using Fika.Core.Main.GameMode;
using Fika.Core.Main.ObservedClasses;
using Fika.Core.Main.Players;
using Fika.Core.Main.Utils;
using Fika.Core.Networking;
using Fika.Core.Networking.LiteNetLib;
using Fika.Core.Networking.LiteNetLib.Utils;
using Fika.Core.Networking.Packets.Generic;
using Fika.Core.Networking.Packets.Generic.SubPackets;
using Fika.Core.Networking.Packets.Player.Common;
using Fika.Core.Networking.Packets.Player.Common.SubPackets;
using Il2CppInterop.Runtime.Injection;
using Il2CppSystem.Collections.Generic;
using Il2CppSystem.Threading;
using UnityEngine;

namespace Fika.Core.Main.Components;

public class CoopHandler(nint pointer) : MonoBehaviour(pointer)
{
	public enum EQuitState
	{
		None = -1,
		Dead,
		Extracted
	}

	public sealed class SpawnObject(Profile profile, Vector3 position, bool isAlive, bool isAI, int netId, MongoID currentId, ushort firstOperationId, bool isZombie)
	{
		public Profile Profile = profile;

		public Vector3 Position = position;

		public bool IsAlive = isAlive;

		public bool IsAI = isAI;

		public int NetId = netId;

		public MongoID CurrentId = currentId;

		public ushort FirstOperationId = firstOperationId;

		public EHandsControllerType ControllerType;

		public MongoID ItemId;

		public bool IsStationary;

		public byte[] HealthBytes;

		public bool IsZombie = isZombie;

		internal readonly RevivalStateClock RevivalClock = new RevivalStateClock();

		internal readonly System.Collections.Generic.List<byte[]> PendingPackets = new System.Collections.Generic.List<byte[]>();

		internal bool DeathPending;

		internal bool QueuedBeforeWorld;

		internal float QueuedAt;
	}

	private ManualLogSource _logger;

	private System.Collections.Generic.List<int> _queuedPlayers;

	private readonly System.Collections.Generic.Dictionary<int, SpawnObject> _pendingPlayerStates = new System.Collections.Generic.Dictionary<int, SpawnObject>();

	private sealed class CharacterSyncIdentity
	{
		internal string ProfileId;

		internal MongoID ControllerId;

		internal ushort FirstOperationId;
	}

	private readonly System.Collections.Generic.Dictionary<int, CharacterSyncIdentity> _characterSyncIdentities = new System.Collections.Generic.Dictionary<int, CharacterSyncIdentity>();

	private System.Collections.Generic.Queue<SpawnObject> _spawnQueue;

	private bool _isClient;

	private float _charSyncCounter;

	private bool _requestQuitGame;

	private bool _quitAfterExtractLogged;

	private int _profilesQueuedBeforeWorld;

	private string _lastCharacterTableSignature;

	private const int PrefabLoadTimeoutMs = 120000;

	private const int MaxQueuedProfiles = 256;

	public IFikaGame LocalGameInstance { get; internal set; }

	public string ServerId { get; internal set; }

	public FikaPlayer MyPlayer { get; internal set; }

	public bool ShouldSync { get; set; }

	public System.Collections.Generic.Dictionary<int, FikaPlayer> Players { get; internal set; }

	public System.Collections.Generic.List<FikaPlayer> HumanPlayers { get; internal set; }

	public int AmountOfHumans => HumanPlayers.Count;

	public System.Collections.Generic.List<int> ExtractedPlayers { get; internal set; }

	public EQuitState QuitState
	{
		get
		{
			if (LocalGameInstance == null || MyPlayer == null)
			{
				return EQuitState.None;
			}
			if (!MyPlayer.HealthController.IsAlive)
			{
				return EQuitState.Dead;
			}
			if (LocalGameInstance.ExtractedPlayers.Contains(MyPlayer.NetId))
			{
				return EQuitState.Extracted;
			}
			return EQuitState.None;
		}
	}

	public CoopHandler()
		: this(ClassInjector.DerivedConstructorPointer<CoopHandler>())
	{
		ClassInjector.DerivedConstructorBody(this);
	}

	public static bool TryGetCoopHandler(out CoopHandler coopHandler)
	{
		coopHandler = null;
		IFikaNetworkManager instance = FikaSingleton<IFikaNetworkManager>.Instance;
		if (instance != null)
		{
			coopHandler = instance.CoopHandler;
			return true;
		}
		return false;
	}

	public static string GetServerId()
	{
		IFikaNetworkManager instance = FikaSingleton<IFikaNetworkManager>.Instance;
		if (instance != null && instance.CoopHandler != null)
		{
			return instance.CoopHandler.ServerId;
		}
		return FikaBackendUtils.GroupId;
	}

	public void CleanUpForTransit()
	{
		System.Collections.Generic.List<ObservedPlayer> list = FikaSingleton<IFikaNetworkManager>.Instance?.ObservedPlayers;
		if ((list?.Count ?? 0) > 0)
		{
			list.Clear();
		}
		ShouldSync = false;
		Players.Clear();
		HumanPlayers.Clear();
		ExtractedPlayers.Clear();
		_queuedPlayers.Clear();
		_pendingPlayerStates.Clear();
		_spawnQueue.Clear();
		LocalGameInstance = null;
		_requestQuitGame = false;
		MyPlayer = null;
		_charSyncCounter = 0f;
		_ = _profilesQueuedBeforeWorld;
		_profilesQueuedBeforeWorld = 0;
		if (_isClient)
		{
			FikaClient instance = FikaSingleton<FikaClient>.Instance;
			if (instance != null)
			{
				instance.FikaClientWorld = null;
				instance.MyPlayer = null;
			}
		}
	}

	public bool AreAllHumanPlayersDead()
	{
		int num = 0;
		for (int i = 0; i < HumanPlayers.Count; i++)
		{
			FikaPlayer fikaPlayer = HumanPlayers[i];
			if (!fikaPlayer.IsYourPlayer && (!fikaPlayer.HealthController.IsAlive || fikaPlayer.Downed))
			{
				num++;
			}
		}
		return num >= AmountOfHumans - 1;
	}

	protected void Awake()
	{
		_logger = BepInEx.Logging.Logger.CreateLogSource("CoopHandler");
		_spawnQueue = new System.Collections.Generic.Queue<SpawnObject>(50);
		_queuedPlayers = new System.Collections.Generic.List<int>();
		_characterSyncIdentities.Clear();
		Players = new System.Collections.Generic.Dictionary<int, FikaPlayer>();
		HumanPlayers = new System.Collections.Generic.List<FikaPlayer>();
		ExtractedPlayers = new System.Collections.Generic.List<int>();
		ShouldSync = false;
		_charSyncCounter = 0f;
		_isClient = FikaBackendUtils.IsClient;
	}

	protected void Update()
	{
		UpdateMeasured();
	}

	private void UpdateMeasured()
	{
		if (LocalGameInstance == null)
		{
			return;
		}
		if (ShouldSync)
		{
			if (_spawnQueue.Count > 0)
			{
				SpawnObject spawn = _spawnQueue.Dequeue();
				ManualLogSource logger = _logger;
				BepInExInfoLogInterpolatedStringHandler bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(47, 3, out var isEnabled);
				if (isEnabled)
				{
					bepInExInfoLogInterpolatedStringHandler.AppendLiteral("Spawning queued player: netId=");
					bepInExInfoLogInterpolatedStringHandler.AppendFormatted(spawn.NetId);
					bepInExInfoLogInterpolatedStringHandler.AppendLiteral(", profile=");
					bepInExInfoLogInterpolatedStringHandler.AppendFormatted(spawn.Profile?.ProfileId);
					bepInExInfoLogInterpolatedStringHandler.AppendLiteral(", isAI=");
					bepInExInfoLogInterpolatedStringHandler.AppendFormatted(spawn.IsAI);
				}
				logger.LogInfo(bepInExInfoLogInterpolatedStringHandler);
				if (spawn.QueuedBeforeWorld)
				{
					spawn.QueuedBeforeWorld = false;
				}
				MainThreadDispatcher.RunAsync(() => SpawnPlayer(spawn).AsTask()).Forget();
			}
			if (!_isClient)
			{
				foreach (FikaPlayer humanPlayer in HumanPlayers)
				{
					ObservedPlayer observedPlayer = humanPlayer.TryCast<ObservedPlayer>();
					if ((object)observedPlayer != null && observedPlayer.Downed && !observedPlayer.HasDied && observedPlayer.CaptureRevivalState().BleedoutRemaining == 0f)
					{
						SyncHealthPacket syncHealthPacket = new SyncHealthPacket
						{
							SyncType = SyncHealthPacket.ESyncType.IsAlive
						};
						SyncHealthPacket.NetworkSyncHealthDataUnion data = syncHealthPacket.Data;
						SyncHealthPacket.SyncIsAlive isAlive = data.IsAlive;
						isAlive.IsAlive = false;
						isAlive.DamageType = EDamageType.Undefined;
						data.IsAlive = isAlive;
						syncHealthPacket.Data = data;
						observedPlayer.SetupCorpseSyncPacket(syncHealthPacket);
						observedPlayer.NetworkHealthController.IsAlive = true;
						observedPlayer.NetworkHealthController.HandleSyncPacket(syncHealthPacket);
					}
				}
				_charSyncCounter += Time.unscaledDeltaTime;
				float num = ((LocalGameInstance.GameController.GameInstance.Status == GameStatus.Started) ? 15f : 1f);
				if (_charSyncCounter > num)
				{
					_charSyncCounter = 0f;
					if (Players == null)
					{
						return;
					}
					SyncPlayersWithClients();
				}
			}
		}
		FikaFinalMissionDirector.Tick();
		ProcessQuitting();
	}

	public void RequestCharacterResync()
	{
		if (Players != null)
		{
			SyncPlayersWithClients();
		}
	}

	private void SyncPlayersWithClients()
	{
		System.Collections.Generic.List<int> list = new System.Collections.Generic.List<int>();
		foreach (int key in Players.Keys)
		{
			list.Add(key);
		}
		list.Sort();
		string text = string.Join(",", list);
		if (!string.Equals(text, _lastCharacterTableSignature, StringComparison.Ordinal))
		{
			_lastCharacterTableSignature = text;
			ManualLogSource logger = _logger;
			BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(136, 2, out var isEnabled);
			if (isEnabled)
			{
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral("[CharSync] host broadcasts its character table to every client: ");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(list.Count);
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral(" entr(ies) ");
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral("netIds=[");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(text);
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral("] (a client only ever receives what is in this table)");
			}
			logger.LogWarning(bepInExWarningLogInterpolatedStringHandler);
		}
		bool requiresConfirmation = FikaSingleton<FikaServer>.Instantiated &&
			FikaSingleton<FikaServer>.Instance.CharacterSyncConfirmationActive;
		ulong fingerprint = CharacterSyncFingerprint.ComputeFromCoopHandler(this, Players.Keys, out int missingIdentity);
		if (missingIdentity > 0)
		{
			FikaGlobals.LogWarning($"[CharSync] character table has {missingIdentity} entries without identity data; fingerprint includes a missing marker",
				"SyncPlayersWithClients");
		}
		FikaSingleton<IFikaNetworkManager>.Instance.SendGenericPacket(EGenericSubPacketType.CharacterSync,
			CharacterSyncPacket.FromValue(Players, requiresConfirmation, fingerprint), broadcast: true);
	}

	protected void OnDestroy()
	{
		_pendingPlayerStates.Clear();
		_characterSyncIdentities.Clear();
		Players.Clear();
		HumanPlayers.Clear();
	}

	public void ReInitInteractables()
	{
		Singleton<GameWorld>.Instance.World.RegisterNetworkInteractionObjects();
	}

	private void ProcessQuitting()
	{
		//IL_007e: Unknown result type (might be due to invalid IL or missing references)
		//IL_0083: Unknown result type (might be due to invalid IL or missing references)
		//IL_0017: Unknown result type (might be due to invalid IL or missing references)
		//IL_001c: Unknown result type (might be due to invalid IL or missing references)
		KeyboardShortcut value;
		if (!_isClient)
		{
			value = FikaPlugin.Instance.Settings.ForceKickKey.Value;
			if (value.IsDown())
			{
				int value2 = ForceKickAllPeers("hotkey");
				NotifyExtractBlocked($"已踢出 {value2} 个客机，现在可以按 F8 撤离", "force-kick");
				return;
			}
		}
		value = FikaPlugin.Instance.Settings.ExtractKey.Value;
		if (!value.IsDown())
		{
			return;
		}
		bool isEnabled;
		try
		{
			FikaPlayer myPlayer = MyPlayer;
			ManualLogSource logger = _logger;
			BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(71, 5, out isEnabled);
			if (isEnabled)
			{
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral("[ExtractKey] pressed: quitState=");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(QuitState);
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral(", requested=");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(_requestQuitGame);
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral(", ");
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral("client=");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(_isClient);
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral(", player=");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted((myPlayer == null) ? "null" : "ok");
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral(", ");
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral("health=");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted((myPlayer != null && myPlayer.ActiveHealthController != null) ? "ok" : "null");
			}
			logger.LogWarning(bepInExWarningLogInterpolatedStringHandler);
		}
		catch (Exception ex)
		{
			ManualLogSource logger2 = _logger;
			BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(34, 2, out isEnabled);
			if (isEnabled)
			{
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral("[ExtractKey] diagnostic failed: ");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(ex.GetType().Name);
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral(": ");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(ex.Message);
			}
			logger2.LogWarning(bepInExWarningLogInterpolatedStringHandler);
		}
		try
		{
			RequestQuit();
		}
		catch (Exception ex2)
		{
			ManualLogSource logger3 = _logger;
			BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(34, 2, out isEnabled);
			if (isEnabled)
			{
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral("[ExtractKey] RequestQuit threw: ");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(ex2.GetType().Name);
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral(": ");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(ex2.Message);
			}
			logger3.LogWarning(bepInExWarningLogInterpolatedStringHandler);
		}
	}

	public void RequestQuit()
	{
		if (FikaFinalMissionDirector.DeferStop)
		{
			return;
		}
		EQuitState quitState = QuitState;
		if (quitState == EQuitState.None || _requestQuitGame)
		{
			return;
		}
		if (quitState == EQuitState.Extracted && _isClient && FikaPlugin.Instance.Settings.AutoExtract.Value)
		{
			if (!_quitAfterExtractLogged)
			{
				_quitAfterExtractLogged = true;
				_logger.LogWarning("[ExtractKey] ignoring the extract key on this client: this player has already extracted and the client's raid is already ending; a second Stop would end the same raid twice");
			}
			return;
		}
		ConsoleScreen.Log("Attempting to extract!");
		_logger.LogInfo("Attempting to extract!");
		_requestQuitGame = true;
		IFikaGame localGameInstance = LocalGameInstance;
		string exitName = (MyPlayer.ActiveHealthController.IsAlive ? localGameInstance.ExitLocation : null);
		if (_isClient)
		{
			localGameInstance.Stop(MyPlayer.ProfileId, localGameInstance.ExitStatus, exitName);
			return;
		}
		FikaServer instance = FikaSingleton<FikaServer>.Instance;
		int connectedPeersCount = instance.NetServer.ConnectedPeersCount;
		if (localGameInstance.ExitStatus == ExitStatus.Transit && HumanPlayers.Count <= 1)
		{
			localGameInstance.Stop(MyPlayer.ProfileId, localGameInstance.ExitStatus, exitName);
			return;
		}
		if (((connectedPeersCount > 0 && instance.ConnectedPeersNotExtracted() != 0) ? 1 : 0) > (false ? 1 : 0))
		{
			NotifyExtractBlocked("F_Client_HostCannotExtract".Localized(), "仍有玩家在线");
			_requestQuitGame = false;
			return;
		}
		if (connectedPeersCount > 0)
		{
			_logger.LogWarning($"[ExtractKey] host is leaving although {connectedPeersCount} peer(s) are still connected: " + "every one of them has already extracted, so none of them needs this raid any more");
		}
		bool flag = instance.TimeSinceLastPeerDisconnected > DateTime.Now.AddSeconds(-5.0);
		if (instance.HasHadPeer & flag)
		{
			NotifyExtractBlocked("F_Client_Wait5Seconds".Localized(), "队友刚断线等 5 秒");
			_requestQuitGame = false;
		}
		else
		{
			localGameInstance.Stop(MyPlayer.ProfileId, localGameInstance.ExitStatus, exitName);
		}
	}

	public int ForceKickAllPeers(string reason)
	{
		int num = 0;
		bool isEnabled;
		try
		{
			FikaServer instance = FikaSingleton<FikaServer>.Instance;
			if (instance == null || instance.NetServer == null)
			{
				return 0;
			}
			BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler;
			foreach (NetPeer item in instance.NetServer)
			{
				if (item == null)
				{
					continue;
				}
				NetPeer netPeer = item;
				try
				{
					ManualLogSource logger = _logger;
					bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(51, 3, out isEnabled);
					if (isEnabled)
					{
						bepInExWarningLogInterpolatedStringHandler.AppendLiteral("[ForceKick] disconnecting peer ");
						bepInExWarningLogInterpolatedStringHandler.AppendFormatted(netPeer.Id);
						bepInExWarningLogInterpolatedStringHandler.AppendLiteral(" (silent ");
						bepInExWarningLogInterpolatedStringHandler.AppendFormatted(netPeer.TimeSinceLastPacket / 1000f, "0.0");
						bepInExWarningLogInterpolatedStringHandler.AppendLiteral("s, reason=");
						bepInExWarningLogInterpolatedStringHandler.AppendFormatted(reason);
						bepInExWarningLogInterpolatedStringHandler.AppendLiteral(")");
					}
					logger.LogWarning(bepInExWarningLogInterpolatedStringHandler);
					netPeer.Disconnect();
					num++;
				}
				catch (Exception ex)
				{
					ManualLogSource logger2 = _logger;
					bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(47, 3, out isEnabled);
					if (isEnabled)
					{
						bepInExWarningLogInterpolatedStringHandler.AppendLiteral("[ForceKick] peer ");
						bepInExWarningLogInterpolatedStringHandler.AppendFormatted(netPeer.Id);
						bepInExWarningLogInterpolatedStringHandler.AppendLiteral(" could not be disconnected: ");
						bepInExWarningLogInterpolatedStringHandler.AppendFormatted(ex.GetType().Name);
						bepInExWarningLogInterpolatedStringHandler.AppendLiteral(": ");
						bepInExWarningLogInterpolatedStringHandler.AppendFormatted(ex.Message);
					}
					logger2.LogWarning(bepInExWarningLogInterpolatedStringHandler);
				}
			}
			ManualLogSource logger3 = _logger;
			bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(69, 2, out isEnabled);
			if (isEnabled)
			{
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral("[ForceKick] ");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(num);
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral(" peer(s) disconnected (reason=");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(reason);
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral("); the host can extract now");
			}
			logger3.LogWarning(bepInExWarningLogInterpolatedStringHandler);
		}
		catch (Exception ex2)
		{
			ManualLogSource logger4 = _logger;
			BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(22, 2, out isEnabled);
			if (isEnabled)
			{
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral("[ForceKick] failed: ");
				bepInExErrorLogInterpolatedStringHandler.AppendFormatted(ex2.GetType().Name);
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral(": ");
				bepInExErrorLogInterpolatedStringHandler.AppendFormatted(ex2.Message);
			}
			logger4.LogError(bepInExErrorLogInterpolatedStringHandler);
		}
		return num;
	}

	private void NotifyExtractBlocked(string message, string reason)
	{
		try
		{
			NotificationManager.DisplayWarningNotification(message);
		}
		catch (Exception ex)
		{
			ManualLogSource logger = _logger;
			BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(27, 2, out var isEnabled);
			if (isEnabled)
			{
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral("[Exfil] 弹提示失败(已忽略) reason=");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(reason);
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral(" ");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(ex.Message);
			}
			logger.LogWarning(bepInExWarningLogInterpolatedStringHandler);
		}
	}

	private async ValueTask SpawnPlayer(SpawnObject spawnObject)
	{
		bool isEnabled;
		try
		{
			await SpawnPlayerCore(spawnObject);
			ManualLogSource logger = _logger;
			BepInExInfoLogInterpolatedStringHandler bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(39, 2, out isEnabled);
			if (isEnabled)
			{
				bepInExInfoLogInterpolatedStringHandler.AppendLiteral("Spawned queued player: netId=");
				bepInExInfoLogInterpolatedStringHandler.AppendFormatted(spawnObject.NetId);
				bepInExInfoLogInterpolatedStringHandler.AppendLiteral(", profile=");
				bepInExInfoLogInterpolatedStringHandler.AppendFormatted(spawnObject.Profile?.ProfileId);
			}
			logger.LogInfo(bepInExInfoLogInterpolatedStringHandler);
		}
		catch (Exception t)
		{
			ManualLogSource logger2 = _logger;
			BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(38, 2, out isEnabled);
			if (isEnabled)
			{
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral("Failed to spawn queued player netId=");
				bepInExErrorLogInterpolatedStringHandler.AppendFormatted(spawnObject.NetId);
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral(": ");
				bepInExErrorLogInterpolatedStringHandler.AppendFormatted(t);
			}
			logger2.LogError(bepInExErrorLogInterpolatedStringHandler);
			throw;
		}
		finally
		{
			if (_pendingPlayerStates.TryGetValue(spawnObject.NetId, out var value) && value == spawnObject)
			{
				_queuedPlayers.Remove(spawnObject.NetId);
				_pendingPlayerStates.Remove(spawnObject.NetId);
			}
		}
	}

	private void RegisterExistingPlayer(SpawnObject spawnObject, IPlayer player)
	{
		try
		{
			if (Players.ContainsKey(spawnObject.NetId))
			{
				FikaPlayer fikaPlayer = Players[spawnObject.NetId];
				if (fikaPlayer != null && fikaPlayer.ProfileId != spawnObject.Profile.ProfileId)
				{
					ManualLogSource logger = _logger;
					BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(89, 3, out var isEnabled);
					if (isEnabled)
					{
						bepInExErrorLogInterpolatedStringHandler.AppendLiteral("[CharSync] netId=");
						bepInExErrorLogInterpolatedStringHandler.AppendFormatted(spawnObject.NetId);
						bepInExErrorLogInterpolatedStringHandler.AppendLiteral(" is already taken by ");
						bepInExErrorLogInterpolatedStringHandler.AppendFormatted(fikaPlayer.ProfileId);
						bepInExErrorLogInterpolatedStringHandler.AppendLiteral(" on this ");
						bepInExErrorLogInterpolatedStringHandler.AppendLiteral("machine, so ");
						bepInExErrorLogInterpolatedStringHandler.AppendFormatted(spawnObject.Profile.ProfileId);
						bepInExErrorLogInterpolatedStringHandler.AppendLiteral(" cannot be registered under it");
					}
					logger.LogError(bepInExErrorLogInterpolatedStringHandler);
				}
			}
			else if (!(player is FikaPlayer fikaPlayer2))
			{
				_logger.LogWarning("[CharSync] the player of " + spawnObject.Profile.ProfileId + " exists in the world but is not a Fika player; it stays unregistered");
			}
			else
			{
				Players.Add(spawnObject.NetId, fikaPlayer2);
				if (!spawnObject.IsAI && !HumanPlayers.Contains(fikaPlayer2))
				{
					HumanPlayers.Add(fikaPlayer2);
				}
				_logger.LogWarning($"[CharSync] the player of netId={spawnObject.NetId} ({spawnObject.Profile.ProfileId}, isAI={spawnObject.IsAI}) was already in the world but had not been registered; registered it now so the " + "load barrier can count it");
			}
		}
		catch (Exception ex)
		{
			_logger.LogWarning($"[CharSync] registering the existing player of netId={spawnObject.NetId} failed: " + ex.Message);
		}
	}

	internal bool QueueSpawningPlayerState(CommonPlayerPacket packet)
	{
		if (!_pendingPlayerStates.TryGetValue(packet.NetId, out var value))
		{
			return false;
		}
		if (packet.SubPacket is DownedSyncPacket downedSyncPacket)
		{
			if (!value.DeathPending)
			{
				value.RevivalClock.Restore(downedSyncPacket.State);
			}
			return true;
		}
		if (packet.SubPacket is RevivingPlayerPacket revivingPlayerPacket)
		{
			if (!value.DeathPending)
			{
				value.RevivalClock.SetReviving(revivingPlayerPacket.Reviving, revivingPlayerPacket.Nickname, FikaPlugin.Instance.Settings.ReviveConfig.ReviveTime);
			}
			return true;
		}
		if (packet.SubPacket is RevivedPlayerPacket)
		{
			RevivalState revivalState = value.RevivalClock.Capture();
			if (!value.DeathPending && revivalState.Downed && revivalState.BleedoutRemaining != 0f)
			{
				value.RevivalClock.SetDowned(downed: false, 0f);
			}
			return true;
		}
		if (packet.SubPacket is HealthSyncPacket healthSyncPacket && healthSyncPacket.Packet.SyncType == SyncHealthPacket.ESyncType.IsAlive && !healthSyncPacket.Packet.Data.IsAlive.IsAlive)
		{
			value.DeathPending = true;
		}
		NetDataWriter netDataWriter = new NetDataWriter();
		packet.Serialize(netDataWriter);
		value.PendingPackets.Add(netDataWriter.CopyData());
		return true;
	}

	private async ValueTask SpawnPlayerCore(SpawnObject spawnObject)
	{
		GameWorld spawningWorld = Singleton<GameWorld>.Instance;
		IFikaGame spawningGame = LocalGameInstance;
		if (spawnObject.Profile == null)
		{
			_logger.LogError("SpawnPlayer: Profile was null!");
			_queuedPlayers.Remove(spawnObject.NetId);
			return;
		}
		foreach (Player item in Singleton<GameWorld>.Instance.AllPlayersEverExisted)
		{
			if (((IPlayer)item).ProfileId == spawnObject.Profile.ProfileId)
			{
				RegisterExistingPlayer(spawnObject, item);
				return;
			}
		}
		Il2CppSystem.Collections.Generic.List<ResourceKey> allPrefabPaths = new Il2CppSystem.Collections.Generic.List<ResourceKey>();
		foreach (ResourceKey allPrefabPath in spawnObject.Profile.GetAllPrefabPaths(!spawnObject.IsAI))
		{
			allPrefabPaths.Add(allPrefabPath);
		}
		bool isEnabled;
		if (allPrefabPaths.Count == 0)
		{
			ManualLogSource logger = _logger;
			BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(37, 1, out isEnabled);
			if (isEnabled)
			{
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral("SpawnPlayer::");
				bepInExErrorLogInterpolatedStringHandler.AppendFormatted(spawnObject.Profile.Info.Nickname);
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral("::PrefabPaths are empty!");
			}
			logger.LogError(bepInExErrorLogInterpolatedStringHandler);
			return;
		}
		await JobScheduler.Yield().AsManaged();
		IFikaGame instance = FikaSingleton<IFikaGame>.Instance;
		bool flag = instance != null && instance.GameController?.RaidStarted == true;
		ObjectsFactory.AssemblyType assemblyType = (flag ? ObjectsFactory.AssemblyType.Online : ObjectsFactory.AssemblyType.Local);
		YieldDelegate yield = (flag ? JobYieldPriority.General : FikaPlugin.Instance.Settings.LoadPriority.Value.ToLoadPriorty());
		ManualLogSource logger2 = _logger;
		BepInExInfoLogInterpolatedStringHandler bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(60, 3, out isEnabled);
		if (isEnabled)
		{
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral("SpawnPlayerCore:: loading ");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(allPrefabPaths.Count);
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral(" prefabs for netId=");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(spawnObject.NetId);
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral(" ");
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral("(raidStarted=");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(flag);
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral(")");
		}
		logger2.LogInfo(bepInExInfoLogInterpolatedStringHandler);
		try
		{
			Task loadTask = Singleton<ObjectsFactory>.Instance.LoadBundlesAndCreatePools(ObjectsFactory.PoolsCategory.Raid, assemblyType, allPrefabPaths, yield, null, new CancellationToken()).AsManaged();
			if (await Task.WhenAny(loadTask, Task.Delay(120000)) == loadTask)
			{
				await loadTask;
			}
			else
			{
				ManualLogSource logger3 = _logger;
				BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(108, 2, out isEnabled);
				if (isEnabled)
				{
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("SpawnPlayerCore:: the prefab load for netId=");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(spawnObject.NetId);
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral(" did not ");
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("finish within ");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(120000);
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral(" ms, continuing with the resident prefabs");
				}
				logger3.LogWarning(bepInExWarningLogInterpolatedStringHandler);
			}
			ManualLogSource logger4 = _logger;
			bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(42, 1, out isEnabled);
			if (isEnabled)
			{
				bepInExInfoLogInterpolatedStringHandler.AppendLiteral("SpawnPlayerCore:: prefabs ready for netId=");
				bepInExInfoLogInterpolatedStringHandler.AppendFormatted(spawnObject.NetId);
			}
			logger4.LogInfo(bepInExInfoLogInterpolatedStringHandler);
		}
		catch (OperationCanceledException)
		{
			ManualLogSource logger5 = _logger;
			BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(29, 1, out isEnabled);
			if (isEnabled)
			{
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral("SpawnPlayer::");
				bepInExErrorLogInterpolatedStringHandler.AppendFormatted(spawnObject.Profile.Info.Nickname);
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral("::Load Cancelled");
			}
			logger5.LogError(bepInExErrorLogInterpolatedStringHandler);
			return;
		}
		catch (Exception t)
		{
			ManualLogSource logger6 = _logger;
			BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(28, 2, out isEnabled);
			if (isEnabled)
			{
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral("SpawnPlayer::");
				bepInExErrorLogInterpolatedStringHandler.AppendFormatted(spawnObject.Profile.Info.Nickname);
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral("::Load Failed: ");
				bepInExErrorLogInterpolatedStringHandler.AppendFormatted(t);
			}
			logger6.LogError(bepInExErrorLogInterpolatedStringHandler);
			return;
		}
		await JobScheduler.Yield().AsManaged();
		if (spawningWorld == null || Singleton<GameWorld>.Instance?.Pointer != spawningWorld.Pointer || LocalGameInstance != spawningGame)
		{
			return;
		}
		ManualLogSource logger7 = _logger;
		bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(57, 1, out isEnabled);
		if (isEnabled)
		{
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral("SpawnPlayerCore:: creating the observed player for netId=");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(spawnObject.NetId);
		}
		logger7.LogInfo(bepInExInfoLogInterpolatedStringHandler);
		ObservedPlayer observedPlayer = await SpawnObservedPlayer(spawnObject);
		ManualLogSource logger8 = _logger;
		bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(48, 2, out isEnabled);
		if (isEnabled)
		{
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral("SpawnPlayerCore:: observed player for netId=");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(spawnObject.NetId);
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral(" is ");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted((observedPlayer == null) ? "null" : "ready");
		}
		logger8.LogInfo(bepInExInfoLogInterpolatedStringHandler);
		if (observedPlayer == null)
		{
			return;
		}
		RevivalState state = spawnObject.RevivalClock.Capture();
		if (state.Downed)
		{
			observedPlayer.ToggleDowned(downed: true);
			if (state.RevivePauseRemaining > 0f)
			{
				observedPlayer.ToggleRevive(reviving: true, state.ReviverNickname);
			}
		}
		else if (!state.IsAlive)
		{
			observedPlayer.OnDead(EDamageType.Undefined);
			observedPlayer.NetworkHealthController.IsAlive = false;
		}
		observedPlayer.RevivalClock.Restore(state);
		for (int i = 0; i < spawnObject.PendingPackets.Count; i++)
		{
			CommonPlayerPacket commonPlayerPacket = new CommonPlayerPacket();
			try
			{
				commonPlayerPacket.Deserialize(new NetDataReader(spawnObject.PendingPackets[i]));
				commonPlayerPacket.Execute(observedPlayer);
			}
			finally
			{
				commonPlayerPacket.Clear();
			}
		}
		spawnObject.PendingPackets.Clear();
		if (FikaBackendUtils.IsServer)
		{
			if (LocalGameInstance != null)
			{
				BotsController botsController = (FikaSingleton<IFikaGame>.Instance.GameController as HostGameController)?.BotsController;
				if (botsController != null)
				{
					this.StartCoroutine(AddClientToBotEnemies(botsController, observedPlayer), "SpawnPlayerCore");
				}
				else
				{
					_logger.LogError("botController was null when trying to add player to enemies!");
				}
			}
			else
			{
				_logger.LogError("LocalGameInstance was null when trying to add player to enemies!");
			}
		}
		_queuedPlayers.Remove(spawnObject.NetId);
	}

	public void QueueProfile(Profile profile, byte[] healthByteArray, Vector3 position, int netId, bool isAlive, bool isAI, MongoID firstId, ushort firstOperationId, bool isZombie, MongoID? itemId, EHandsControllerType controllerType = EHandsControllerType.None, RevivalState? revivalState = null, bool isStationary = false)
	{
		GameWorld instance = Singleton<GameWorld>.Instance;
		bool isEnabled;
		if (instance != null)
		{
			foreach (Player item in instance.AllPlayersEverExisted)
			{
				if (((IPlayer)item).ProfileId == profile.ProfileId)
				{
					ManualLogSource logger = _logger;
					BepInExInfoLogInterpolatedStringHandler bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(72, 2, out isEnabled);
					if (isEnabled)
					{
						bepInExInfoLogInterpolatedStringHandler.AppendLiteral("QueueProfile::Skipped ");
						bepInExInfoLogInterpolatedStringHandler.AppendFormatted(profile.ProfileId);
						bepInExInfoLogInterpolatedStringHandler.AppendLiteral(" (netId ");
						bepInExInfoLogInterpolatedStringHandler.AppendFormatted(netId);
						bepInExInfoLogInterpolatedStringHandler.AppendLiteral("), the profile already exists in the world");
					}
					logger.LogInfo(bepInExInfoLogInterpolatedStringHandler);
					return;
				}
			}
		}
		else
		{
			_profilesQueuedBeforeWorld++;
		}
		if (_queuedPlayers.Contains(netId) && !Players.ContainsKey(netId))
		{
			if (_pendingPlayerStates.ContainsKey(netId))
			{
				ManualLogSource logger2 = _logger;
				BepInExInfoLogInterpolatedStringHandler bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(55, 2, out isEnabled);
				if (isEnabled)
				{
					bepInExInfoLogInterpolatedStringHandler.AppendLiteral("QueueProfile::Skipped netId ");
					bepInExInfoLogInterpolatedStringHandler.AppendFormatted(netId);
					bepInExInfoLogInterpolatedStringHandler.AppendLiteral(" for ");
					bepInExInfoLogInterpolatedStringHandler.AppendFormatted(profile.ProfileId);
					bepInExInfoLogInterpolatedStringHandler.AppendLiteral(", it is already queued");
				}
				logger2.LogInfo(bepInExInfoLogInterpolatedStringHandler);
				return;
			}
			_queuedPlayers.Remove(netId);
			LoadSync.Warn("CoopHandler.QueueProfile", "netId " + netId + " was marked as queued without a pending spawn (" + profile.ProfileId + "): the stale mark is cleared and the profile is queued again");
		}
		if (_spawnQueue.Count >= 256)
		{
			_queuedPlayers.Remove(netId);
			LoadSync.Warn("CoopHandler.QueueProfile", "the spawn queue is full (" + 256 + "): netId=" + netId + ", profile=" + profile.ProfileId + " is dropped and un-queued so the host's character list can re-request it");
			return;
		}
		if (!_queuedPlayers.Contains(netId))
		{
			_queuedPlayers.Add(netId);
		}
		SpawnObject spawnObject = new SpawnObject(profile, position, isAlive, isAI, netId, firstId, firstOperationId, isZombie);
		spawnObject.QueuedBeforeWorld = instance == null;
		spawnObject.QueuedAt = Time.realtimeSinceStartup;
		spawnObject.RevivalClock.Restore(revivalState ?? new RevivalState
		{
			IsAlive = isAlive,
			BleedoutRemaining = -1f
		});
		spawnObject.IsStationary = isStationary;
		_pendingPlayerStates[netId] = spawnObject;
		if (controllerType != EHandsControllerType.None)
		{
			spawnObject.ControllerType = controllerType;
			if ((object)itemId != null)
			{
				spawnObject.ItemId = itemId;
			}
		}
		if (healthByteArray != null)
		{
			spawnObject.HealthBytes = healthByteArray;
		}
		_spawnQueue.Enqueue(spawnObject);
	}

	private async ValueTask<ObservedPlayer> SpawnObservedPlayer(SpawnObject spawnObject)
	{
		bool isAi = spawnObject.IsAI;
		Profile profile = spawnObject.Profile;
		Vector3 position = spawnObject.Position;
		int netId = spawnObject.NetId;
		MongoID currentId = spawnObject.CurrentId;
		ushort firstOperationId = spawnObject.FirstOperationId;
		byte[] healthBytes = spawnObject.HealthBytes;
		bool isZombie = spawnObject.IsZombie;
		if (!isAi && (spawnObject.HealthBytes == null || spawnObject.HealthBytes.Length == 0))
		{
			healthBytes = profile.Health.SerializeHealthInfo();
		}
		GameWorld instance = Singleton<GameWorld>.Instance;
		if (isAi)
		{
			position = new Vector3(0f, -5000f, 0f);
		}
		profile.SetSpawnedInSession((profile.Info.Side == EPlayerSide.Savage || FikaPlugin.Instance.Settings.PMCFoundInRaid) & isAi);
		if (profile.Info.Side != EPlayerSide.Savage)
		{
			Item containedItem = profile.Inventory.Equipment.GetSlot(EquipmentSlot.Backpack).ContainedItem;
			if (containedItem != null)
			{
				foreach (Item allItem in containedItem.GetAllItems())
				{
					if (allItem != containedItem)
					{
						allItem.SpawnedInSession = true;
					}
				}
			}
			Item containedItem2 = profile.Inventory.Equipment.GetSlot(EquipmentSlot.ArmBand).ContainedItem;
			if (containedItem2 != null)
			{
				containedItem2.SpawnedInSession = false;
			}
			Item containedItem3 = profile.Inventory.Equipment.GetSlot(EquipmentSlot.Scabbard).ContainedItem;
			if (containedItem3 != null)
			{
				containedItem3.SpawnedInSession = false;
			}
		}
		ObservedPlayer observedPlayer = await ObservedPlayer.CreateObservedPlayer(instance, netId, position, Quaternion.identity, "Player", isAi ? "Bot_" : ("Player_" + profile.Nickname + "_"), EPointOfView.ThirdPerson, profile, healthBytes, isAi, EUpdateQueue.Update, Player.EUpdateMode.Manual, Player.EUpdateMode.Auto, AppEnvironment.Config.CharacterController.ObservedPlayerMode, FikaGlobals.GetOtherPlayerSensitivity, FikaGlobals.GetOtherPlayerSensitivity, ObservedViewFilter.Default, currentId, firstOperationId, isZombie);
		if (observedPlayer == null)
		{
			return null;
		}
		FikaSingleton<IFikaNetworkManager>.Instance.ObservedPlayers.Add(observedPlayer);
		bool isEnabled;
		if (!Players.ContainsKey(netId))
		{
			Players.Add(netId, observedPlayer);
		}
		else
		{
			ManualLogSource logger = _logger;
			BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(59, 1, out isEnabled);
			if (isEnabled)
			{
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral("Trying to add ");
				bepInExErrorLogInterpolatedStringHandler.AppendFormatted(observedPlayer.Profile.Nickname);
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral(" to list of players but it was already there!");
			}
			logger.LogError(bepInExErrorLogInterpolatedStringHandler);
		}
		if (!isAi)
		{
			HumanPlayers.Add(observedPlayer);
		}
		foreach (FikaPlayer value in Players.Values)
		{
			if (!(value.TryCast<ObservedPlayer>() == null))
			{
				Collider collider = observedPlayer.GetCharacterControllerCommon().GetCollider();
				Collider collider2 = value.GetCharacterControllerCommon().GetCollider();
				if (collider != null && collider2 != null)
				{
					PhysicsExtensions.IgnoreCollision(collider, collider2);
				}
			}
		}
		observedPlayer.InitObservedPlayer();
		EHandsControllerType controllerType = spawnObject.ControllerType;
		MongoID itemId = spawnObject.ItemId;
		bool isStationary = spawnObject.IsStationary;
		if (controllerType != EHandsControllerType.None)
		{
			if (controllerType != EHandsControllerType.Empty && ((object)itemId == null || itemId.Equals(new MongoID())))
			{
				ManualLogSource logger2 = _logger;
				BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(88, 1, out isEnabled);
				if (isEnabled)
				{
					bepInExErrorLogInterpolatedStringHandler.AppendLiteral("CreateLocalPlayer: ControllerType was not Empty but itemId was default! ControllerType: ");
					bepInExErrorLogInterpolatedStringHandler.AppendFormatted(controllerType);
				}
				logger2.LogError(bepInExErrorLogInterpolatedStringHandler);
			}
			else
			{
				observedPlayer.SpawnHandsController(controllerType, itemId, isStationary);
			}
		}
		return observedPlayer;
	}

	private IEnumerator AddClientToBotEnemies(BotsController botController, LocalPlayer playerToAdd)
	{
		IFikaGame coopGame = LocalGameInstance;
		ManualLogSource logger = _logger;
		BepInExInfoLogInterpolatedStringHandler bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(23, 1, out var isEnabled);
		if (isEnabled)
		{
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral("AddClientToBotEnemies: ");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(playerToAdd.Profile.GetCorrectedNickname());
		}
		logger.LogInfo(bepInExInfoLogInterpolatedStringHandler);
		while (coopGame.GameController.GameInstance.Status != GameStatus.Running && !botController.IsEnable)
		{
			yield return null;
		}
		while (botController.BotSpawner == null)
		{
			yield return null;
		}
		botController.AddActivePLayer(playerToAdd);
		bool flag = false;
		for (int i = 0; i < botController.BotSpawner.PlayersCount; i++)
		{
			if (botController.BotSpawner.GetPlayer(i) == playerToAdd)
			{
				flag = true;
				break;
			}
		}
		if (!flag)
		{
			ManualLogSource logger2 = _logger;
			BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(33, 1, out isEnabled);
			if (isEnabled)
			{
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral("Failed to add ");
				bepInExErrorLogInterpolatedStringHandler.AppendFormatted(playerToAdd.Profile.GetCorrectedNickname());
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral(" to the enemy list.");
			}
			logger2.LogError(bepInExErrorLogInterpolatedStringHandler);
		}
	}

	public void CheckIds(System.Collections.Generic.List<int> playerIds, System.Collections.Generic.List<int> missingIds)
	{
		foreach (int playerId in playerIds)
		{
			if (!_queuedPlayers.Contains(playerId) && !Players.ContainsKey(playerId))
			{
				missingIds.Add(playerId);
			}
		}
	}

	/// <summary>
	/// 角色同步确认用的身份字段：netId 对应的 ProfileId、ControllerId、FirstOperationId。
	/// 已登记的玩家优先；尚未生成但已入队的角色回退到 pending 状态。
	/// </summary>
	internal bool TryGetCharacterSyncIdentity(int netId, out string profileId, out MongoID controllerId,
		out ushort firstOperationId)
	{
		if (_characterSyncIdentities.TryGetValue(netId, out CharacterSyncIdentity recorded) &&
			recorded != null)
		{
			profileId = recorded.ProfileId;
			controllerId = recorded.ControllerId;
			firstOperationId = recorded.FirstOperationId;
			return true;
		}

		if (Players != null && Players.TryGetValue(netId, out FikaPlayer player) && player != null)
		{
			Profile profile = player.Profile;
			InventoryController inventory = player.InventoryController;
			if (profile != null && inventory != null)
			{
				RecordCharacterSyncIdentity(netId, profile, inventory.CurrentId, inventory.NextOperationId);
				profileId = profile.ProfileId;
				controllerId = inventory.CurrentId;
				firstOperationId = inventory.NextOperationId;
				return true;
			}
		}

		if (_pendingPlayerStates.TryGetValue(netId, out SpawnObject pending) && pending?.Profile != null)
		{
			RecordCharacterSyncIdentity(netId, pending.Profile, pending.CurrentId, pending.FirstOperationId);
			profileId = pending.Profile.ProfileId;
			controllerId = pending.CurrentId;
			firstOperationId = pending.FirstOperationId;
			return true;
		}

		profileId = null;
		controllerId = default;
		firstOperationId = 0;
		return false;
	}

	/// <summary>
	/// 记录角色第一次交接时的身份字段。后续库存操作会推进 NextOperationId，
	/// 但确认包应验证的始终是这次交接的身份，而不是运行中的当前值。
	/// </summary>
	internal void RecordCharacterSyncIdentity(int netId, Profile profile, MongoID controllerId,
		ushort firstOperationId)
	{
		if (netId == 0 || profile == null || _characterSyncIdentities.ContainsKey(netId))
		{
			return;
		}
		_characterSyncIdentities.Add(netId, new CharacterSyncIdentity
		{
			ProfileId = profile.ProfileId,
			ControllerId = controllerId,
			FirstOperationId = firstOperationId
		});
	}
}
