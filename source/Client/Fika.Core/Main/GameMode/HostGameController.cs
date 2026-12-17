using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using BepInEx.Core.Logging.Interpolation;
using BepInEx.Logging;
using BitPacking;
using Comfort.Common;
using CommonAssets.Scripts.Game;
using CommonAssets.Scripts.Game.LabyrinthEvent;
using EFT;
using EFT.Bots;
using EFT.Communications;
using EFT.Game.Spawning;
using EFT.Interactive;
using EFT.Interactive.SecretExfiltrations;
using EFT.InventoryLogic;
using EFT.UI;
using EFT.UI.Screens;
using EFT.Weather;
using Fika.Core.Main.BaseClasses;
using Fika.Core.Main.ClientClasses;
using Fika.Core.Main.Components;
using Fika.Core.Main.FreeCamera;
using Fika.Core.Main.HostClasses;
using Fika.Core.Main.ObservedClasses;
using Fika.Core.Main.Players;
using Fika.Core.Main.Utils;
using Fika.Core.Networking;
using Fika.Core.Networking.Http;
using Fika.Core.Networking.LiteNetLib;
using Fika.Core.Networking.LiteNetLib.Utils;
using Fika.Core.Networking.Models;
using Fika.Core.Networking.Packets.Backend;
using Fika.Core.Networking.Packets.Communication;
using Fika.Core.Networking.Packets.Generic;
using Fika.Core.Networking.Packets.Generic.SubPackets;
using Fika.Core.Networking.Packets.World;
using Fika.Core.UI.Models;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppSystem;
using Il2CppSystem.Collections.Generic;
using Il2CppSystem.Threading.Tasks;
using JsonType;
using UnityEngine;

namespace Fika.Core.Main.GameMode;

public class HostGameController : BaseGameController
{
	private readonly HostBotGameBridge _nativeBotGame;

	protected readonly BotStateManager _botStateManager;

	protected readonly NonWavesSpawnScenario _nonWavesSpawnScenario;

	protected readonly BotsController _botsController;

	protected readonly WavesSpawnScenario _wavesSpawnScenario;

	protected readonly BossSpawnScenario _bossSpawnScenario;

	protected readonly System.Collections.Generic.Dictionary<int, System.Collections.Generic.HashSet<NetPeer>> _botQueue = new System.Collections.Generic.Dictionary<int, System.Collections.Generic.HashSet<NetPeer>>();

	private readonly object _botQueueGate = new object();

	private readonly System.Collections.Generic.Dictionary<WildSpawnType, int> _bossRolesCreated = new System.Collections.Generic.Dictionary<WildSpawnType, int>();

	private readonly System.Collections.Generic.Dictionary<WildSpawnType, int> _botRolesCreated = new System.Collections.Generic.Dictionary<WildSpawnType, int>();

	private bool _ambientScavLogged;

	protected readonly FikaServer _server;

	protected GameDateTime _gameDateTime;

	private readonly float _botTimeout = 120f;

	private readonly float _botTimeoutDelay = 0.25f;

	private readonly NetDataWriter _writer = new NetDataWriter();

	private readonly System.Collections.Generic.HashSet<int> _gateReleasedPeers = new System.Collections.Generic.HashSet<int>();

	private readonly NativeActionEvent _nativeUpdateByUnity = new NativeActionEvent();

	private System.Threading.Tasks.Task _botCreateTail = System.Threading.Tasks.Task.CompletedTask;

	private const int BossWaveActivationSpacingMilliseconds = 50;

	private const int FallbackAmbientBotCap = 18;

	internal static bool EnableAmbientBotCapFallback = false;

	internal static bool MirrorOfflineSpawnFlags = true;

	internal static bool CollapseBossWavesPerTrigger = false;

	private static readonly System.Collections.Generic.Dictionary<string, int> BotMaxBaselines = new System.Collections.Generic.Dictionary<string, int>(System.StringComparer.Ordinal);

	public byte[] LootData { get; set; }

	public GameStatus Status => _abstractGame.Status;

	public GameDateTime GameDateTime
	{
		get
		{
			return _gameDateTime;
		}
		set
		{
			_gameDateTime = value;
		}
	}

	public BotsController BotsController => _botsController;

	public IWeatherCurve WeatherCurve => WeatherController.Instance.WeatherCurve;

	public BossSpawnScenario BossSpawnScenario => _bossSpawnScenario;

	public System.Action Update => InvokeUpdate;

	public HostGameController(IFikaGame game, EUpdateQueue updateQueue, GameWorld gameWorld, IEftSession session, LocationSettings.Location location, WavesSettings wavesSettings, GameDateTime gameDateTime)
		: base(game, updateQueue, gameWorld, session)
	{
		_nativeBotGame = new HostBotGameBridge(this);
		_botsController = new BotsController();
		_botStateManager = BotStateManager.Create(_abstractGame, FikaSingleton<FikaServer>.Instance, this);
		_gameDateTime = gameDateTime;
		PrepareLocationForOfflineRaid(location, wavesSettings);
		if (!(game is AbstractGame abstractGame))
		{
			throw new System.NullReferenceException("Missing AbstractGame");
		}
		_nonWavesSpawnScenario = NonWavesSpawnScenario.Create(abstractGame, location, _botsController);
		_nonWavesSpawnScenario.ImplementWaveSettings(wavesSettings);
		Il2CppReferenceArray<WildSpawnWave> waves = LocalGame.ModifySettings(wavesSettings, location.waves);
		_wavesSpawnScenario = WavesSpawnScenario.Create(abstractGame.gameObject, waves, (System.Func<SpawnWave, Il2CppSystem.Threading.Tasks.Task>)((SpawnWave wave) => _botsController.ActivateBotsByWave(wave)), location);
		Il2CppReferenceArray<BossLocationSpawn> waves2 = LocalGame.ModifyBossWaveSettings(ELocalMode.PVE_OFFLINE, wavesSettings, location.BossLocationSpawn);
		waves2 = ApplyBossWaveCollapse(waves2);
		bool flag = location.Id != null && location.Id.StartsWith("laboratory", System.StringComparison.OrdinalIgnoreCase);
		if ((wavesSettings.BotAmount == EBotAmount.Horde) | flag)
		{
			float countScale = (flag ? ResolvePmcCountScale(wavesSettings.BotAmount) : 1f);
			waves2 = BoostPmcWaves(waves2, flag ? "laboratory" : "horde", countScale);
		}
		System.Action<BossLocationSpawn> action;
		try
		{
			action = OnBossWaveActivated;
		}
		catch (System.Exception t)
		{
			ManualLogSource logger = Logger;
			BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(84, 1, out var isEnabled);
			if (isEnabled)
			{
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral("[BossSpawn] Could not bridge the boss spawn action, activations will not be logged: ");
				bepInExErrorLogInterpolatedStringHandler.AppendFormatted(t);
			}
			logger.LogError(bepInExErrorLogInterpolatedStringHandler);
			action = _botsController.ActivateBotsByWave;
		}
		_bossSpawnScenario = BossSpawnScenario.Create(waves2, action);
		LogBossWaves("received", waves2);
		_server = FikaSingleton<FikaServer>.Instance;
	}

	public void add_UpdateByUnity(System.Action handler)
	{
		_nativeUpdateByUnity.Add(handler);
	}

	public void remove_UpdateByUnity(System.Action handler)
	{
		_nativeUpdateByUnity.Remove(handler);
	}

	public void add_UpdateByUnity(Il2CppSystem.Action handler)
	{
		_nativeUpdateByUnity.Add(handler);
	}

	public void remove_UpdateByUnity(Il2CppSystem.Action handler)
	{
		_nativeUpdateByUnity.Remove(handler);
	}

	private void InvokeUpdate()
	{
		_nativeUpdateByUnity.Invoke();
	}

	public override System.Threading.Tasks.Task ReceiveSpawnPoint(Profile profile)
	{
		throw new System.NotImplementedException("Should not be called as a host");
	}

	public Il2CppSystem.Threading.Tasks.Task BotDespawn(BotOwner bot)
	{
		Player getPlayer = bot.GetPlayer;
		_botsController.BotDied(bot);
		_botsController.DestroyInfo(getPlayer);
		FikaPoolRelease.ReturnToPool(bot.gameObject, "host-bot-teardown");
		return NativeTask.FromManaged(System.Threading.Tasks.Task.CompletedTask);
	}

	public override IEnumerator WaitForHostInit(int timeBeforeDeployLocal)
	{
		IFikaGame fikaGame = _fikaGame;
		if (!(fikaGame is AbstractGame abstractGame))
		{
			throw new System.NullReferenceException("AbstractGame was missing");
		}
		_server.HostReady = true;
		Il2CppSystem.DateTime value = DateTimeExtensions.UtcNow.AddSeconds(timeBeforeDeployLocal);
		GameTime = value.ToManaged();
		_server.GameStartTime = value.ToManaged();
		WaitForEndOfFrame endOfFrame = new WaitForEndOfFrame();
		float waitStarted = Time.realtimeSinceStartup;
		do
		{
			Il2CppSystem.Nullable<Il2CppSystem.TimeSpan> value2 = NativeNullable<Il2CppSystem.TimeSpan>.Read(abstractGame.GameTimer, "<SessionTime>k__BackingField");
			SessionTime = value2.ToManaged();
			if (!SessionTime.HasValue)
			{
				if (Time.realtimeSinceStartup - waitStarted >= 30f)
				{
					Logger.LogError("Host timer SessionTime did not become available before the initialization timeout.");
					_server.HostReady = false;
					throw new System.InvalidOperationException("Host timer SessionTime did not become available before the initialization timeout.");
				}
				yield return endOfFrame;
			}
		}
		while (!SessionTime.HasValue);
		System.DateTime? gameTime = GameTime;
		if (gameTime.HasValue)
		{
			System.DateTime valueOrDefault = gameTime.GetValueOrDefault();
			System.TimeSpan? sessionTime = SessionTime;
			if (sessionTime.HasValue)
			{
				System.TimeSpan valueOrDefault2 = sessionTime.GetValueOrDefault();
				InformationPacket packet = new InformationPacket
				{
					RaidStarted = RaidStarted,
					ReadyPlayers = _server.ReadyClients,
					HostReady = _server.HostReady,
					GameTime = valueOrDefault,
					SessionTime = valueOrDefault2,
					GameDateTime = GameDateTime
				};
				_server.SendData(ref packet, DeliveryMethod.ReliableOrdered);
			}
		}
	}

	private async System.Threading.Tasks.Task<LocalPlayer> CreateBot(GameWorld gameWorld, Profile profile, Vector3 position)
	{
		System.Threading.Tasks.Task botCreateTail = _botCreateTail;
		System.Threading.Tasks.TaskCompletionSource<bool> gate = new System.Threading.Tasks.TaskCompletionSource<bool>(System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
		_botCreateTail = gate.Task;
		await botCreateTail;
		try
		{
			return await CreateBotCore(gameWorld, profile, position);
		}
		finally
		{
			gate.SetResult(result: true);
		}
	}

	private async System.Threading.Tasks.Task<LocalPlayer> CreateBotCore(GameWorld gameWorld, Profile profile, Vector3 position)
	{
		if (_coopHandler == null)
		{
			ManualLogSource logger = Logger;
			BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(22, 1, out var isEnabled);
			if (isEnabled)
			{
				bepInExErrorLogInterpolatedStringHandler.AppendFormatted("CreateBot");
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral(": CoopHandler was null");
			}
			logger.LogError(bepInExErrorLogInterpolatedStringHandler);
			return null;
		}
		if (Bots.ContainsKey(profile.Id))
		{
			return null;
		}
		int netId = _server.PopNetId();
		profile.SetSpawnedInSession(profile.Info.Side == EPlayerSide.Savage || FikaPlugin.Instance.Settings.PMCFoundInRaid);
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
		MongoID mongoId = MongoID.Generate();
		SendCharacterPacket sendCharacterPacket = SendCharacterPacket.FromValue(new PlayerInfoPacket
		{
			Profile = profile,
			ControllerId = mongoId,
			FirstOperationId = 0,
			IsZombie = profile.Info.Settings.UseSimpleAnimator
		}, isAlive: true, isAi: true, position, netId);
		_coopHandler?.RecordCharacterSyncIdentity(netId, profile, mongoId, 0);
		sendCharacterPacket.PlayerInfoPacket.HealthByteArray = profile.Health.SerializeHealthInfo();
		System.Collections.Generic.List<NetPeer> list = new System.Collections.Generic.List<NetPeer>();
		_server.NetServer.GetConnectedPeers(list);
		if (list.Count > 0)
		{
			lock (_botQueueGate)
			{
				_botQueue.Add(netId, new System.Collections.Generic.HashSet<NetPeer>(list));
			}
		}
		try
		{
			_server.SendGenericPacket(EGenericSubPacketType.SendCharacter, sendCharacterPacket, broadcast: true);
			if (list.Count > 0)
			{
				await WaitForPlayersToLoadBotProfile(netId);
			}
		}
		finally
		{
			lock (_botQueueGate)
			{
				_botQueue.Remove(netId);
			}
		}
		FikaBot fikaBot = await FikaBot.CreateBot(_gameWorld, netId, position, Quaternion.identity, "Player", "Bot_", EPointOfView.ThirdPerson, profile, aiControl: true, _updateQueue, Player.EUpdateMode.Auto, Player.EUpdateMode.Auto, AppEnvironment.Config.CharacterController.BotPlayerMode, FikaGlobals.GetOtherPlayerSensitivity, FikaGlobals.GetOtherPlayerSensitivity, ObservedViewFilter.Default, mongoId, 0);
		fikaBot.Location = Location.Id;
		Bots.Add(fikaBot.ProfileId, fikaBot);
		if (FikaPlugin.Instance.Settings.DisableBotMetabolism.Value)
		{
			fikaBot.HealthController.DisableMetabolism();
		}
		_coopHandler.Players.Add(fikaBot.NetId, fikaBot);
		LogBossBotCreation(profile);
		LogAmbientBotCreation(profile);
		if (profile.Info.Settings.Role != WildSpawnType.shooterBTR)
		{
			_botStateManager.AddBot(fikaBot);
		}
		SpawnAI subpacket = SpawnAI.FromValue(netId, position);
		_server.SendGenericPacket(EGenericSubPacketType.SpawnAI, subpacket);
		return fikaBot;
	}

	public void IncreaseLoadedPlayers(int netId, NetPeer peer)
	{
		lock (_botQueueGate)
		{
			if (_botQueue.TryGetValue(netId, out var value))
			{
				if (!value.Remove(peer))
				{
					ManualLogSource logger = Logger;
					BepInExDebugLogInterpolatedStringHandler bepInExDebugLogInterpolatedStringHandler = new BepInExDebugLogInterpolatedStringHandler(86, 1, out var isEnabled);
					if (isEnabled)
					{
						bepInExDebugLogInterpolatedStringHandler.AppendLiteral("IncreaseLoadedPlayers::Ignoring duplicate or unexpected acknowledgement for bot netId ");
						bepInExDebugLogInterpolatedStringHandler.AppendFormatted(netId);
					}
					logger.LogDebug(bepInExDebugLogInterpolatedStringHandler);
				}
				return;
			}
		}
		CoopHandler coopHandler = CoopHandler;
		bool isEnabled2;
		if ((object)coopHandler != null && coopHandler.Players.TryGetValue(netId, out var value2) && (object)value2 != null && value2.AIData?.IsAI == true)
		{
			ManualLogSource logger2 = Logger;
			BepInExDebugLogInterpolatedStringHandler bepInExDebugLogInterpolatedStringHandler = new BepInExDebugLogInterpolatedStringHandler(76, 1, out isEnabled2);
			if (isEnabled2)
			{
				bepInExDebugLogInterpolatedStringHandler.AppendLiteral("IncreaseLoadedPlayers::Ignoring late acknowledgement for existing bot netId ");
				bepInExDebugLogInterpolatedStringHandler.AppendFormatted(netId);
			}
			logger2.LogDebug(bepInExDebugLogInterpolatedStringHandler);
			return;
		}
		ManualLogSource logger3 = Logger;
		BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(45, 1, out isEnabled2);
		if (isEnabled2)
		{
			bepInExErrorLogInterpolatedStringHandler.AppendLiteral("IncreaseLoadedPlayers::Could not find netId ");
			bepInExErrorLogInterpolatedStringHandler.AppendFormatted(netId);
			bepInExErrorLogInterpolatedStringHandler.AppendLiteral("!");
		}
		logger3.LogError(bepInExErrorLogInterpolatedStringHandler);
	}

	private async System.Threading.Tasks.Task WaitForPlayersToLoadBotProfile(int netId)
	{
		float elapsedSeconds = 0f;
		try
		{
			bool isEnabled;
			while (true)
			{
				bool flag = false;
				lock (_botQueueGate)
				{
					if (_botQueue.TryGetValue(netId, out var value))
					{
						value.RemoveWhere((NetPeer peer) => peer.ConnectionState != ConnectionState.Connected);
						flag = value.Count > 0;
					}
				}
				if (!flag)
				{
					break;
				}
				if (elapsedSeconds >= _botTimeout)
				{
					ManualLogSource logger = Logger;
					BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(104, 1, out isEnabled);
					if (isEnabled)
					{
						bepInExWarningLogInterpolatedStringHandler.AppendLiteral("WaitForPlayersToLoadBotProfile::Took too long for every player to load the bot with id ");
						bepInExWarningLogInterpolatedStringHandler.AppendFormatted(netId);
						bepInExWarningLogInterpolatedStringHandler.AppendLiteral(", force spawning!");
					}
					logger.LogWarning(bepInExWarningLogInterpolatedStringHandler);
					return;
				}
				await System.Threading.Tasks.Task.Delay((int)(_botTimeoutDelay * 1000f));
				elapsedSeconds += _botTimeoutDelay;
			}
			if (elapsedSeconds > 30f)
			{
				ManualLogSource logger2 = Logger;
				BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(81, 2, out isEnabled);
				if (isEnabled)
				{
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("WaitForPlayersToLoadBotProfile::Bot [");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(netId);
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("] took an abnormal amount of time to load: ");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(elapsedSeconds, "F1");
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("s");
				}
				logger2.LogWarning(bepInExWarningLogInterpolatedStringHandler);
			}
		}
		finally
		{
			lock (_botQueueGate)
			{
				_botQueue.Remove(netId);
			}
		}
	}

	internal void DespawnBot(CoopHandler coopHandler, Player bot)
	{
		BotOwner botOwner = bot.AIData.BotOwner;
		_botsController.Bots.Remove(botOwner);
		bot.HealthController.remove_DiedEvent((System.Action<EDamageType>)botOwner.OnDied);
		BotDespawn(botOwner);
		if (botOwner != null)
		{
			botOwner.Dispose();
		}
		FikaPlayer fikaPlayer = bot.TryCast<FikaPlayer>();
		if (!(fikaPlayer == null))
		{
			coopHandler.Players.Remove(fikaPlayer.NetId);
			Bots.Remove(bot.ProfileId);
		}
	}

	public void SetupCustomWeather(TimeAndWeatherSettings timeAndWeather)
	{
		if (WeatherController.Instance != null)
		{
			Il2CppSystem.DateTime dateTime = DateTimeExtensions.StartOfDay();
			Il2CppSystem.DateTime dateTime2 = dateTime.AddDays(1.0);
			WeatherNode weatherNode = WeatherNode.CreateDefault();
			WeatherNode weatherNode2 = WeatherNode.CreateDefault();
			float cloudness = (weatherNode2.Cloudness = timeAndWeather.CloudinessType.ToValue());
			weatherNode.Cloudness = cloudness;
			cloudness = (weatherNode2.Rain = timeAndWeather.RainType.ToValue());
			weatherNode.Rain = cloudness;
			cloudness = (weatherNode2.Wind = timeAndWeather.WindType.ToValue());
			weatherNode.Wind = cloudness;
			cloudness = (weatherNode2.ScaterringFogDensity = timeAndWeather.FogType.ToValue());
			weatherNode.ScaterringFogDensity = cloudness;
			weatherNode.Time = dateTime.Ticks;
			weatherNode2.Time = dateTime2.Ticks;
			WeatherNode[] array = (WeatherClasses = new WeatherNode[2] { weatherNode, weatherNode2 });
			WeatherController.Instance.SetWeatherNodes(System.Array.ConvertAll(array, CloneNode));
		}
	}

	public override async System.Threading.Tasks.Task StartBotSystemsAndCountdown(BotControllerSettings controllerSettings, GameWorld gameWorld)
	{
		if (!FikaBackendUtils.IsHeadless)
		{
			LoadingScreenUI.Instance.UpdateAndBroadcast(80f);
		}
		if (!(Location.Id == "laboratory"))
		{
			await GenerateWeathers();
		}
		else
		{
			Logger.LogInfo("Location is 'Laboratory', skipping weather generation");
			Season = ESeason.Summer;
			FikaBackendUtils.CustomRaidSettings.UseCustomWeather = false;
		}
		_abstractGame.SetMatchmakerStatus("F_UI_FinishingRaidInit".Localized());
		gameWorld.RegisterRestrictableZones();
		gameWorld.RegisterBorderZones();
		await InitializeBotsSystem(Location, controllerSettings, gameWorld);
		await WaitForOtherPlayersToLoad();
		_abstractGame.SetMatchmakerStatus("F_UI_FinishingRaidInit".Localized());
		Logger.LogInfo("All players are loaded, continuing...");
		await StartBotsSystem(Location);
		if (!FikaBackendUtils.IsHeadless)
		{
			FikaSingleton<FreeCameraController>.Create(gameWorld.gameObject.AddComponent<FreeCameraController>());
		}
		await SetupRaidCode();
		if (!FikaBackendUtils.IsHeadless)
		{
			LoadingScreenUI.Instance.UpdateAndBroadcast(85f);
		}
		Singleton<GlobalConfiguration>.Instance.TimeBeforeDeployLocal = System.Math.Max(Singleton<GlobalConfiguration>.Instance.TimeBeforeDeployLocal, 3);
	}

	public override async System.Threading.Tasks.Task WaitForHostToStart()
	{
		await base.WaitForHostToStart();
		GameObject startButton = null;
		if (!FikaBackendUtils.IsHeadless)
		{
			startButton = CreateStartButton() ?? throw new System.NullReferenceException("Start button could not be created!");
		}
		if (FikaPlugin.Instance.Settings.DevMode.Value)
		{
			Logger.LogWarning("DevMode is enabled, skipping wait...");
			if (!FikaBackendUtils.IsHeadless)
			{
				FikaNotifications.DisplayMessageNotification("DevMode enabled, starting automatically...", ENotificationDurationType.Default, ENotificationIconType.Note);
			}
			RaidStarted = true;
		}
		while (!RaidStarted)
		{
			await System.Threading.Tasks.Task.Yield();
		}
		Logger.LogInfo("Raid has been started...");
		if (FikaPlugin.Instance.Settings.UseNATPunching.Value)
		{
			_server.StopNatIntroduceRoutine();
		}
		if (startButton != null)
		{
			UnityEngine.Object.Destroy(startButton);
		}
		InformationPacket packet = new InformationPacket
		{
			RaidStarted = RaidStarted,
			AmountOfPeers = _server.NetServer.ConnectedPeersCount + 1
		};
		_server.SendData(ref packet, DeliveryMethod.ReliableOrdered);
		await FikaRequestHandler.UpdateSetStatus(new SetStatusModel(FikaBackendUtils.GroupId, LobbyEntry.ELobbyStatus.IN_GAME));
	}

	public override async System.Threading.Tasks.Task WaitForOtherPlayersToLoad()
	{
		int initialPlayerCount = System.Math.Max(1, _server.PlayerAmount);
		if (initialPlayerCount <= 1)
		{
			_server.ReadyClients++;
			return;
		}
		_server.ReadyClients++;
		float barrierStartedAt = Time.realtimeSinceStartup;
		float nextBarrierReport = 0f;
		bool timedOut = false;
		do
		{
			await System.Threading.Tasks.Task.Delay(100);
			int num = ExpectedHumans();
			_abstractGame.SetMatchmakerStatus("F_UI_WaitForOtherPlayers".Localized(), (num == 0) ? 1f : System.Math.Min(1f, (float)_coopHandler.AmountOfHumans / (float)num));
			float num2 = Time.realtimeSinceStartup - barrierStartedAt;
			if (num2 >= nextBarrierReport)
			{
				nextBarrierReport = num2 + 5f;
			}
			if (num2 >= LoadSync.PeerLoadTimeoutSeconds)
			{
				timedOut = true;
				break;
			}
		}
		while (_coopHandler.AmountOfHumans < ExpectedHumans());
		if (!timedOut)
		{
			float syncWaitStartedAt = Time.realtimeSinceStartup;
			float nextPushAt = 0f;
			float nextReportAt = 0f;
			int syncCeiling = System.Math.Max(10, FikaPlugin.Instance.Settings.HostSyncConfirmSeconds.Value);
			int pushes = 0;
			_server.CharacterSyncConfirmationActive = true;
			try
			{
				while (true)
				{
					int num3 = _server.ClientsNotSyncedToCurrent(out var current);
					if (num3 == 0)
					{
						if (current > 0)
						{
							LoadSync.Report("HostGameController.WaitForOtherPlayersToLoad", "[CharSync] every client confirmed sync version " + current + ((pushes > 0) ? (" (after re-pushing the table " + pushes + " time(s))") : string.Empty));
						}
						break;
					}
					float num4 = Time.realtimeSinceStartup - syncWaitStartedAt;
					if (num4 >= nextPushAt)
					{
						nextPushAt = num4 + 2f;
						try
						{
							var unsyncedPeers = _server.GetPeersNotSyncedToCurrent(out _);
							if (unsyncedPeers.Count > 0 &&
								_server.BroadcastAllCharacters("the host is waiting for the sync confirmation", unsyncedPeers) > 0)
							{
								pushes++;
							}
						}
						catch (System.Exception ex)
						{
							LoadSync.Warn("HostGameController.WaitForOtherPlayersToLoad", "[CharSync] re-pushing the character table failed: " + ex.Message);
						}
					}
					if (num4 >= nextReportAt)
					{
						nextReportAt = num4 + 10f;
						LoadSync.Warn("HostGameController.WaitForOtherPlayersToLoad", "[CharSync] still waiting for " + num3 + " client(s) to confirm sync version " + current + " (" + num4.ToString("0") + "s of " + syncCeiling + "s, " + pushes + " re-push(es) so far)");
					}
					if (num4 >= (float)syncCeiling)
					{
						LoadSync.Warn("HostGameController.WaitForOtherPlayersToLoad", "[CharSync] " + num3 + " client(s) still have not confirmed sync version " + current + " after " + num4.ToString("0") + "s (ceiling): starting anyway and letting their own missing-character self-check finish the job - raise 'Load Sync: Host Sync Confirmation' if this needs to wait longer");
						break;
					}
					await System.Threading.Tasks.Task.Delay(100);
				}
			}
			finally
			{
				_server.CharacterSyncConfirmationActive = false;
				_coopHandler?.RequestCharacterResync();
			}
		}
		if (timedOut)
		{
			string text = DescribeBarrier(ExpectedHumans(), ExpectedPlayers(), Time.realtimeSinceStartup - barrierStartedAt);
			int num5 = DisconnectPeersWithoutCharacter(text);
			LoadSync.Warn("HostGameController.WaitForOtherPlayersToLoad", text + " => gave up after " + LoadSync.PeerLoadTimeoutSeconds.ToString("0") + "s and starts the raid without the missing character(s); " + ((num5 == 0) ? "no peer had to be disconnected (the missing character belongs to a peer that is already gone)" : ("the gate was released without " + num5 + " peer(s)")));
		}
		InformationPacket packet = new InformationPacket
		{
			RaidStarted = RaidStarted,
			ReadyPlayers = _server.ReadyClients
		};
		_server.SendData(ref packet, DeliveryMethod.ReliableOrdered);
		float readyStartedAt = Time.realtimeSinceStartup;
		float nextReadyReport = 0f;
		bool readyTimedOut = false;
		do
		{
			await System.Threading.Tasks.Task.Delay(100);
			int num6 = ExpectedPlayers();
			_abstractGame.SetMatchmakerStatus("F_UI_WaitForOtherPlayers".Localized(), System.Math.Min(1f, (float)_server.ReadyClients / (float)num6));
			float num7 = Time.realtimeSinceStartup - readyStartedAt;
			if (num7 >= nextReadyReport)
			{
				nextReadyReport = num7 + 5f;
			}
			if (num7 >= LoadSync.PeerLoadTimeoutSeconds)
			{
				readyTimedOut = true;
				break;
			}
		}
		while (_server.ReadyClients < ExpectedPlayers());
		if (readyTimedOut)
		{
			LoadSync.Warn("HostGameController.WaitForOtherPlayersToLoad", "stage=ready role=host readyClients=" + _server.ReadyClients + "/" + ExpectedPlayers() + " => gave up after " + LoadSync.PeerLoadTimeoutSeconds.ToString("0") + "s; the raid starts with the players that reported ready");
		}
		InformationPacket packet2 = new InformationPacket
		{
			RaidStarted = RaidStarted,
			ReadyPlayers = _server.ReadyClients
		};
		_server.SendData(ref packet2, DeliveryMethod.ReliableOrdered);
		int ExpectedHumans()
		{
			return System.Math.Max(0, ExpectedPlayers() - (FikaBackendUtils.IsHeadless ? 1 : 0));
		}
		int ExpectedPlayers()
		{
			return System.Math.Max(1, System.Math.Min(initialPlayerCount, _server.PlayerAmount));
		}
	}

	private int DisconnectPeersWithoutCharacter(string barrierState)
	{
		System.Collections.Generic.List<NetPeer> list = new System.Collections.Generic.List<NetPeer>();
		try
		{
			foreach (NetPeer item in _server.NetServer)
			{
				if (item != null)
				{
					NetPeer netPeer = item;
					if (!(netPeer.Player != null) && _gateReleasedPeers.Add(netPeer.Id))
					{
						list.Add(netPeer);
					}
				}
			}
		}
		catch (System.Exception ex)
		{
			LoadSync.Warn("HostGameController.WaitForOtherPlayersToLoad", "the peers of the barrier could not be enumerated (" + ex.GetType().Name + "): " + ex.Message + " => the gate is released and every peer keeps its connection");
			return 0;
		}
		if (list.Count == 0)
		{
			return 0;
		}
		int num = 0;
		foreach (NetPeer item2 in list)
		{
			string text = (item2.Tag as string) ?? ("peer#" + item2.Id);
			LoadSync.Warn("HostGameController.WaitForOtherPlayersToLoad", "releasing the gate: disconnecting peer=" + text + " after " + LoadSync.PeerLoadTimeoutSeconds.ToString("0") + "s without a character announcement (" + barrierState + ")");
			try
			{
				item2.Disconnect();
				num++;
				LoadSync.Warn("HostGameController.WaitForOtherPlayersToLoad", "-> the gate was released without peer=" + text + " (id=" + item2.Id + "): the connection is closed through the standard disconnect path, so the host's OnPeerDisconnected cleanup runs for it exactly as for a peer that left on its own");
			}
			catch (System.Exception ex2)
			{
				_gateReleasedPeers.Remove(item2.Id);
				LoadSync.Warn("HostGameController.WaitForOtherPlayersToLoad", "-> peer=" + text + " (id=" + item2.Id + ") could not be disconnected: " + ex2.GetType().Name + ": " + ex2.Message + " => the gate is released anyway; that peer keeps its connection and the session keeps it in PlayerAmount");
			}
		}
		return num;
	}

	private string DescribeBarrier(int expectedHumans, int expectedPlayers, float elapsed)
	{
		int num = ((_coopHandler == null) ? (-1) : _coopHandler.AmountOfHumans);
		int num2 = System.Math.Max(0, expectedHumans - num);
		return "stage=characters role=host humans=" + num + "/" + expectedHumans + " missing=" + num2 + " waitingFor=[" + DescribePeersWithoutPlayer() + "] here=[" + DescribeSpawnedHumans() + "] playerAmount=" + _server.PlayerAmount + "/" + expectedPlayers + " connectedPeers=" + _server.NetServer.ConnectedPeersCount + " elapsed=" + elapsed.ToString("0") + "s, " + LoadSync.DescribePeerTraffic() + " (" + LoadSync.DescribeScreen() + ")";
	}

	private string DescribePeersWithoutPlayer()
	{
		StringBuilder stringBuilder = new StringBuilder();
		try
		{
			foreach (NetPeer item in _server.NetServer)
			{
				if (item == null)
				{
					continue;
				}
				NetPeer netPeer = item;
				if (!(netPeer.Player != null))
				{
					if (stringBuilder.Length > 0)
					{
						stringBuilder.Append(',');
					}
					stringBuilder.Append((netPeer.Tag as string) ?? ("peer#" + netPeer.Id));
				}
			}
		}
		catch (System.Exception ex)
		{
			return "unreadable (" + ex.GetType().Name + ")";
		}
		if (stringBuilder.Length != 0)
		{
			return stringBuilder.ToString();
		}
		return "none";
	}

	private string DescribeSpawnedHumans()
	{
		System.Collections.Generic.List<FikaPlayer> list = _coopHandler?.HumanPlayers;
		if (list == null || list.Count == 0)
		{
			return "none";
		}
		StringBuilder stringBuilder = new StringBuilder();
		for (int i = 0; i < list.Count; i++)
		{
			if (i > 0)
			{
				stringBuilder.Append(',');
			}
			try
			{
				stringBuilder.Append(list[i].Profile.Nickname);
			}
			catch (System.Exception)
			{
				stringBuilder.Append('?');
			}
		}
		return stringBuilder.ToString();
	}

	public override async System.Threading.Tasks.Task GenerateWeathers()
	{
		if (WeatherController.Instance != null)
		{
			_abstractGame.SetMatchmakerStatus("F_UI_InitWeather".Localized());
			Logger.LogInfo("Generating and initializing weather...");
			WeatherResponse weatherResponse = await _backendSession.WeatherRequest().AsManaged();
			Season = _backendSession.Season;
			SeasonsSettings = _backendSession.SeasonsSettings;
			if (!FikaBackendUtils.CustomRaidSettings.UseCustomWeather)
			{
				WeatherClasses = weatherResponse.Weathers;
				WeatherController.Instance.SetWeatherNodes(System.Array.ConvertAll(WeatherClasses, CloneNode));
			}
		}
	}

	private static WeatherNode CloneNode(WeatherNode node)
	{
		return new WeatherNode
		{
			Time = node.Time,
			Cloudness = node.Cloudness,
			Wind = node.Wind,
			WindDirection = node.WindDirection,
			Turbulence = node.Turbulence,
			Rain = node.Rain,
			RainRandomness = node.RainRandomness,
			ScaterringFogDensity = node.ScaterringFogDensity,
			ScaterringFogHeight = node.ScaterringFogHeight,
			GlobalFogDensity = node.GlobalFogDensity,
			GlobalFogHeight = node.GlobalFogHeight,
			Temperature = node.Temperature,
			AtmospherePressure = node.AtmospherePressure,
			MainWindPosition = node.MainWindPosition,
			MainWindDirection = node.MainWindDirection,
			TopWindPosition = node.TopWindPosition,
			TopWindDirection = node.TopWindDirection,
			LyingWater = node.LyingWater
		};
	}

	public override IEnumerator CountdownScreen(Profile profile, string profileId)
	{
		yield return base.CountdownScreen(profile, profileId);
		_localPlayer.PacketSender.Init();
		FikaRoutinePump.Instance.Start(SyncTraps(), "SyncTraps");
		FikaRoutinePump.Instance.Start(CreateStashes(), "CreateStashes");
	}

	public override void CreateSpawnSystem(Profile profile)
	{
		_spawnPoints = SpawnPointsCollection.CreateFromScene(new Il2CppSystem.Nullable<Il2CppSystem.DateTime>(DateTimeExtensions.LocalDateTimeFromUnixTime(Location.UnixDateTime)), Location.SpawnPointParams);
		int spawnSafeDistance = ((Location.SpawnSafeDistanceMeters > 0) ? Location.SpawnSafeDistanceMeters : 100);
		SpawnSystemSettings settings = new SpawnSystemSettings(Location.MinDistToFreePoint, Location.MaxDistToFreePoint, Location.MaxBotPerZone, spawnSafeDistance, Location.NoGroupSpawn, Location.OneTimeSpawn);
		SpawnSystem = SpawnSystemFactory.CreateSpawnSystem(settings, (System.Func<float>)FikaGlobals.GetApplicationTime, Singleton<GameWorld>.Instance, _botsController, _spawnPoints);
		_spawnPoint = SpawnSystem.SelectSpawnPoint(ESpawnCategory.Player, profile.Info.Side, null, null, null, null, profile.Id);
		InfiltrationPoint = (string.IsNullOrEmpty(_spawnPoint.Infiltration) ? "MissingInfiltration" : _spawnPoint.Infiltration);
	}

	public async System.Threading.Tasks.Task InitializeBotsSystem(LocationSettings.Location location, BotControllerSettings controllerSettings, GameWorld gameWorld)
	{
		BotProfileClient botsPresets = new BotProfileClient(_backendSession, _wavesSpawnScenario.SpawnWaves, _bossSpawnScenario.BossSpawnWaves, _nonWavesSpawnScenario.NonWaves);
		System.Collections.Generic.List<CountTypeBotWave> list = new System.Collections.Generic.List<CountTypeBotWave>();
		LocationSettings.Location.BotHalloween2024 halloween = location.Events.Halloween2024;
		if ((object)halloween != null && halloween.InfectionPercentage > 0)
		{
			list.AddRange(BotHalloweenWithZombies.GetProfilesOnStart().AsManaged());
		}
		await botsPresets.TryLoadBotsProfilesOnStart(list.ToNativeList()).AsManaged();
		BotCreatorClient botCreator = new BotCreatorClient(_nativeBotGame, botsPresets, (System.Func<GameWorld, Profile, Vector3, Il2CppSystem.Threading.Tasks.Task<LocalPlayer>>)((GameWorld world, Profile profile, Vector3 position) => NativeTask.FromManaged(MainThreadDispatcher.RunAsync(() => CreateBot(world, profile, position)))));
		BotZone[] array = LocationScene.GetAllObjects<BotZone>().ToArray();
		LogZoneDiagnostics(location, array);
		bool enableWaveControl = controllerSettings.BotAmount == EBotAmount.Horde;
		int num = SetMaxBotsLimit(location);
		if (FikaPlugin.Instance.Settings.NoAI.Value)
		{
			FikaGlobals.LogWarning("No AI enabled - stopping bot spawns", "InitializeBotsSystem");
			controllerSettings.BotAmount = EBotAmount.NoBots;
			num = 0;
		}
		int num2 = ResolveBotBudget(controllerSettings.BotAmount);
		int botMax = location.BotMax;
		if (botMax > 0 && num2 > botMax)
		{
			FikaGlobals.LogWarning($"[Bots] the map's own bot cap ({botMax}, from the location data / server mod) is lower than this raid's setting ({num2}); using {botMax} so the server-side numbers are not overridden", "InitializeBotsSystem");
			num2 = botMax;
		}
		else if (botMax > 0)
		{
			FikaGlobals.LogInfo($"[Bots] budget={num2}, map cap={botMax} (the lower one wins)", "InitializeBotsSystem");
		}
		_botsController.SetSettings((num > 0) ? num : num2, _backendSession.BackEndConfig.BotPresets, _backendSession.BackEndConfig.BotWeaponScatterings);
		_botsController.Init(_nativeBotGame, botCreator, array, SpawnSystem, _wavesSpawnScenario.BotLocationModifier, controllerSettings.IsEnabled, controllerSettings.IsScavWars, enableWaveControl, online: false, _bossSpawnScenario.HaveSectants, gameWorld, location.OpenZones, location.Events);
		if (controllerSettings.ExcludedBosses != null)
		{
			_botsController.BotSpawner.SetBlockedRoles(controllerSettings.ExcludedBosses);
			ManualLogSource logger = Logger;
			BepInExInfoLogInterpolatedStringHandler bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(51, 1, out var isEnabled);
			if (isEnabled)
			{
				bepInExInfoLogInterpolatedStringHandler.AppendLiteral("[BossSpawn] Blocked roles (server excludedBosses): ");
				bepInExInfoLogInterpolatedStringHandler.AppendFormatted(DescribeExcludedBosses(controllerSettings.ExcludedBosses));
			}
			logger.LogInfo(bepInExInfoLogInterpolatedStringHandler);
		}
		else
		{
			Logger.LogInfo("[BossSpawn] Blocked roles (server excludedBosses): <null> - nothing blocked");
		}
		_botStateManager.AssignBotsController(_botsController);
		if (!FikaBackendUtils.IsHeadless && FikaSingleton<IFikaGame>.Instance is CoopGame coopGame)
		{
			_botsController.AddActivePLayer(coopGame.LocalPlayer);
		}
	}

	protected int SetMaxBotsLimit(LocationSettings.Location location)
	{
		return 0;
	}

	public async System.Threading.Tasks.Task StartBotsSystem(LocationSettings.Location location)
	{
		if (location.OldSpawn && _wavesSpawnScenario.SpawnWaves != null && _wavesSpawnScenario.SpawnWaves.Length != 0)
		{
			Logger.LogInfo("Running old spawn system. Waves: " + _wavesSpawnScenario.SpawnWaves.Length);
			if (_wavesSpawnScenario != null)
			{
				await _wavesSpawnScenario.Run(EBotsSpawnMode.BeforeGameStarted).AsManaged();
				await _wavesSpawnScenario.Run(EBotsSpawnMode.AfterGameStarted).AsManaged();
			}
		}
		if (location.NewSpawn)
		{
			Logger.LogInfo("Running new spawn system.");
			if (_nonWavesSpawnScenario != null)
			{
				_nonWavesSpawnScenario.Run();
			}
		}
		_bossSpawnScenario.Run(_botsController.BotSpawner.GetPmcZones(), _botsController.BotSpawner.GetSeason01Zones());
		LogBossScenarioState("after Run");
		_botsController.EventsController.SpawnAction();
	}

	private void OnBossWaveActivated(BossLocationSpawn wave)
	{
		ManualLogSource logger = Logger;
		BepInExInfoLogInterpolatedStringHandler bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(29, 1, out var isEnabled);
		if (isEnabled)
		{
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral("[BossSpawn] Activating wave: ");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(DescribeBossWave(wave));
		}
		logger.LogInfo(bepInExInfoLogInterpolatedStringHandler);
		LogBossWaveRequest(wave);
		MainThreadDispatcher.RunAsync(async () =>
		{
			try
			{
				await System.Threading.Tasks.Task.Delay(50);
			}
			catch (System.Exception)
			{
			}
			try
			{
				_botsController.ActivateBotsByWave(wave);
			}
			catch (System.Exception t)
			{
				ManualLogSource logger2 = Logger;
				BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(43, 2, out var isEnabled2);
				if (isEnabled2)
				{
					bepInExErrorLogInterpolatedStringHandler.AppendLiteral("[BossSpawn] Wave activation failed for '");
					bepInExErrorLogInterpolatedStringHandler.AppendFormatted(wave?.BossName);
					bepInExErrorLogInterpolatedStringHandler.AppendLiteral("': ");
					bepInExErrorLogInterpolatedStringHandler.AppendFormatted(t);
				}
				logger2.LogError(bepInExErrorLogInterpolatedStringHandler);
			}
		});
	}

	private void LogBossWaves(string stage, Il2CppReferenceArray<BossLocationSpawn> waves)
	{
		int num = waves?.Length ?? 0;
		ManualLogSource logger = Logger;
		BepInExInfoLogInterpolatedStringHandler bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(37, 2, out var isEnabled);
		if (isEnabled)
		{
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral("[BossSpawn] Boss wave list ");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(stage);
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral(": ");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(num);
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral(" wave(s)");
		}
		logger.LogInfo(bepInExInfoLogInterpolatedStringHandler);
		for (int i = 0; i < num; i++)
		{
			ManualLogSource logger2 = Logger;
			bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(21, 2, out isEnabled);
			if (isEnabled)
			{
				bepInExInfoLogInterpolatedStringHandler.AppendLiteral("[BossSpawn]   wave[");
				bepInExInfoLogInterpolatedStringHandler.AppendFormatted(i);
				bepInExInfoLogInterpolatedStringHandler.AppendLiteral("] ");
				bepInExInfoLogInterpolatedStringHandler.AppendFormatted(DescribeBossWave(waves[i]));
			}
			logger2.LogInfo(bepInExInfoLogInterpolatedStringHandler);
		}
	}

	private void LogBossScenarioState(string stage)
	{
		Il2CppReferenceArray<BossLocationSpawn> bossSpawnWaves = _bossSpawnScenario.BossSpawnWaves;
		int num = bossSpawnWaves?.Length ?? 0;
		int num2 = 0;
		bool isEnabled;
		BepInExInfoLogInterpolatedStringHandler bepInExInfoLogInterpolatedStringHandler;
		for (int i = 0; i < num; i++)
		{
			BossLocationSpawn bossLocationSpawn = bossSpawnWaves[i];
			if (!(bossLocationSpawn == null))
			{
				if (bossLocationSpawn.Activated)
				{
					num2++;
				}
				ManualLogSource logger = Logger;
				bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(14, 2, out isEnabled);
				if (isEnabled)
				{
					bepInExInfoLogInterpolatedStringHandler.AppendLiteral("[BossSpawn] ");
					bepInExInfoLogInterpolatedStringHandler.AppendFormatted(stage);
					bepInExInfoLogInterpolatedStringHandler.AppendLiteral(": ");
					bepInExInfoLogInterpolatedStringHandler.AppendFormatted(DescribeBossWave(bossLocationSpawn));
				}
				logger.LogInfo(bepInExInfoLogInterpolatedStringHandler);
			}
		}
		ManualLogSource logger2 = Logger;
		bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(50, 4, out isEnabled);
		if (isEnabled)
		{
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral("[BossSpawn] ");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(stage);
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral(": ");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(num2);
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral("/");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(num);
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral(" wave(s) activated, ");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(_bossSpawnScenario.Timers.Count);
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral(" timer(s) armed");
		}
		logger2.LogInfo(bepInExInfoLogInterpolatedStringHandler);
		LogIdleBossTriggers();
	}

	private void LogBossWaveRequest(BossLocationSpawn wave)
	{
		if (!(wave == null))
		{
			LogIdleBossTriggers();
		}
	}

	private void LogIdleBossTriggers()
	{
		Il2CppReferenceArray<BossLocationSpawn> il2CppReferenceArray = _bossSpawnScenario?.BossSpawnWaves;
		int num = il2CppReferenceArray?.Length ?? 0;
		if (num == 0)
		{
			return;
		}
		System.Collections.Generic.Dictionary<string, int> dictionary = new System.Collections.Generic.Dictionary<string, int>();
		for (int i = 0; i < num; i++)
		{
			BossLocationSpawn bossLocationSpawn = il2CppReferenceArray[i];
			if (!(bossLocationSpawn == null) && !bossLocationSpawn.Activated && bossLocationSpawn.TriggerType == SpawnTriggerType.botEvent && !string.IsNullOrEmpty(bossLocationSpawn.TriggerId))
			{
				dictionary.TryGetValue(bossLocationSpawn.TriggerId, out var value);
				dictionary[bossLocationSpawn.TriggerId] = value + 1;
			}
		}
		if (dictionary.Count == 0)
		{
			return;
		}
		System.Collections.Generic.List<string> list = new System.Collections.Generic.List<string>();
		foreach (System.Collections.Generic.KeyValuePair<string, int> item in dictionary)
		{
			list.Add($"{item.Key}({item.Value} wave(s))");
		}
		list.Sort(System.StringComparer.Ordinal);
	}

	private void LogBossBotCreation(Profile profile)
	{
		ProfileSettings profileSettings = profile?.Info?.Settings;
		if (!(profileSettings == null))
		{
			WildSpawnType role = profileSettings.Role;
			LocaleUtils.IsBoss(role, out var name);
			bool flag = role.ToString().StartsWith("follower", System.StringComparison.OrdinalIgnoreCase);
			_bossRolesCreated.TryGetValue(role, out var value);
			value++;
			_bossRolesCreated[role] = value;
			ManualLogSource logger = Logger;
			BepInExInfoLogInterpolatedStringHandler bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(77, 6, out var isEnabled);
			if (isEnabled)
			{
				bepInExInfoLogInterpolatedStringHandler.AppendLiteral("[BossSpawn] Created boss-wave bot: ");
				bepInExInfoLogInterpolatedStringHandler.AppendFormatted(role);
				bepInExInfoLogInterpolatedStringHandler.AppendLiteral(" ");
				bepInExInfoLogInterpolatedStringHandler.AppendLiteral("(");
				bepInExInfoLogInterpolatedStringHandler.AppendFormatted(name ?? (flag ? "escort" : "unlisted role"));
				bepInExInfoLogInterpolatedStringHandler.AppendLiteral(") difficulty=");
				bepInExInfoLogInterpolatedStringHandler.AppendFormatted(profileSettings.BotDifficulty);
				bepInExInfoLogInterpolatedStringHandler.AppendLiteral(" ");
				bepInExInfoLogInterpolatedStringHandler.AppendLiteral("profile=");
				bepInExInfoLogInterpolatedStringHandler.AppendFormatted(profile.Id);
				bepInExInfoLogInterpolatedStringHandler.AppendLiteral(", ");
				bepInExInfoLogInterpolatedStringHandler.AppendFormatted(role);
				bepInExInfoLogInterpolatedStringHandler.AppendLiteral(" created so far=");
				bepInExInfoLogInterpolatedStringHandler.AppendFormatted(value);
			}
			logger.LogInfo(bepInExInfoLogInterpolatedStringHandler);
		}
	}

	private Il2CppReferenceArray<BossLocationSpawn> ApplyBossWaveCollapse(Il2CppReferenceArray<BossLocationSpawn> waves)
	{
		int num = waves?.Length ?? 0;
		System.Collections.Generic.Dictionary<string, int> dictionary = new System.Collections.Generic.Dictionary<string, int>(System.StringComparer.Ordinal);
		System.Collections.Generic.Dictionary<string, int> dictionary2 = new System.Collections.Generic.Dictionary<string, int>(System.StringComparer.Ordinal);
		for (int i = 0; i < num; i++)
		{
			BossLocationSpawn bossLocationSpawn = waves[i];
			if (!(bossLocationSpawn == null))
			{
				string key = BossTriggerKey(bossLocationSpawn);
				dictionary.TryGetValue(key, out var value);
				dictionary[key] = value + 1;
				if (!dictionary2.TryGetValue(key, out var value2) || bossLocationSpawn.EscortCount > waves[value2].EscortCount)
				{
					dictionary2[key] = i;
				}
			}
		}
		int num2 = 0;
		int num3 = 0;
		System.Collections.Generic.SortedSet<string> sortedSet = new System.Collections.Generic.SortedSet<string>(System.StringComparer.Ordinal);
		foreach (System.Collections.Generic.KeyValuePair<string, int> item in dictionary)
		{
			if (item.Value > 1)
			{
				num3++;
				num2 += item.Value - 1;
				sortedSet.Add($"{item.Key} x{item.Value} keep=index{dictionary2[item.Key]}");
			}
		}
		if (!CollapseBossWavesPerTrigger)
		{
			return waves;
		}
		System.Collections.Generic.HashSet<string> hashSet = new System.Collections.Generic.HashSet<string>(System.StringComparer.Ordinal);
		foreach (System.Collections.Generic.KeyValuePair<string, int> item2 in dictionary2)
		{
			hashSet.Add(item2.Key);
		}
		System.Collections.Generic.List<BossLocationSpawn> list = new System.Collections.Generic.List<BossLocationSpawn>(num);
		int num4 = 0;
		for (int j = 0; j < num; j++)
		{
			BossLocationSpawn bossLocationSpawn2 = waves[j];
			if (bossLocationSpawn2 == null)
			{
				list.Add(null);
				continue;
			}
			string text = BossTriggerKey(bossLocationSpawn2);
			if (!hashSet.Contains(text) || dictionary2[text] == j)
			{
				list.Add(bossLocationSpawn2);
				continue;
			}
			bossLocationSpawn2.Activated = true;
			num4++;
		}
		Il2CppReferenceArray<BossLocationSpawn> il2CppReferenceArray = new Il2CppReferenceArray<BossLocationSpawn>(list.Count);
		for (int k = 0; k < list.Count; k++)
		{
			il2CppReferenceArray[k] = list[k];
		}
		return il2CppReferenceArray;
	}

	private static string BossTriggerKey(BossLocationSpawn wave)
	{
		if (wave.BossType == WildSpawnType.bossWedge && !string.IsNullOrEmpty(wave.TriggerId))
		{
			return $"{wave.TriggerType}:{wave.TriggerId}";
		}
		return $"{wave.TriggerType}:index:{wave.GetHashCode()}";
	}

	private void PrepareLocationForOfflineRaid(LocationSettings.Location location, WavesSettings wavesSettings)
	{
		_ = location.OldSpawn;
		_ = location.NewSpawn;
		int num = BaselineBotMax(location);
		float num2 = ResolveMapCapMultiplier(wavesSettings.BotAmount);
		int num3 = ((num2 <= 0f) ? num : ((int)((float)num * num2)));
		float num4 = ResolveWaveCoefficient(wavesSettings.BotAmount);
		int num5 = (int)((float)num3 * num4);
		if (MirrorOfflineSpawnFlags)
		{
			location.OldSpawn = location.OfflineOldSpawn;
			location.NewSpawn = location.OfflineNewSpawn;
		}
		if (EnableAmbientBotCapFallback && num5 <= 0 && location.BotStop > 0)
		{
			num5 = System.Math.Min(ResolveBotBudget(wavesSettings.BotAmount), 18);
		}
		int num6 = System.Math.Max(512, num * 3);
		if (num5 > num6)
		{
			FikaGlobals.LogWarning($"[Bots] ambient cap {num5} looked wrong (baseline {num}); clamped to {num6}", "PrepareLocationForOfflineRaid");
			num5 = num6;
		}
		location.BotMax = num5;
	}

	private static float ResolveMapCapMultiplier(EBotAmount botAmount)
	{
		return botAmount switch
		{
			EBotAmount.Medium => 1.5f, 
			EBotAmount.High => 2f, 
			EBotAmount.Horde => 3f, 
			_ => 0f, 
		};
	}

	private static int BaselineBotMax(LocationSettings.Location location)
	{
		if (location == null)
		{
			return 0;
		}
		string id = location.Id;
		if (string.IsNullOrEmpty(id))
		{
			return location.BotMax;
		}
		if (BotMaxBaselines.TryGetValue(id, out var value))
		{
			return value;
		}
		value = location.BotMax;
		BotMaxBaselines[id] = value;
		return value;
	}

	private static float ResolveWaveCoefficient(EBotAmount botAmount)
	{
		GlobalConfiguration instance = Singleton<GlobalConfiguration>.Instance;
		switch (botAmount)
		{
		case EBotAmount.NoBots:
		case EBotAmount.Low:
			return (instance != null) ? instance.WAVE_COEF_LOW : BotInternalSettingsController.Core.WAVE_COEF_LOW;
		case EBotAmount.Medium:
			return (instance != null) ? instance.WAVE_COEF_MID : BotInternalSettingsController.Core.WAVE_COEF_MID;
		case EBotAmount.High:
			return (instance != null) ? instance.WAVE_COEF_HIGH : BotInternalSettingsController.Core.WAVE_COEF_HIGH;
		case EBotAmount.Horde:
			return (instance != null) ? instance.WAVE_COEF_HORDE : BotInternalSettingsController.Core.WAVE_COEF_HORDE;
		default:
			return 1f;
		}
	}

	private int ResolveBotBudget(EBotAmount botAmount)
	{
		return botAmount switch
		{
			EBotAmount.AsOnline => _backendSession.BackEndConfig.Config.MaxBotsAliveOnMap, 
			EBotAmount.NoBots => 0, 
			EBotAmount.Low => 15, 
			EBotAmount.Medium => 35, 
			EBotAmount.High => 55, 
			EBotAmount.Horde => 80, 
			_ => 15, 
		};
	}

	private void LogZoneDiagnostics(LocationSettings.Location location, BotZone[] botZones)
	{
		System.Collections.Generic.HashSet<string> hashSet = new System.Collections.Generic.HashSet<string>(System.StringComparer.Ordinal);
		foreach (BotZone botZone in botZones)
		{
			if (botZone != null && !string.IsNullOrEmpty(botZone.name))
			{
				hashSet.Add(botZone.name);
			}
		}
		Il2CppReferenceArray<WildSpawnWave> waves = location.waves;
		int num = waves?.Length ?? 0;
		int num2 = 0;
		System.Collections.Generic.SortedSet<string> sortedSet = new System.Collections.Generic.SortedSet<string>(System.StringComparer.Ordinal);
		for (int j = 0; j < num; j++)
		{
			string text = waves[j]?.SpawnPoints;
			if (string.IsNullOrEmpty(text) || hashSet.Contains(text))
			{
				num2++;
			}
			else
			{
				sortedSet.Add(text);
			}
		}
		System.Collections.Generic.SortedSet<string> sortedSet2 = new System.Collections.Generic.SortedSet<string>(System.StringComparer.Ordinal);
		string openZones = location.OpenZones;
		if (!string.IsNullOrEmpty(openZones))
		{
			string[] array = openZones.Split(',');
			foreach (string text2 in array)
			{
				if (!string.IsNullOrEmpty(text2) && !hashSet.Contains(text2))
				{
					sortedSet2.Add(text2);
				}
			}
		}
		if (location.NewSpawn)
		{
			_ = location.BotMax > 0;
		}
		else
			_ = 0;
	}

	private void LogAmbientBotCreation(Profile profile)
	{
		ProfileSettings profileSettings = profile?.Info?.Settings;
		if (!(profileSettings == null))
		{
			WildSpawnType role = profileSettings.Role;
			_botRolesCreated.TryGetValue(role, out var value);
			value++;
			_botRolesCreated[role] = value;
			if (!_ambientScavLogged && IsAmbientScavRole(role))
			{
				_ambientScavLogged = true;
			}
		}
	}

	private static bool IsAmbientScavRole(WildSpawnType role)
	{
		switch (role)
		{
		case WildSpawnType.marksman:
		case WildSpawnType.assault:
		case WildSpawnType.cursedAssault:
		case WildSpawnType.assaultGroup:
		case WildSpawnType.crazyAssaultEvent:
		case WildSpawnType.infectedAssault:
			return true;
		default:
			return false;
		}
	}

	private static float ResolvePmcCountScale(EBotAmount botAmount)
	{
		return botAmount switch
		{
			EBotAmount.Horde => 3f, 
			EBotAmount.High => 2f, 
			EBotAmount.Medium => 1.5f, 
			_ => 1f, 
		};
	}

	private static Il2CppReferenceArray<BossLocationSpawn> BoostPmcWaves(Il2CppReferenceArray<BossLocationSpawn> waves, string reason, float countScale)
	{
		if (waves == null)
		{
			return waves;
		}
		int num = 0;
		int num2 = 0;
		for (int i = 0; i < waves.Length; i++)
		{
			BossLocationSpawn bossLocationSpawn = waves[i];
			if (bossLocationSpawn == null || (bossLocationSpawn.BossType != WildSpawnType.pmcUSEC && bossLocationSpawn.BossType != WildSpawnType.pmcBEAR))
			{
				continue;
			}
			if (bossLocationSpawn.BossChance < 100f)
			{
				bossLocationSpawn.BossChance = 100f;
				num++;
			}
			bossLocationSpawn.ShallSpawn = true;
			if (countScale > 1f)
			{
				int val = (int)System.Math.Round((float)bossLocationSpawn.EscortCount * countScale);
				int num3 = System.Math.Min(16, System.Math.Max(1, val));
				if (num3 > bossLocationSpawn.EscortCount)
				{
					num2 += num3 - bossLocationSpawn.EscortCount;
					bossLocationSpawn.EscortCount = num3;
				}
			}
		}
		if (num > 0 || num2 > 0)
		{
			FikaGlobals.LogInfo($"[BossSpawn] {reason}: {num} USEC/BEAR wave(s) forced to 100% chance, +{num2} escort(s) (scale x{countScale:0.##})", "BoostPmcWaves");
		}
		return waves;
	}

	private static string DescribeBossWave(BossLocationSpawn wave)
	{
		if (wave == null)
		{
			return "<null>";
		}
		LocaleUtils.IsBoss(wave.BossType, out var name);
		return $"{wave.BossName} ({wave.BossType}{((name == null) ? string.Empty : ("/" + name))}) time={wave.Time} delay={wave.Delay} trigger={wave.TriggerType} triggerId='{wave.TriggerId}' bornZone='{wave.BornZone}' chance={wave.BossChance} shallSpawn={wave.ShallSpawn} activated={wave.Activated} escorts={wave.EscortType}x{wave.EscortCount}";
	}

	private static string DescribeExcludedBosses(Il2CppStringArray excludedBosses)
	{
		if (excludedBosses == null)
		{
			return "<null>";
		}
		if (excludedBosses.Length == 0)
		{
			return "<none>";
		}
		System.Collections.Generic.List<string> list = new System.Collections.Generic.List<string>(excludedBosses.Length);
		for (int i = 0; i < excludedBosses.Length; i++)
		{
			list.Add(excludedBosses[i]);
		}
		return string.Join(", ", list);
	}

	public override void SetupEventsAndExfils(Player player)
	{
		if (!(_fikaGame is CoopGame coopGame))
		{
			_abstractGame.GameTimer.Start(GameTime.ToNative(), SessionTime.ToNative());
			Logger.LogInfo("[SERVER] Headless raid started at spawn point: " + (_spawnPoint?.Id ?? "unknown"));
			if (Location.EventTrapsData != null)
			{
				LabyrinthSyncableTraps.InitLabyrinthSyncableTraps(Location.EventTrapsData);
				_gameWorld.SyncModule = new SyncModule();
			}
			_abstractGame.Status = GameStatus.Started;
			_botsController.Bots.CheckActivation();
			ConsoleScreen.ApplyStartCommands();
			return;
		}
		coopGame.GameTimer.Start(GameTime.ToNative(), SessionTime.ToNative());
		coopGame.Spawn();
		Il2CppReferenceArray<Skill> skills = coopGame.Profile.Skills.Skills;
		int length = skills.Length;
		for (int i = 0; i < length; i++)
		{
			skills[i].SetPointsEarnedInSession(0f, updateEffectiveness: false);
		}
		coopGame.Profile.Info.EntryPoint = InfiltrationPoint;
		Logger.LogInfo("[SERVER] SpawnPoint: " + _spawnPoint.Id + ", InfiltrationPoint: " + InfiltrationPoint);
		ExfiltrationController instance = ExfiltrationController.Instance;
		bool flag = player.Side == EPlayerSide.Savage;
		instance.InitSecretExfils(player);
		ExfiltrationPoint[] array;
		SecretExfiltrationPoint[] array2;
		if (flag)
		{
			instance.ScavExfiltrationClaim(player.Position, player.ProfileId, player.Profile.FenceInfo.AvailableExitsCount);
			int scavExfiltrationMask = instance.GetScavExfiltrationMask(player.ProfileId);
			array = instance.ScavExfiltrationClaim(scavExfiltrationMask, player.ProfileId);
			array2 = instance.GetScavSecretExits();
		}
		else
		{
			array = instance.EligiblePoints(coopGame.Profile);
			array2 = instance.SecretEligiblePoints();
		}
		if (FikaUiPanels.CanDrive((Component)(object)coopGame.GameUi.TimerPanel, "HostGameController.Spawn.TimerPanel.SetTime"))
		{
			coopGame.GameUi.TimerPanel.SetTime(DateTimeExtensions.UtcNow, coopGame.Profile.Info.Side, coopGame.GameTimer.EscapeTimeSeconds(), array, array2);
		}
		FikaHostTransitController fikaHostTransitController = FikaWorldControllers.Find<FikaHostTransitController>(Singleton<GameWorld>.Instance.TransitController);
		if (fikaHostTransitController != null)
		{
			fikaHostTransitController.Init();
			foreach (FikaPlayer humanPlayer in CoopHandler.HumanPlayers)
			{
				TransitEventPacket packet = fikaHostTransitController.CreateInitialization(humanPlayer);
				if (packet != null)
				{
					_server.SendData(ref packet, DeliveryMethod.ReliableOrdered);
				}
			}
		}
		if (Location.EventTrapsData != null)
		{
			Logger.LogInfo("Loading trap data");
			LabyrinthSyncableTraps.InitLabyrinthSyncableTraps(Location.EventTrapsData);
			_gameWorld.SyncModule = new SyncModule();
		}
		ExfilManager.Run(array, array2);
		coopGame.Status = GameStatus.Started;
		_botsController.Bots.CheckActivation();
		ConsoleScreen.ApplyStartCommands();
	}

	public override void Extract(FikaPlayer player, ExfiltrationPoint exfiltrationPoint, TransitPoint transitPoint = null)
	{
		if (!(_fikaGame is CoopGame coopGame))
		{
			if (_coopHandler == null)
			{
				throw new System.NullReferenceException("Extract: CoopHandler was null!");
			}
			if (!_fikaGame.ExtractedPlayers.Contains(player.NetId))
			{
				_fikaGame.ExtractedPlayers.Add(player.NetId);
				_coopHandler.ExtractedPlayers.Add(player.NetId);
				_coopHandler.Players.Remove(player.NetId);
				try
				{
					_server.SendGenericPacket(EGenericSubPacketType.ClientExtract, ClientExtract.FromValue(player.NetId), broadcast: true);
					ClearHostAI(player);
				}
				catch
				{
				}
			}
		}
		else
		{
			if (coopGame.ExtractedPlayers.Contains(player.NetId))
			{
				return;
			}
			PreloaderUI preloaderUI = Singleton<PreloaderUI>.Instance;
			_localTriggerZones = player.TriggerZones.ToList();
			player.ClientMovementContext.SetGravity(enabled: false);
			Vector3 position = player.Position;
			position.y += 500f;
			player.Teleport(position);
			if (coopGame.ExitStatus == ExitStatus.MissingInAction)
			{
				FikaNotifications.DisplayMessageNotification("F_Client_YouAreMIA".Localized(), ENotificationDurationType.Default, ENotificationIconType.Alert, new Il2CppSystem.Nullable<Color>(Color.red));
			}
			if (player.FikaQuests is ClientQuestController clientQuestController)
			{
				clientQuestController.ToggleSend(enabled: false);
			}
			if (player.FikaQuests is ClientSharedQuestController clientSharedQuestController)
			{
				clientSharedQuestController.ToggleQuestSharing(state: false);
			}
			player.StatisticsManager?.TryCast<HealthStatisticsManager>()?.ConsumeExperience();
			GlobalConfiguration.ExperienceSettings.MatchEndSettings matchEnd = Singleton<GlobalConfiguration>.Instance.Experience.MatchEnd;
			if (player.Profile.EftStats.SessionCounters.GetAllInt(NativeCounters.ExperienceTags()) < matchEnd.SurvivedExpRequirement && coopGame.PastTime < (float)matchEnd.SurvivedTimeRequirement)
			{
				coopGame.ExitStatus = ExitStatus.Runner;
			}
			if (exfiltrationPoint != null)
			{
				exfiltrationPoint.Disable();
				if (exfiltrationPoint.HasRequirements)
				{
					TransferItemRequirement transferItemRequirement = exfiltrationPoint.TransferItemRequirement;
					if ((object)transferItemRequirement != null && transferItemRequirement.Met(player, exfiltrationPoint) && player.IsYourPlayer)
					{
						player.Profile.EftStats.SessionCounters.AddDouble(0.2, NativeCounters.ExitStanding());
					}
				}
			}
			if (player.Side == EPlayerSide.Savage)
			{
				player.Profile.EftStats.SessionCounters.AddDouble(0.01, NativeCounters.ExitStanding());
			}
			TransitController transitController = Singleton<GameWorld>.Instance.TransitController;
			if (transitController != null && transitPoint != null)
			{
				if (transitController.alreadyTransits.TryGetValue(player.ProfileId, out var _))
				{
					coopGame.ExitStatus = ExitStatus.Transit;
					coopGame.ExitLocation = transitPoint.parameters.name;
					FikaBackendUtils.IsTransit = true;
				}
				FikaHostTransitController fikaHostTransitController = FikaWorldControllers.Find<FikaHostTransitController>(transitController);
				if (fikaHostTransitController != null)
				{
					_server.SendGenericPacket(EGenericSubPacketType.UpdateBackendData, UpdateBackendData.FromValue(fikaHostTransitController.AliveTransitPlayers), broadcast: true);
				}
			}
			if (!(_coopHandler != null))
			{
				throw new System.NullReferenceException("Extract: CoopHandler was null!");
			}
			try
			{
				_server.SendGenericPacket(EGenericSubPacketType.ClientExtract, ClientExtract.FromValue(player.NetId), broadcast: true);
				ClearHostAI(player);
			}
			catch
			{
			}
			coopGame.ExtractedPlayers.Add(player.NetId);
			_coopHandler.ExtractedPlayers.Add(player.NetId);
			_coopHandler.Players.Remove(player.NetId);
			preloaderUI.StartBlackScreenShow(2f, 2f, (System.Action)(() =>
			{
				preloaderUI.FadeBlackScreen(2f, -2f);
			}));
			player.ActiveHealthController.SetDamageCoeff(0f);
			player.ActiveHealthController.DamageMultiplier = 0f;
			player.ActiveHealthController.DisableMetabolism();
			player.ActiveHealthController.PauseAllEffects();
			_extractRoutine = coopGame.StartCoroutine(ExtractRoutine(player, coopGame));
			EftScreenManager.Instance.CloseAllScreensForced();
			if (TimeManager != null)
			{
				UnityEngine.Object.Destroy(TimeManager);
			}
			if (FikaUiPanels.CanDrive((Component)(object)coopGame.GameUi.TimerPanel, "HostGameController.Extract.TimerPanel.Close"))
			{
				coopGame.GameUi.TimerPanel.Close();
			}
		}
	}

	public void ClearHostAI(Player player)
	{
		if (_botsController != null)
		{
			_botsController.DestroyInfo(player);
		}
	}

	public override void CleanUp()
	{
		base.CleanUp();
		lock (_botQueueGate)
		{
			_botQueue.Clear();
		}
		if (!FikaBackendUtils.IsHeadless)
		{
			FikaPlayer fikaPlayer = Singleton<GameWorld>.Instance?.MainPlayer?.TryCast<FikaPlayer>();
			if (fikaPlayer?.PacketSender != null)
			{
				fikaPlayer.PacketSender.DestroyThis();
			}
		}
		if (!FikaBackendUtils.IsTransit)
		{
			NetManagerUtils.StopPinger();
		}
		else
		{
			_server.HostReady = false;
		}
		_btrSpawn?.Invoke();
		_btrSpawn = null;
	}

	public override System.Threading.Tasks.Task InitializeLoot(LocationSettings.Location location)
	{
		if (FikaPlugin.Instance.Settings.NoLoot.Value)
		{
			if (!FikaBackendUtils.IsHeadless)
			{
				NotificationManager.DisplayWarningNotification("NoLoot enabled, no loot will spawn and any stationary weapon WILL NOT WORK!");
			}
			location.Loot = new LootData();
		}
		try
		{
			if (TerminalArmory.Applies(location?.Id))
			{
				TerminalArmory.Inject(location, FikaSingleton<IFikaNetworkManager>.Instance?.CoopHandler);
			}
		}
		catch (System.Exception value)
		{
			FikaGlobals.LogError($"[TerminalArmory] skipped, the raid keeps its normal loot: {value}", "InitializeLoot");
		}
		LootDataDescriptor target = ItemBinarySerializer.SerializeLootData(FilterLootForHostProfile(location.Loot), FikaGlobals.SearchControllerSerializer);
		_writer.PutEFTLootDataDescriptor(target);
		LootData = _writer.CopyData();
		_writer.Reset();
		return System.Threading.Tasks.Task.CompletedTask;
	}

	private LootData FilterLootForHostProfile(LootData loot)
	{
		try
		{
			Profile profile = FikaBackendUtils.Profile;
			if (loot == null || profile == null)
			{
				return loot;
			}
			string profileId = profile.Id.ToString();
			Il2CppSystem.Collections.Generic.List<JsonLootItem> list = new Il2CppSystem.Collections.Generic.List<JsonLootItem>();
			int num = 0;
			foreach (JsonLootItem item in loot)
			{
				if (!(item == null))
				{
					Il2CppReferenceArray<MongoID> validProfiles = item.ValidProfiles;
					if (validProfiles == null || validProfiles.Length == 0 || ContainsProfile(validProfiles, profileId))
					{
						list.Add(item);
					}
					else
					{
						num++;
					}
				}
			}
			if (num == 0)
			{
				return loot;
			}
			FikaGlobals.LogInfo($"Loot descriptor bound to the host profile: kept {list.Count}, removed {num}", "FilterLootForHostProfile");
			return new LootData(list);
		}
		catch (System.Exception value)
		{
			FikaGlobals.LogError($"Failed to filter the loot descriptor for the host profile: {value}", "FilterLootForHostProfile");
			return loot;
		}
	}

	private static bool ContainsProfile(Il2CppReferenceArray<MongoID> validProfiles, string profileId)
	{
		for (int i = 0; i < validProfiles.Length; i++)
		{
			if (validProfiles[i].ToString() == profileId)
			{
				return true;
			}
		}
		return false;
	}

	public byte[] GetHostLootItems()
	{
		if (LootData != null && LootData.Length != 0)
		{
			return LootData;
		}
		FikaGlobals.LogWarning("Loot descriptor requested before the host built it, answering empty", "GetHostLootItems");
		return System.Array.Empty<byte>();
	}

	private JsonLootItem SerializeLootItem(LootItem lootItem, GameWorld gameWorld)
	{
		short num = -1;
		if (gameWorld.Platforms.Length != 0 && lootItem.Platform != null)
		{
			num = (short)System.Array.IndexOf(gameWorld.Platforms, lootItem.Platform);
		}
		Corpse corpse = lootItem.TryCast<Corpse>();
		if ((object)corpse != null)
		{
			Il2CppStructArray<TransformSync> il2CppStructArray = ((num > -1) ? corpse.TransformSyncsRelativeToPlatform : corpse.TransformSyncs);
			if (il2CppStructArray == null)
			{
				il2CppStructArray = new Il2CppStructArray<TransformSync>(0);
			}
			return new JsonCorpse
			{
				Position = ((num > -1) ? lootItem.transform.localPosition : lootItem.transform.position),
				Rotation = ((num > -1) ? lootItem.transform.localRotation.eulerAngles : lootItem.transform.rotation.eulerAngles),
				Item = lootItem.ItemOwner.RootItem,
				ValidProfiles = lootItem.ValidProfiles,
				Id = lootItem.StaticId,
				IsContainer = (lootItem.StaticId != null),
				Shift = lootItem.Shift,
				PlatformId = num,
				Customization = (corpse.Customization ?? new BodyCustomization()),
				Side = corpse.Side,
				Bones = il2CppStructArray,
				ProfileID = corpse.PlayerProfileID,
				IsZombieCorpse = false
			};
		}
		Transform transform = lootItem.transform;
		return new JsonLootItem
		{
			Position = ((num > -1) ? transform.localPosition : transform.position),
			Rotation = ((num > -1) ? transform.localRotation.eulerAngles : transform.rotation.eulerAngles),
			Item = lootItem.ItemOwner.RootItem,
			ValidProfiles = lootItem.ValidProfiles,
			Id = lootItem.StaticId,
			IsContainer = (lootItem.StaticId != null),
			randomRotation = lootItem.RandomRotation,
			Shift = lootItem.Shift,
			PlatformId = num
		};
	}

	private int LootCompare(JsonLootItem a, JsonLootItem b)
	{
		return string.CompareOrdinal(a.Id, b.Id);
	}

	public void StopBotsSystem(bool fromCancel)
	{
		if (!fromCancel)
		{
			if (_botStateManager != null)
			{
				_botStateManager.UnassignBotsController();
				UnityEngine.Object.Destroy(_botStateManager);
			}
			GameWorld instance = Singleton<GameWorld>.Instance;
			if (instance.ServerShellingController != null)
			{
				remove_UpdateByUnity(instance.ServerShellingController.OnUpdate);
			}
			if (_botsController != null)
			{
				_botsController.StopGettingInfo();
				if (!FikaBackendUtils.IsHeadless)
				{
					_botsController.DestroyInfo(_localPlayer);
				}
			}
		}
		StopBossSpawnTimers(_bossSpawnScenario);
		if (_nonWavesSpawnScenario != null)
		{
			_nonWavesSpawnScenario.Stop();
		}
		if (_wavesSpawnScenario != null)
		{
			_wavesSpawnScenario.Stop();
		}
	}

	internal static void StopBossSpawnTimers(BossSpawnScenario scenario)
	{
		if (scenario == null)
		{
			return;
		}
		Il2CppSystem.Collections.Generic.List<TimerManager.ITimer> timers = scenario.Timers;
		for (int num = timers.Count - 1; num >= 0; num--)
		{
			if (!timers[num].IsActive)
			{
				timers.RemoveAt(num);
			}
		}
		scenario.Stop();
	}

	public IEnumerator SyncTraps()
	{
		yield return new WaitSeconds(5f);
		if (!(Location.EventTrapsData == null))
		{
			if (_gameWorld.SyncModule == null)
			{
				Logger.LogError("SyncModule was null when trying to sync trap data!");
				yield break;
			}
			BitWriterStream bitWriterStream = new BitWriterStream(new byte[2048]);
			_gameWorld.SyncModule.Serialize(bitWriterStream);
			SyncTrapsPacket packet = new SyncTrapsPacket
			{
				Data = new byte[bitWriterStream.BytesWritten]
			};
			System.Buffer.BlockCopy((byte[]?)bitWriterStream.Buffer, 0, packet.Data, 0, bitWriterStream.BytesWritten);
			_server.SendData(ref packet, DeliveryMethod.ReliableOrdered);
		}
	}

	private bool IsBarbedWireTrap(TrapSyncable trap)
	{
		return trap.TrapType == ETrapType.BarbedWire;
	}

	private bool IsTrapDoorTrap(TrapSyncable trap)
	{
		return trap.TrapType == ETrapType.TrapDoor;
	}

	internal void RemoveBot(FikaBot fikaBot)
	{
		if (_botStateManager != null)
		{
			_botStateManager.RemoveBot(fikaBot);
		}
	}
}
