using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Audio.RadioSystem;
using BepInEx.Core.Logging.Interpolation;
using BepInEx.Logging;
using Comfort.Common;
using CommonAssets.Scripts.Game;
using Dissonance.Integrations.MirrorIgnorance;
using Dissonance.Networking.Client;
using EFT;
using EFT.Airdrop;
using EFT.Bots;
using EFT.CameraControl;
using EFT.Communications;
using EFT.EnvironmentEffect;
using EFT.Game.Spawning;
using EFT.HealthSystem;
using EFT.InputSystem;
using EFT.Interactive;
using EFT.InventoryLogic;
using EFT.UI;
using EFT.UI.Insurance;
using EFT.UI.Matchmaker;
using EFT.UI.Screens;
using EFT.Utilities;
using EFT.Vehicle;
using EFT.Weather;
using Fika.Core.Main.BaseClasses;
using Fika.Core.Main.ClientClasses;
using Fika.Core.Main.Components;
using Fika.Core.Main.FreeCamera;
using Fika.Core.Main.HostClasses;
using Fika.Core.Main.Patches.BTR;
using Fika.Core.Main.Patches.Overrides;
using Fika.Core.Main.Patches.World;
using Fika.Core.Main.Players;
using Fika.Core.Main.Utils;
using Fika.Core.Modding;
using Fika.Core.Modding.Events;
using Fika.Core.Networking;
using Fika.Core.Networking.Http;
using Fika.Core.Networking.Models;
using Fika.Core.Networking.Packets.Generic;
using Fika.Core.Networking.Packets.Generic.SubPackets;
using Fika.Core.UI.Models;
using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppSystem;
using Il2CppSystem.Collections;
using Il2CppSystem.Collections.Generic;
using Il2CppSystem.Threading.Tasks;
using JsonType;
using RenderStackStructure.ImageEffects.InventoryBlurStructure;
using UnityEngine;

namespace Fika.Core.Main.GameMode;

public sealed class CoopGame : BaseLocalGame<EftGamePlayerOwner>, IFikaGame, IClientHearingTable, IIl2CppObjectBase
{
	private class SetupGamePlayerOwnerHandler(IInputTree inputTree, InsuranceCompany insurance, IEftSession backEndSession, GameUI gameUI, CoopGame game, LocationSettings.Location location)
	{
		private readonly IInputTree _inputTree = inputTree;

		private readonly InsuranceCompany _insurance = insurance;

		private readonly IEftSession _backEndSession = backEndSession;

		private readonly GameUI _gameUI = gameUI;

		private readonly CoopGame _game = game;

		private readonly LocationSettings.Location _location = location;

		public EftGamePlayerOwner HandleSetup(LocalPlayer player)
		{
			_game.LocalPlayer = player;
			EftGamePlayerOwner eftGamePlayerOwner = EftGamePlayerOwner.Create(player, _inputTree, _insurance, _backEndSession, _gameUI, _game.GameDateTime, _location);
			eftGamePlayerOwner.OnLeave += _game.LocalLeaveGame;
			return eftGamePlayerOwner;
		}
	}

	private class ExitManager
	{
		public CoopGame baseLocalGame_0;

		public string profileId;

		public ExitStatus exitStatus;

		public string exitName;

		public float delay;

		private bool _exitStarted;

		public void ExitOverride()
		{
			if (!_exitStarted)
			{
				_exitStarted = true;
				MainThreadDispatcher.RunAsync(ExitAsync).Forget();
			}
		}

		private async System.Threading.Tasks.Task ExitAsync()
		{
			try
			{
				await baseLocalGame_0._deathSave.Completion;
			}
			catch (System.Exception ex)
			{
				_logger.LogWarning("Early death save did not complete successfully; continuing with normal raid-end saving: " + ex);
			}
			if (FikaUiPanels.CanDrive((Component)(object)baseLocalGame_0.GameUi.TimerPanel, "CoopGame.ExitAsync.TimerPanel.Close"))
			{
				baseLocalGame_0.GameUi.TimerPanel.Close();
			}
			if ((UnityEngine.Object)(object)baseLocalGame_0._playerOwner != null)
			{
				baseLocalGame_0._playerOwner.Stop();
			}
			EftScreenManager.Instance.CloseAllScreensForced();
			if (!baseLocalGame_0._deathSave.HasSaved)
			{
				baseLocalGame_0._playerOwner.Player.TriggerZones.Clear();
				baseLocalGame_0._playerOwner.Player.TriggerZones.AddRange(baseLocalGame_0.GameController.LocalTriggerZones.ToNativeList());
				await baseLocalGame_0.GameEnd(profileId, exitStatus, exitName, delay).AsManaged();
				return;
			}
			await baseLocalGame_0._playerOwner.Player.OnGameSessionEnd(exitStatus, baseLocalGame_0.PastTime, baseLocalGame_0.Location.Id, exitName).AsManaged();
			baseLocalGame_0.CleanUp();
			MonoBehaviourSingleton<BetterAudio>.Instance?.FadeOutVolumeAfterRaid();
			Il2CppSystem.TimeSpan duration = DateTimeExtensions.Now - baseLocalGame_0.SessionStartTime;
			StaticManager.Instance.WaitSeconds(delay, (System.Action)(() =>
			{
				baseLocalGame_0.Status = GameStatus.Stopped;
				baseLocalGame_0._callback.Invoke(new Result<ExitStatus, Il2CppSystem.TimeSpan, ClientMetrics>(exitStatus, duration, baseLocalGame_0.CollectMetrics()));
			}));
		}
	}

	private class CancelExitManager
	{
		public CoopGame baseLocalGame_0;

		public string profileId;

		public ExitStatus exitStatus;

		public string exitName;

		public float delay;

		public void ExitOverride()
		{
			EftScreenManager instance = EftScreenManager.Instance;
			if (instance != null && instance.CheckCurrentScreen(EEftScreenType.Reconnect))
			{
				instance.CloseAllScreensForced();
			}
			if (baseLocalGame_0 != null)
			{
				baseLocalGame_0.CleanUp();
				baseLocalGame_0.Status = GameStatus.Stopped;
			}
			if (MonoBehaviourSingleton<BetterAudio>.Instance != null)
			{
				MonoBehaviourSingleton<BetterAudio>.Instance.FadeOutVolumeAfterRaid();
			}
			baseLocalGame_0.GameEnd(profileId, exitStatus, exitName, delay).HandleExceptions();
		}
	}

	private static ManualLogSource _logger;

	private System.Func<LocalPlayer, EftGamePlayerOwner> _func_1;

	private FikaPlayer _localPlayer;

	private readonly RaidSaveState _deathSave = new RaidSaveState();

	private float _voipDistance;

	private System.Action<EDamageType> _onLocalPlayerDied;

	private float _nextHandsRepairTime;

	private float _nextInteractionRepairTime;

	private float _stuckInteractionSince;

	internal FikaRoutinePump.RoutineHandle _sessionRoutine;

	internal bool _sessionRunReached;

	private int _handsRepairAttempts;

	private bool _handsRepairInFlight;

	private bool _nativeHandsSelectionNoted;

	private bool _handsProcessCompletedNoted;

	private float _stuckHandsSince;

	private float _nextHandsLockRepairTime;

	private int _handsLockRepairs;

	private float _nextInventoryGateCheckTime;

	private float _inventoryGateBlockedSince;

	private int _inventoryGateRepairRounds;

	internal const string BoundarySequenceStep1 = "SessionSequence step 1/3 FinishRaidSetup (pump)";

	internal const string BoundarySequenceStep2 = "SessionSequence step 2/3 CountdownScreen (pump)";

	internal const string BoundarySequenceStep2Done = "SessionSequence step 2/3 done CountdownScreen returned (pump)";

	internal const string BoundarySequenceStep3 = "SessionSequence step 3/3 native session coroutine (pump)";

	internal const string BoundaryInitSessionUI = "CoopGame.InitSessionUI (native coroutine -> managed)";

	internal const string BoundarySessionRun = "CoopGame.SessionRun (native coroutine -> managed)";

	internal const string BoundaryFixedUpdate = "CoopGame.FixedUpdate (il2cpp -> managed)";

	private bool _disconnectTeardownDone;

	public static System.Action<FikaPlayer> MainPlayerExtracted { get; set; }

	public BaseGameController GameController { get; set; }

	public ExitStatus ExitStatus { get; set; }

	public string ExitLocation { get; set; }

	public System.Collections.Generic.List<int> ExtractedPlayers { get; } = new System.Collections.Generic.List<int>();

	public ESeason Season
	{
		get
		{
			return GameController.Season;
		}
		set
		{
			GameController.Season = value;
		}
	}

	public SeasonsSettings SeasonsSettings
	{
		get
		{
			return GameController.SeasonsSettings;
		}
		set
		{
			GameController.SeasonsSettings = value;
		}
	}

	public EftGamePlayerOwner DiagnosticPlayerOwner => _playerOwner;

	internal string MatchingStatusText { get; private set; }

	public CoopGame(nint pointer)
		: base(pointer)
	{
		ClassInjector.InvokeBaseConstructor<BaseLocalGame<EftGamePlayerOwner>>(this, System.Array.Empty<object>());
	}

	public CoopGame()
		: this(ClassInjector.DerivedConstructorPointer<CoopGame>())
	{
		ClassInjector.DerivedConstructorBody(this);
	}

	internal static CoopGame Create(IInputTree inputTree, Profile profile, GameWorld gameWorld, GameDateTime backendDateTime, InsuranceCompany insurance, GameUI gameUI, LocationSettings.Location location, TimeAndWeatherSettings timeAndWeather, WavesSettings wavesSettings, EDateTime dateTime, Callback<ExitStatus, Il2CppSystem.TimeSpan, ClientMetrics> callback, float fixedDeltaTime, EUpdateQueue updateQueue, IEftSession backEndSession, System.TimeSpan sessionTime, ClientMetricsEvents metricsEvents, ClientMetricsCollector metricsCollector, LocalRaidSettings localRaidSettings, RaidSettings raidSettings)
	{
		_logger = BepInEx.Logging.Logger.CreateLogSource("CoopGame");
		FikaSingleton<IFikaNetworkManager>.Instance.RaidSide = localRaidSettings.playerSide;
		GameDateTime gameDateTime = backendDateTime;
		int hour = 0;
		int minute = 0;
		string source = "none";
		bool flag = FikaPlugin.Instance.Settings.HonorMapFixedTime.Value && !FikaBackendUtils.IsScavLateJoin && !FikaBackendUtils.IsTransit && MapFixedTime.TryGet(location.Id, out hour, out minute, out source);
		int num = (flag ? hour : timeAndWeather.HourOfDay);
		string t = (flag ? (hour.ToString("D2") + ":" + minute.ToString("D2") + " (" + source + ")") : "none");
		ManualLogSource logger = _logger;
		BepInExInfoLogInterpolatedStringHandler bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(93, 8, out var isEnabled);
		if (isEnabled)
		{
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral("Raid time: hourOfDay=");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(num);
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral(" ");
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral("(");
			BepInExInfoLogInterpolatedStringHandler bepInExInfoLogInterpolatedStringHandler2 = bepInExInfoLogInterpolatedStringHandler;
			string t2;
			if (flag)
			{
				t2 = "map fixed time";
			}
			else
			{
				t2 = ((num == -1) ? "current world time" : "custom");
			}
			bepInExInfoLogInterpolatedStringHandler2.AppendFormatted(t2);
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral("), ");
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral("server=");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(FikaBackendUtils.IsServer);
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral(", scav=");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(FikaBackendUtils.IsScav);
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral(", ");
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral("worldHour=");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(backendDateTime.StatedGameDateTime.Hour);
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral(", ");
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral("fixed=");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(t);
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral(", playerHourOfDay=");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(timeAndWeather.HourOfDay);
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral(", ");
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral("isRandomTime=");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(timeAndWeather.IsRandomTime);
		}
		logger.LogInfo(bepInExInfoLogInterpolatedStringHandler);
		if (flag)
		{
			ManualLogSource logger2 = _logger;
			bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(87, 3, out isEnabled);
			if (isEnabled)
			{
				bepInExInfoLogInterpolatedStringHandler.AppendLiteral("[MapFixedTime] ");
				bepInExInfoLogInterpolatedStringHandler.AppendFormatted(location.Id);
				bepInExInfoLogInterpolatedStringHandler.AppendLiteral(" carries a fixed clock time: using ");
				bepInExInfoLogInterpolatedStringHandler.AppendFormatted(t);
				bepInExInfoLogInterpolatedStringHandler.AppendLiteral(" and ignoring ");
				bepInExInfoLogInterpolatedStringHandler.AppendLiteral("the player's hourOfDay=");
				bepInExInfoLogInterpolatedStringHandler.AppendFormatted(timeAndWeather.HourOfDay);
			}
			logger2.LogInfo(bepInExInfoLogInterpolatedStringHandler);
		}
		if (num != -1)
		{
			Il2CppSystem.DateTime statedGameDateTime = backendDateTime.StatedGameDateTime;
			Il2CppSystem.DateTime gameDateTime2 = new Il2CppSystem.DateTime(statedGameDateTime.Year, statedGameDateTime.Month, statedGameDateTime.Day, num, statedGameDateTime.Minute, statedGameDateTime.Second, statedGameDateTime.Millisecond);
			gameDateTime = new GameDateTime(backendDateTime.StatedRealDateTime, gameDateTime2, backendDateTime.TimeFactor);
			gameDateTime.Reset(gameDateTime2);
			dateTime = EDateTime.CURR;
		}
		CoopGame coopGame = NativeCoopGameFactory.Create(inputTree, profile, gameWorld, gameDateTime, insurance, gameUI, location, timeAndWeather, wavesSettings, dateTime, callback, fixedDeltaTime, updateQueue, backEndSession, new Il2CppSystem.Nullable<Il2CppSystem.TimeSpan>(sessionTime.ToNative()), metricsEvents, metricsCollector, localRaidSettings);
		coopGame.GameController = (FikaBackendUtils.IsServer ? ((BaseGameController)new HostGameController(coopGame, updateQueue, gameWorld, backEndSession, location, wavesSettings, coopGame.GameDateTime)) : ((BaseGameController)new ClientGameController(coopGame, updateQueue, gameWorld, backEndSession)));
		coopGame.GameController.Location = location;
		float num2 = (int)FikaGlobals.VOIPHandler.PushToTalkSettings.HearingDistance;
		coopGame._voipDistance = num2 * num2 + 9f;
		ClientHearingTable.Instance = coopGame;
		if (coopGame.GameController.IsServer)
		{
			gameWorld.World.RegisterNetworkInteractionObjects();
		}
		if (timeAndWeather.TimeFlowType != ETimeFlowType.x1)
		{
			float num3 = timeAndWeather.TimeFlowType.ToTimeFlow();
			coopGame.GameWorld.GameDateTime.TimeFactor = num3;
			ManualLogSource logger3 = _logger;
			bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(24, 1, out isEnabled);
			if (isEnabled)
			{
				bepInExInfoLogInterpolatedStringHandler.AppendLiteral("Using custom time flow: ");
				bepInExInfoLogInterpolatedStringHandler.AppendFormatted(num3);
			}
			logger3.LogInfo(bepInExInfoLogInterpolatedStringHandler);
		}
		if (FikaBackendUtils.CustomRaidSettings.UseCustomWeather && coopGame.GameController.IsServer)
		{
			_logger.LogInfo("Custom weather enabled, initializing curves");
			if (coopGame.GameController is HostGameController hostGameController)
			{
				hostGameController.SetupCustomWeather(timeAndWeather);
			}
		}
		SetupGamePlayerOwnerHandler setupGamePlayerOwnerHandler = new SetupGamePlayerOwnerHandler(inputTree, insurance, backEndSession, gameUI, coopGame, location);
		coopGame._func_1 = setupGamePlayerOwnerHandler.HandleSetup;
		FikaSingleton<IFikaGame>.Create(coopGame);
		FikaEventDispatcher.DispatchEvent(new FikaGameCreatedEvent(coopGame));
		EndByExitTrigerScenario component = coopGame.GetComponent<EndByExitTrigerScenario>();
		EndByTimerScenario component2 = coopGame.GetComponent<EndByTimerScenario>();
		if (component != null)
		{
			UnityEngine.Object.Destroy(component);
		}
		if (component2 != null)
		{
			UnityEngine.Object.Destroy(component2);
		}
		coopGame.GameController.TimeManager = FikaTimeManager.Create(coopGame);
		coopGame.GameController.RaidSettings = raidSettings;
		coopGame.GameController.ThrownGrenades = new System.Collections.Generic.List<ThrowWeap>();
		return coopGame;
	}

	public override void SetMatchmakerStatus(EMatchingStage stage, Il2CppSystem.Nullable<float> progress = null)
	{
		MatchingStatusText = null;
		InvokeMatchingStatusChanged(stage, progress ?? new Il2CppSystem.Nullable<float>());
	}

	public void SetMatchmakerStatus(string status, float? progress = null)
	{
		MatchingStatusText = status;
		InvokeMatchingStatusChanged(EMatchingStage.SynchronizationWithOtherPlayers, progress.HasValue ? new Il2CppSystem.Nullable<float>(progress.Value) : new Il2CppSystem.Nullable<float>());
	}

	public override IEnumerator InitSessionUI()
	{
		return NativeRoutines.Completed();
	}

	public override Il2CppSystem.Threading.Tasks.Task<LocalPlayer> PlayerFactory(GameWorld gameWorld, int playerId, Vector3 position, Quaternion rotation, string layerName, string prefix, EPointOfView pointOfView, Profile profile, bool aiControl, EUpdateQueue updateQueue, Player.EUpdateMode armsUpdateMode, Player.EUpdateMode bodyUpdateMode, CharacterControllerSpawner.Mode characterControllerMode, Il2CppSystem.Func<float> getSensitivity, Il2CppSystem.Func<float> getAimingSensitivity, IStatisticsManager statisticsManager, IEftSession session, ELocalMode localMode)
	{
		return NativeTask.FromManaged(MainThreadDispatcher.RunAsync(() => CreatePlayerManaged(gameWorld, playerId, position, rotation, layerName, prefix, pointOfView, profile, aiControl, updateQueue, armsUpdateMode, bodyUpdateMode, characterControllerMode, () => getSensitivity.Invoke(), () => getAimingSensitivity.Invoke(), statisticsManager, session, localMode)));
	}

	private async System.Threading.Tasks.Task<LocalPlayer> CreatePlayerManaged(GameWorld gameWorld, int playerId, Vector3 position, Quaternion rotation, string layerName, string prefix, EPointOfView pointOfView, Profile profile, bool aiControl, EUpdateQueue updateQueue, Player.EUpdateMode armsUpdateMode, Player.EUpdateMode bodyUpdateMode, CharacterControllerSpawner.Mode characterControllerMode, System.Func<float> getSensitivity, System.Func<float> getAimingSensitivity, IStatisticsManager statisticsManager, IEftSession session, ELocalMode localMode)
	{
		if (!TransitController.IsTransit(profile.Id, out int _))
		{
			profile.SetSpawnedInSession(value: false);
		}
		FikaPlayer fikaPlayer = await FikaPlayer.Create(gameWorld, playerId, position, rotation, "Player", "Main_", EPointOfView.FirstPerson, profile, aiControl: false, UpdateQueue, armsUpdateMode, Player.EUpdateMode.Auto, AppEnvironment.Config.CharacterController.ClientPlayerMode, getSensitivity, getAimingSensitivity, statisticsManager, new ClientViewFilter(), session, playerId, FikaSingleton<IFikaNetworkManager>.Instance.StrictInventorySync);
		fikaPlayer.Location = Location.Id;
		CoopHandler coopHandler = GameController.CoopHandler;
		if (coopHandler == null)
		{
			_logger.LogError("PlayerFactory: CoopHandler was null!");
			throw new System.InvalidOperationException("CoopHandler was missing during CoopGame init");
		}
		if (GameController.RaidSettings.MetabolismDisabled)
		{
			fikaPlayer.HealthController.DisableMetabolism();
			FikaNotifications.DisplayMessageNotification("F_Client_MetabolismDisabled".Localized(), ENotificationDurationType.Default, ENotificationIconType.Alert);
		}
		coopHandler.Players.Add(fikaPlayer.NetId, fikaPlayer);
		coopHandler.HumanPlayers.Add(fikaPlayer);
		fikaPlayer.SetupMainPlayer();
		await FikaRequestHandler.UpdatePlayerSpawn(new PlayerSpawnRequest(FikaBackendUtils.Profile.ProfileId, FikaBackendUtils.GroupId));
		fikaPlayer.SpawnPoint = GameController.SpawnPoint;
		await NetManagerUtils.SetupGameVariables(fikaPlayer);
		coopHandler.RecordCharacterSyncIdentity(fikaPlayer.NetId, fikaPlayer.Profile,
			fikaPlayer.InventoryController.CurrentId, fikaPlayer.InventoryController.NextOperationId);
		if (!GameController.IsServer)
		{
			AnnounceCharacter(fikaPlayer);
		}
		else
		{
			FikaGlobals.LogInfo($"Not announcing a character: isServer={GameController.IsServer}, scavLateJoin={FikaBackendUtils.IsScavLateJoin}", "CreatePlayerManaged");
		}
		_logger.LogInfo("Adding debug component...");
		GameController.CreateDebugComponent();
		return fikaPlayer;
	}

	private System.Action StopFromCancel(Player myPlayer)
	{
		StopFromCancel(myPlayer.ProfileId, ExitStatus.Runner);
		FikaRequestHandler.RaidLeave(new PlayerLeftRequest(FikaBackendUtils.Profile.ProfileId));
		return null;
	}

	public async System.Threading.Tasks.Task InitPlayer(BotControllerSettings botsSettings)
	{
		base.Status = GameStatus.Running;
		UnityEngine.Random.InitState((int)DateTimeExtensions.Now.Ticks);
		if (!GameController.IsServer && GameController is ClientGameController clientGameController)
		{
			await clientGameController.WaitForHostToLoad();
		}
		_logger.LogInfo("Creating CoopHandler");
		await GameController.SetupCoopHandler(this);
		GameWorld gameWorld = Singleton<GameWorld>.Instance;
		gameWorld.LocationId = Location.Id;
		ManualLogSource logger = _logger;
		BepInExInfoLogInterpolatedStringHandler bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(48, 3, out var isEnabled);
		if (isEnabled)
		{
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral("Initializing Exfils: Id ");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(Location.Id);
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral(", Exits: ");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(Location.exits?.Length ?? 0);
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral(", SecretExits: ");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(Location.SecretExits?.Length ?? 0);
		}
		logger.LogInfo(bepInExInfoLogInterpolatedStringHandler);
		ExfiltrationController.Instance.InitAllExfiltrationPoints(Location._Id, Location.exits, Location.SecretExits, !GameController.IsServer, Location.DisabledScavExits);
		FikaExfilManager.ExpandExitCapacity(GameController.IsServer);
		ManualLogSource logger2 = _logger;
		bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(10, 1, out isEnabled);
		if (isEnabled)
		{
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral("Location: ");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(Location.Name);
		}
		logger2.LogInfo(bepInExInfoLogInterpolatedStringHandler);
		GlobalConfiguration instance = Singleton<GlobalConfiguration>.Instance;
		GameController.InitShellingController(instance, gameWorld, Location);
		GameController.InitHalloweenEvent(instance, gameWorld, Location);
		GameController.InitBTRController(instance, gameWorld, Location);
		if (FikaPlugin.Instance.Settings.EnableTransits)
		{
			GameController.InitializeTransitSystem(gameWorld, instance, Profile, _raidSettings, Location);
		}
		GameController.InitializeRunddans(instance, gameWorld, Location);
		GameController.InitializeKolotun(instance, gameWorld, Location);
		if (GameController.IsServer)
		{
			FikaSingleton<FikaServer>.Instance.RaidInitialized = true;
		}
		gameWorld.ClientBroadcastSyncController = new ClientBroadcastSyncController();
		try
		{
			GameController.InitCutsceneControllers(gameWorld);
		}
		catch (System.Exception ex)
		{
			_logger.LogError("InitCutsceneControllers failed: " + ex.GetType().Name + ": " + ex.Message);
		}
		ApplicationConfig config = AppEnvironment.Config;
		if (config.FixedFrameRate > 0f)
		{
			FixedDeltaTime = 1f / config.FixedFrameRate;
		}
		try
		{
			LocalPlayer localPlayer = (await CreateLocalPlayer()) ?? throw new System.NullReferenceException("InitPlayer: Player was null!");
			_players.Add(localPlayer.ProfileId, localPlayer);
			_playerOwner = _func_1(localPlayer);
			RegisterNativePlayerWithWorld(gameWorld, localPlayer);
			PlayerCameraController.Create(_playerOwner.Player);
			CameraManager.Instance.SetOcclusionCullingEnabled(new Il2CppSystem.Nullable<bool>(Location.OcculsionCullingEnabled));
			CameraManager.Instance.IsActive = false;
			FikaSingleton<IFikaNetworkManager>.Instance.CreateFikaChat();
		}
		catch (System.Exception ex2)
		{
			ManualLogSource logger3 = _logger;
			BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(12, 1, out isEnabled);
			if (isEnabled)
			{
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral("InitPlayer: ");
				bepInExErrorLogInterpolatedStringHandler.AppendFormatted(ex2.Message);
			}
			logger3.LogError(bepInExErrorLogInterpolatedStringHandler);
			throw;
		}
		await GameController.WaitForHostToStart();
		LocationSettings.Location location = _raidSettings.selectedLocation;
		await GameController.InitializeLoot(location);
		await SpawnLoot(location).AsManaged();
		GameController.CoopHandler.ShouldSync = true;
		await GameController.StartBotSystemsAndCountdown(botsSettings, gameWorld);
		EnsurePlayerOwnerReady();
		RepairLocalHands(force: true);
		if (GameController.IsServer)
		{
			Singleton<IBotGame>.Instance.BotsController.CoversData.Patrols.RestoreLoot(Location.Loot, LocationScene.GetAllObjects<LootableContainer>());
			ServerAirdropManager serverAirdropManager = new ServerAirdropManager
			{
				AirdropParameters = Location.airdropParameters
			};
			serverAirdropManager.Init(true);
			GameWorld instance2 = Singleton<GameWorld>.Instance;
			if ((object)instance2 != null)
			{
				ClientGameWorld? clientGameWorld = instance2.TryCast<ClientGameWorld>();
				if ((object)clientGameWorld != null)
				{
					clientGameWorld.ClientSynchronizableObjectLogicProcessor.ServerAirdropManager = serverAirdropManager;
				}
			}
			GameWorld.SynchronizableObjectLogicProcessor.AirdropDataSender = FikaSingleton<FikaServer>.Instance;
		}
		await PrepareSession().AsManaged();
		EnsurePlayerOwnerReady();
		RepairLocalHands(force: true);
		EnsureRaidCameraActive();
		FikaEventDispatcher.DispatchEvent(new GameWorldStartedEvent(GameWorld));
	}

	private static void EnsureRaidCameraActive()
	{
		try
		{
			if (!CameraManager.Exist)
			{
				return;
			}
			ICameraManager instance = CameraManager.Instance;
			if (instance == null || instance.IsActive)
			{
				return;
			}
			instance.IsActive = true;
			instance.Blur(isActive: false, 0f);
			CameraManagerMono cameraManagerMono = instance.TryCast<CameraManagerMono>();
			CameraManagerRs cameraManagerRs = ((cameraManagerMono == null) ? instance.TryCast<CameraManagerRs>() : null);
			if (cameraManagerMono != null)
			{
				cameraManagerMono.SetZBlur(enable: false);
				InventoryBlur blur = cameraManagerMono._blur;
				if (blur != null)
				{
					blur.Disable();
					blur._value = 0f;
					blur.enabled = false;
				}
			}
			else if (cameraManagerRs != null)
			{
				cameraManagerRs.SetZBlur(enable: false);
				RenderStackStructure.ImageEffects.InventoryBlurStructure.InventoryBlur blur2 = cameraManagerRs._blur;
				if (blur2 != null)
				{
					blur2.Disable();
					blur2._value = 0f;
					blur2.IsEnabled = false;
				}
			}
			FikaGlobals.LogWarning("[RaidCamera] the camera manager was inactive after the raid start; re-activated it", "EnsureRaidCameraActive");
		}
		catch (System.Exception ex)
		{
			FikaGlobals.LogWarning("[RaidCamera] could not re-activate the camera manager: " + ex.Message, "EnsureRaidCameraActive");
		}
	}

	public void RepairLocalHands(bool force = false)
	{
		bool isEnabled = _localPlayer == null || (UnityEngine.Object)(object)_playerOwner == null;
		if (!isEnabled)
		{
			GameStatus status = Status;
			bool flag = ((status == GameStatus.Running || status == GameStatus.Started) ? true : false);
			isEnabled = !flag;
		}
		if (isEnabled || _localPlayer.Downed || !_localPlayer.HealthController.IsAlive || _playerOwner.State != EFT.PlayerOwner.EState.Started)
		{
			return;
		}
		if (_localPlayer.HandsController?.TryCast<Player.EmptyHandsController>() == null)
		{
			NoteNativeHandsSelection();
			NoteNativeHandsProcessCompleted();
		}
		else
		{
			if (!force && Time.time < _nextHandsRepairTime)
			{
				return;
			}
			_nextHandsRepairTime = Time.time + 0.5f;
			if (!_handsRepairInFlight && _handsRepairAttempts < 8)
			{
				_handsRepairAttempts++;
				ManualLogSource logger = _logger;
				BepInExInfoLogInterpolatedStringHandler bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(41, 3, out isEnabled);
				if (isEnabled)
				{
					bepInExInfoLogInterpolatedStringHandler.AppendLiteral("RepairLocalHands attempt ");
					bepInExInfoLogInterpolatedStringHandler.AppendFormatted(_handsRepairAttempts);
					bepInExInfoLogInterpolatedStringHandler.AppendLiteral(": owner=");
					bepInExInfoLogInterpolatedStringHandler.AppendFormatted(_playerOwner.State);
					bepInExInfoLogInterpolatedStringHandler.AppendLiteral(", hands=");
					bepInExInfoLogInterpolatedStringHandler.AppendFormatted(_localPlayer.HandsController?.GetType().FullName);
				}
				logger.LogInfo(bepInExInfoLogInterpolatedStringHandler);
				RestoreFirstAvailableItem("RepairLocalHands");
			}
		}
	}

	private void NoteNativeHandsSelection()
	{
		if (_nativeHandsSelectionNoted)
		{
			return;
		}
		_nativeHandsSelectionNoted = true;
		bool isEnabled;
		try
		{
			Player.AbstractHandsController handsController = _localPlayer.HandsController;
			ManualLogSource logger = _logger;
			BepInExInfoLogInterpolatedStringHandler bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(83, 4, out isEnabled);
			if (isEnabled)
			{
				bepInExInfoLogInterpolatedStringHandler.AppendLiteral("[HandsRepair] native hands selection completed: hands=");
				bepInExInfoLogInterpolatedStringHandler.AppendFormatted(handsController?.GetType().FullName);
				bepInExInfoLogInterpolatedStringHandler.AppendLiteral(", ");
				bepInExInfoLogInterpolatedStringHandler.AppendLiteral("item=");
				bepInExInfoLogInterpolatedStringHandler.AppendFormatted(handsController?.Item?.Id);
				bepInExInfoLogInterpolatedStringHandler.AppendLiteral(", process=");
				bepInExInfoLogInterpolatedStringHandler.AppendFormatted(_localPlayer.ProcessStatus);
				bepInExInfoLogInterpolatedStringHandler.AppendLiteral(", ");
				bepInExInfoLogInterpolatedStringHandler.AppendLiteral("operation=");
				bepInExInfoLogInterpolatedStringHandler.AppendFormatted(DescribeHandsOperation(handsController));
			}
			logger.LogInfo(bepInExInfoLogInterpolatedStringHandler);
		}
		catch (System.Exception ex)
		{
			ManualLogSource logger2 = _logger;
			BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(64, 1, out isEnabled);
			if (isEnabled)
			{
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral("[HandsRepair] could not describe the selected hands controller: ");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(ex.Message);
			}
			logger2.LogWarning(bepInExWarningLogInterpolatedStringHandler);
		}
	}

	private void NoteNativeHandsProcessCompleted()
	{
		if (!_handsProcessCompletedNoted && _localPlayer.ProcessStatus == Player.EProcessStatus.None)
		{
			_handsProcessCompletedNoted = true;
			Player.AbstractHandsController handsController = _localPlayer.HandsController;
			ManualLogSource logger = _logger;
			BepInExInfoLogInterpolatedStringHandler bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(74, 4, out var isEnabled);
			if (isEnabled)
			{
				bepInExInfoLogInterpolatedStringHandler.AppendLiteral("[HandsRepair] hands process completed: hands=");
				bepInExInfoLogInterpolatedStringHandler.AppendFormatted(handsController?.GetType().FullName);
				bepInExInfoLogInterpolatedStringHandler.AppendLiteral(", ");
				bepInExInfoLogInterpolatedStringHandler.AppendLiteral("item=");
				bepInExInfoLogInterpolatedStringHandler.AppendFormatted(handsController?.Item?.Id);
				bepInExInfoLogInterpolatedStringHandler.AppendLiteral(", process=");
				bepInExInfoLogInterpolatedStringHandler.AppendFormatted(_localPlayer.ProcessStatus);
				bepInExInfoLogInterpolatedStringHandler.AppendLiteral(", ");
				bepInExInfoLogInterpolatedStringHandler.AppendLiteral("operation=");
				bepInExInfoLogInterpolatedStringHandler.AppendFormatted(DescribeHandsOperation(handsController));
			}
			logger.LogInfo(bepInExInfoLogInterpolatedStringHandler);
		}
	}

	private static string DescribeHandsOperation(Player.AbstractHandsController hands)
	{
		try
		{
			Player.ObjectInHandsOperation objectInHandsOperation = hands?.TryCast<Player.ItemHandsController>()?.CurrentHandsOperation;
			return (objectInHandsOperation == null) ? "<null>" : objectInHandsOperation.GetIl2CppType().Name;
		}
		catch (System.Exception ex)
		{
			return "unreadable (" + ex.GetType().Name + ")";
		}
	}

	private void RestoreFirstAvailableItem(string tag, bool includeMelee = false)
	{
		if (_handsRepairInFlight)
		{
			return;
		}
		_handsRepairInFlight = true;
		bool isEnabled;
		try
		{
			BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler;
			if (_localPlayer.ProcessStatus != Player.EProcessStatus.None)
			{
				ManualLogSource logger = _logger;
				bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(64, 2, out isEnabled);
				if (isEnabled)
				{
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(tag);
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral(" clearing the hands process status ");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(_localPlayer.ProcessStatus);
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral(" left by an unfinished switch");
				}
				logger.LogWarning(bepInExWarningLogInterpolatedStringHandler);
				_localPlayer.ProcessStatus = Player.EProcessStatus.None;
			}
			Weapon weapon = FindFirstEquippedWeapon(out var source);
			if (weapon != null)
			{
				ManualLogSource logger2 = _logger;
				BepInExInfoLogInterpolatedStringHandler bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(26, 4, out isEnabled);
				if (isEnabled)
				{
					bepInExInfoLogInterpolatedStringHandler.AppendFormatted(tag);
					bepInExInfoLogInterpolatedStringHandler.AppendLiteral(" selected weapon ");
					bepInExInfoLogInterpolatedStringHandler.AppendFormatted(weapon.Id);
					bepInExInfoLogInterpolatedStringHandler.AppendLiteral(" (");
					bepInExInfoLogInterpolatedStringHandler.AppendFormatted(weapon.GetType().FullName);
					bepInExInfoLogInterpolatedStringHandler.AppendLiteral(") from ");
					bepInExInfoLogInterpolatedStringHandler.AppendFormatted(source);
				}
				logger2.LogInfo(bepInExInfoLogInterpolatedStringHandler);
				_localPlayer.Proceed(weapon, null, scheduled: false);
				return;
			}
			if (includeMelee)
			{
				KnifeComponent knifeComponent = FindEquipment(out var _)?.GetSlot(EquipmentSlot.Scabbard)?.ContainedItem?.GetItemComponent<KnifeComponent>();
				if (knifeComponent != null)
				{
					ManualLogSource logger3 = _logger;
					bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(52, 2, out isEnabled);
					if (isEnabled)
					{
						bepInExWarningLogInterpolatedStringHandler.AppendFormatted(tag);
						bepInExWarningLogInterpolatedStringHandler.AppendLiteral(" found no firearm, falling back to the melee weapon ");
						bepInExWarningLogInterpolatedStringHandler.AppendFormatted(knifeComponent.Item.Id);
					}
					logger3.LogWarning(bepInExWarningLogInterpolatedStringHandler);
					_localPlayer.Proceed(knifeComponent, (Callback<IKnifeController>)null, false);
					return;
				}
			}
			ManualLogSource logger4 = _logger;
			bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(69, 2, out isEnabled);
			if (isEnabled)
			{
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(tag);
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral(" found no weapon in FirstPrimaryWeapon/SecondPrimaryWeapon/Holster [");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(DescribeWeaponSlots());
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral("]");
			}
			logger4.LogWarning(bepInExWarningLogInterpolatedStringHandler);
		}
		catch (System.Exception ex)
		{
			ManualLogSource logger5 = _logger;
			BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(9, 2, out isEnabled);
			if (isEnabled)
			{
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(tag);
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral(" failed: ");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(ex.Message);
			}
			logger5.LogWarning(bepInExWarningLogInterpolatedStringHandler);
		}
		finally
		{
			_handsRepairInFlight = false;
		}
	}

	public void RepairLocalInteractionState()
	{
		Player localPlayer = _localPlayer;
		GameStatus status = Status;
		bool raidRunning = ((status == GameStatus.Running || status == GameStatus.Started) ? true : false);
		GroundLootPickup.TickPickupModeWatchdog(localPlayer, raidRunning);
		if (_localPlayer == null || (UnityEngine.Object)(object)_playerOwner == null)
		{
			return;
		}
		status = Status;
		raidRunning = ((status == GameStatus.Running || status == GameStatus.Started) ? true : false);
		if (!raidRunning)
		{
			return;
		}
		if (_localPlayer.Downed || !_localPlayer.HealthController.IsAlive)
		{
			_stuckInteractionSince = 0f;
			_stuckHandsSince = 0f;
			return;
		}
		try
		{
			RepairHandsLock();
		}
		catch (System.Exception ex)
		{
			if (Time.time >= _nextHandsLockRepairTime)
			{
				_nextHandsLockRepairTime = Time.time + 8f;
				ManualLogSource logger = _logger;
				BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(31, 1, out raidRunning);
				if (raidRunning)
				{
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("[HandsRepair] watchdog failed: ");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(ex.Message);
				}
				logger.LogWarning(bepInExWarningLogInterpolatedStringHandler);
			}
		}
		if (Time.time < _nextInteractionRepairTime)
		{
			return;
		}
		_nextInteractionRepairTime = Time.time + 1f;
		MovementContext movementContext = _localPlayer.MovementContext;
		if (movementContext?.CurrentState == null)
		{
			return;
		}
		NativeInteractionRelease.WatchLostInteractionSchedule(_localPlayer, (_localPlayer.InventoryController?.TryCast<BaseInventoryController>()?.PendingOperationCount).GetValueOrDefault(), Time.time);
		float num = movementContext.CurrentState.Name switch
		{
			EPlayerState.Pickup => 5f, 
			EPlayerState.Plant => 20f, 
			_ => 0f, 
		};
		if (num <= 0f)
		{
			_stuckInteractionSince = 0f;
		}
		else if (_stuckInteractionSince == 0f)
		{
			_stuckInteractionSince = Time.time;
		}
		else if (!(Time.time - _stuckInteractionSince < num))
		{
			EPlayerState ePlayerState = movementContext.CurrentState.Name;
			float heldForSeconds = Time.time - _stuckInteractionSince;
			_stuckInteractionSince = 0f;
			GroundLootPickup.DiagnoseStuckState(movementContext, ePlayerState, heldForSeconds);
			GroundLootPickup.NoteStuckPickup(_localPlayer, ePlayerState, heldForSeconds);
			PickupContinuationRepair.TryRepair(_localPlayer, movementContext, ePlayerState, heldForSeconds);
			ManualLogSource logger2 = _logger;
			BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(86, 2, out raidRunning);
			if (raidRunning)
			{
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Local player stayed in ");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(ePlayerState);
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral(" for more than ");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(num);
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral(" seconds; releasing the native interaction state");
			}
			logger2.LogWarning(bepInExWarningLogInterpolatedStringHandler);
			NativeInteractionRelease.Release(_localPlayer, "stuck-pickup-state");
		}
	}

	public void RepairLocalInventoryState()
	{
		if (_localPlayer == null || (UnityEngine.Object)(object)_playerOwner == null)
		{
			return;
		}
		GameStatus status = Status;
		bool flag = ((status == GameStatus.Running || status == GameStatus.Started) ? true : false);
		if (!flag || _localPlayer.Downed || !_localPlayer.HealthController.IsAlive)
		{
			ResetInventoryGateWatch();
		}
		else
		{
			if (Time.time < _nextInventoryGateCheckTime)
			{
				return;
			}
			_nextInventoryGateCheckTime = Time.time + 1f;
			BaseInventoryController baseInventoryController = _localPlayer.InventoryController?.TryCast<BaseInventoryController>();
			if ((object)baseInventoryController == null)
			{
				return;
			}
			if (HasConsumableInHands())
			{
				ResetInventoryGateWatch();
				return;
			}
			int num = baseInventoryController.CountStaleServerCallbacks();
			if (num > 0)
			{
				baseInventoryController.RepairBlockedInventory($"waiting for {num} server callback(s) that no handler owns", escalate: false);
				ResetInventoryGateWatch();
				return;
			}
			bool num2 = HasInventoryScreenOpen() || baseInventoryController.HadGateRefusalWithin(60f);
			bool flag2 = baseInventoryController.IsInventoryGateLocked || baseInventoryController.IsChangingWeaponState;
			EPlayerState? ePlayerState = _localPlayer.MovementContext?.CurrentState?.Name;
			bool flag3 = ePlayerState.HasValue && ePlayerState == EPlayerState.Idle;
			if (!num2 || !flag2 || !flag3)
			{
				ResetInventoryGateWatch();
			}
			else if (_inventoryGateBlockedSince == 0f)
			{
				_inventoryGateBlockedSince = Time.time;
			}
			else if (!(Time.time - _inventoryGateBlockedSince < 6f))
			{
				_inventoryGateBlockedSince = Time.time;
				_inventoryGateRepairRounds++;
				baseInventoryController.RepairBlockedInventory($"gate closed for {6f}s while idle (locked={baseInventoryController.IsInventoryGateLocked}, changingWeapon={baseInventoryController.IsChangingWeaponState}, pendingHandlers={baseInventoryController.PendingOperationCount})", _inventoryGateRepairRounds > 1);
			}
		}
	}

	private void ResetInventoryGateWatch()
	{
		_inventoryGateBlockedSince = 0f;
		_inventoryGateRepairRounds = 0;
	}

	private bool HasConsumableInHands()
	{
		try
		{
			Player.AbstractHandsController handsController = _localPlayer.HandsController;
			if (handsController == null)
			{
				return false;
			}
			return handsController.TryCast<Player.MedsController>() != null || handsController.TryCast<Player.UsableItemController>() != null;
		}
		catch (System.Exception ex)
		{
			FikaGlobals.LogWarning("[InventoryRepair] reading the hands controller failed: " + ex.Message, "HasConsumableInHands");
			return false;
		}
	}

	private static bool HasInventoryScreenOpen()
	{
		try
		{
			return EftScreenManager.Instance?.CheckCurrentScreen(EEftScreenType.Inventory) ?? false;
		}
		catch (System.Exception ex)
		{
			FikaGlobals.LogWarning("[InventoryRepair] reading the current screen failed: " + ex.Message, "HasInventoryScreenOpen");
			return false;
		}
	}

	private void RepairHandsLock()
	{
		Player.AbstractHandsController handsController = _localPlayer.HandsController;
		bool flag = handsController == null || handsController.Pointer == System.IntPtr.Zero;
		bool flag2 = !flag && handsController.Destroyed;
		bool flag3 = !flag && !flag2 && IsTransitionalHandsController(handsController);
		Player.EProcessStatus processStatus = _localPlayer.ProcessStatus;
		bool flag4 = processStatus != Player.EProcessStatus.None;
		bool flag5 = _localPlayer.PendingProceedCallbacks > 0;
		float num;
		if (flag4 | flag | flag2)
		{
			num = 4f;
		}
		else if (flag3)
		{
			num = 6f;
		}
		else
		{
			if (!flag5)
			{
				_stuckHandsSince = 0f;
				return;
			}
			num = 5f;
		}
		if (_stuckHandsSince == 0f)
		{
			_stuckHandsSince = Time.time;
			return;
		}
		float num2 = Time.time - _stuckHandsSince;
		if (num2 < num || Time.time < _nextHandsLockRepairTime)
		{
			return;
		}
		_stuckHandsSince = 0f;
		_nextHandsLockRepairTime = Time.time + 8f;
		_handsLockRepairs++;
		InventoryController inventoryController = _localPlayer.InventoryController;
		Player.PlayerInventoryController playerInventoryController = inventoryController?.TryCast<Player.PlayerInventoryController>();
		string t = (flag ? "null" : handsController.GetType().Name);
		ManualLogSource logger = _logger;
		BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(164, 10, out var isEnabled);
		if (isEnabled)
		{
			bepInExWarningLogInterpolatedStringHandler.AppendLiteral("[HandsRepair] attempt ");
			bepInExWarningLogInterpolatedStringHandler.AppendFormatted(_handsLockRepairs);
			bepInExWarningLogInterpolatedStringHandler.AppendLiteral(": the local hands stayed locked for ");
			bepInExWarningLogInterpolatedStringHandler.AppendFormatted(num2, "F1");
			bepInExWarningLogInterpolatedStringHandler.AppendLiteral("s (process=");
			bepInExWarningLogInterpolatedStringHandler.AppendFormatted(processStatus);
			bepInExWarningLogInterpolatedStringHandler.AppendLiteral(", hands=");
			bepInExWarningLogInterpolatedStringHandler.AppendFormatted(t);
			bepInExWarningLogInterpolatedStringHandler.AppendFormatted(flag2 ? ", destroyed" : string.Empty);
			bepInExWarningLogInterpolatedStringHandler.AppendFormatted(flag3 ? ", transitional" : string.Empty);
			bepInExWarningLogInterpolatedStringHandler.AppendLiteral(", ");
			bepInExWarningLogInterpolatedStringHandler.AppendLiteral("operation=");
			bepInExWarningLogInterpolatedStringHandler.AppendFormatted(DescribeHandsOperation(handsController));
			bepInExWarningLogInterpolatedStringHandler.AppendLiteral(", ");
			bepInExWarningLogInterpolatedStringHandler.AppendLiteral("inventoryLocked=");
			bepInExWarningLogInterpolatedStringHandler.AppendFormatted(playerInventoryController?.Locked);
			bepInExWarningLogInterpolatedStringHandler.AppendLiteral(", ");
			bepInExWarningLogInterpolatedStringHandler.AppendLiteral("inventoryBlocked=");
			bepInExWarningLogInterpolatedStringHandler.AppendFormatted(inventoryController?.IsInventoryBlocked());
			bepInExWarningLogInterpolatedStringHandler.AppendLiteral(", ");
			bepInExWarningLogInterpolatedStringHandler.AppendLiteral("pendingProceedCallbacks=");
			bepInExWarningLogInterpolatedStringHandler.AppendFormatted(_localPlayer.PendingProceedCallbacks);
			bepInExWarningLogInterpolatedStringHandler.AppendLiteral("); releasing");
		}
		logger.LogWarning(bepInExWarningLogInterpolatedStringHandler);
		TryHandsRepairStep("process status", () =>
		{
			if (_localPlayer.ProcessStatus != Player.EProcessStatus.None)
			{
				_localPlayer.ProcessStatus = Player.EProcessStatus.None;
			}
		});
		TryHandsRepairStep("inventory lock", () =>
		{
			if (playerInventoryController != null && playerInventoryController.Locked)
			{
				playerInventoryController.Locked = false;
			}
		});
		TryHandsRepairStep("callback expiry", () =>
		{
			int num3 = _localPlayer.ExpireStaleProceedCallbacks(5f);
			if (num3 > 0)
			{
				ManualLogSource logger2 = _logger;
				BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler2 = new BepInExWarningLogInterpolatedStringHandler(66, 1, out var isEnabled2);
				if (isEnabled2)
				{
					bepInExWarningLogInterpolatedStringHandler2.AppendLiteral("[HandsRepair] dropped ");
					bepInExWarningLogInterpolatedStringHandler2.AppendFormatted(num3);
					bepInExWarningLogInterpolatedStringHandler2.AppendLiteral(" proceed callback(s) the host never answered");
				}
				logger2.LogWarning(bepInExWarningLogInterpolatedStringHandler2);
			}
		});
		if (flag | flag2 | flag3)
		{
			TryHandsRepairStep("interaction release", () =>
			{
				NativeInteractionRelease.Release(_localPlayer, "hands-lock");
			});
			RestoreFirstAvailableItem("[HandsRepair]", includeMelee: true);
		}
	}

	private static bool IsTransitionalHandsController(Player.AbstractHandsController hands)
	{
		if (!(hands.TryCast<Player.QuickKnifeKickController>() != null) && !(hands.TryCast<Player.QuickGrenadeThrowHandsController>() != null))
		{
			return hands.TryCast<Player.QuickUseItemController>() != null;
		}
		return true;
	}

	private void TryHandsRepairStep(string step, System.Action action)
	{
		try
		{
			action();
		}
		catch (System.Exception ex)
		{
			ManualLogSource logger = _logger;
			BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(23, 2, out var isEnabled);
			if (isEnabled)
			{
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral("[HandsRepair] ");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(step);
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral(" failed: ");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(ex.Message);
			}
			logger.LogWarning(bepInExWarningLogInterpolatedStringHandler);
		}
	}

	private Weapon FindFirstEquippedWeapon(out string source)
	{
		InventoryEquipment inventoryEquipment = FindEquipment(out source);
		foreach (EquipmentSlot weaponSlot in FikaGlobals.WeaponSlots)
		{
			Weapon weapon = (inventoryEquipment?.GetSlot(weaponSlot)?.ContainedItem)?.TryCast<Weapon>();
			if (weapon != null && _localPlayer.IsItemCanBeEquipped(weapon))
			{
				return weapon;
			}
		}
		return null;
	}

	private InventoryEquipment FindEquipment(out string source)
	{
		try
		{
			InventoryEquipment inventoryEquipment = _localPlayer.InventoryController?.Inventory?.Equipment;
			if (inventoryEquipment != null)
			{
				source = "InventoryController.Inventory";
				return inventoryEquipment;
			}
		}
		catch (System.Exception ex)
		{
			FikaGlobals.LogWarning("[HandsRepair] reading InventoryController.Inventory failed: " + ex.Message, "FindEquipment");
		}
		source = "Player.Equipment";
		return _localPlayer.Equipment;
	}

	private string DescribeWeaponSlots()
	{
		InventoryEquipment inventoryEquipment = FindEquipment(out var source);
		StringBuilder stringBuilder = new StringBuilder("source=").Append(source);
		if (inventoryEquipment == null)
		{
			return stringBuilder.Append(", equipment=null").ToString();
		}
		foreach (EquipmentSlot weaponSlot in FikaGlobals.WeaponSlots)
		{
			stringBuilder.Append(", ").Append(weaponSlot).Append('=');
			try
			{
				Item item = inventoryEquipment.GetSlot(weaponSlot)?.ContainedItem;
				if (item == null)
				{
					stringBuilder.Append("empty");
					continue;
				}
				stringBuilder.Append(item.Id).Append(" (").Append(item.GetIl2CppType().FullName)
					.Append(", ");
				Weapon weapon = item.TryCast<Weapon>();
				string value;
				if (weapon == null)
				{
					value = "not-a-weapon";
				}
				else
				{
					value = (_localPlayer.IsItemCanBeEquipped(weapon) ? "selectable" : "gate-refused");
				}
				stringBuilder.Append(value);
				stringBuilder.Append(')');
			}
			catch (System.Exception ex)
			{
				stringBuilder.Append("read-failed: ").Append(ex.Message);
			}
		}
		return stringBuilder.ToString();
	}

	private async System.Threading.Tasks.Task<LocalPlayer> CreateLocalPlayer()
	{
		base.Status = GameStatus.Running;
		int num = FikaSingleton<IFikaNetworkManager>.Instance.NetId;
		Player.EUpdateMode eupdateMode = Player.EUpdateMode.Auto;
		if (AppEnvironment.Config.UseHandsFastAnimator)
		{
			eupdateMode = Player.EUpdateMode.Manual;
		}
		if (GameController.IsServer)
		{
			GameController.CreateSpawnSystem(Profile);
		}
		else
		{
			await GameController.ReceiveSpawnPoint(Profile);
			if (string.IsNullOrEmpty(GameController.InfiltrationPoint))
			{
				_logger.LogError("InfiltrationPoint was null after retrieving it from the server!");
				GameController.CreateSpawnSystem(Profile);
			}
			ClientGameController clientGameController = (ClientGameController)GameController;
			await clientGameController.InitInteractables();
			await clientGameController.InitExfils();
		}
		GameController.ExfilManager = gameObject.AddComponent<FikaExfilManager>();
		bool isEnabled;
		if (!FikaBackendUtils.IsTransit && !TransitController.IsTransit(Profile.Id, out int _) && Profile.Side != EPlayerSide.Savage && Profile.Info.Level >= Location.MinPlayerLvlAccessKeys)
		{
			Il2CppSystem.Collections.Generic.IReadOnlyDictionary<string, int> accessRequirements = Location.GetAccessRequirements(EGameMode.Pve, FikaBackendUtils.IsTransit ? LocationSettings.Location.EAccessUsageType.Transit : LocationSettings.Location.EAccessUsageType.Menu);
			Il2CppSystem.Collections.Generic.IEnumerable<Item> playerItems = Profile.Inventory.GetPlayerItems(EPlayerItems.Equipment);
			if (accessRequirements != null && accessRequirements.Count > 0 && playerItems != null && !LocationAccessRequirementsUtility.TryConsumeAccessRequirement(playerItems, accessRequirements, null))
			{
				ManualLogSource logger = _logger;
				BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(40, 1, out isEnabled);
				if (isEnabled)
				{
					bepInExErrorLogInterpolatedStringHandler.AppendLiteral("Unable to consume entry requirement for ");
					bepInExErrorLogInterpolatedStringHandler.AppendFormatted(Location.Id);
				}
				logger.LogError(bepInExErrorLogInterpolatedStringHandler);
			}
		}
		if (FikaSingleton<IFikaNetworkManager>.Instance.AllowVOIP)
		{
			_logger.LogInfo("VOIP enabled, initializing...");
			try
			{
				await FikaSingleton<IFikaNetworkManager>.Instance.InitializeVOIP();
			}
			catch (System.Exception ex)
			{
				ManualLogSource logger2 = _logger;
				BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(49, 1, out isEnabled);
				if (isEnabled)
				{
					bepInExErrorLogInterpolatedStringHandler.AppendLiteral("There was an error initializing the VOIP module: ");
					bepInExErrorLogInterpolatedStringHandler.AppendFormatted(ex.Message);
				}
				logger2.LogError(bepInExErrorLogInterpolatedStringHandler);
			}
		}
		IStatisticsManager statisticsManager = new ClientStatisticsManager();
		Vector3 spawnPosition = GameController.GetSpawnPosition();
		Quaternion spawnRotation = GameController.GetSpawnRotation();
		LocalPlayer localPlayer;
		try
		{
			if (Profile.Side != EPlayerSide.Savage)
			{
				GenerateNewDogTagId();
			}
			else if (Profile.Side == EPlayerSide.Savage && FikaBackendUtils.IsHeadless)
			{
				Profile.Info.Nickname = Profile.Info.Nickname.Insert(0, "headless_");
			}
			localPlayer = await CreatePlayerManaged(GameWorld, num, spawnPosition, spawnRotation, "Player", "", EPointOfView.FirstPerson, Profile, aiControl: false, UpdateQueue, eupdateMode, Player.EUpdateMode.Auto, AppEnvironment.Config.CharacterController.ClientPlayerMode, FikaGlobals.GetLocalPlayerSensitivity, FikaGlobals.GetLocalPlayerAimingSensitivity, statisticsManager, _backEnd, _raidSettings?.mode ?? ELocalMode.TRAINING);
		}
		catch (System.Exception ex2)
		{
			ManualLogSource logger3 = _logger;
			BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(19, 1, out isEnabled);
			if (isEnabled)
			{
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral("CreateLocalPlayer: ");
				bepInExErrorLogInterpolatedStringHandler.AppendFormatted(ex2.Message);
			}
			logger3.LogError(bepInExErrorLogInterpolatedStringHandler);
			throw;
		}
		if (NativeDelegates.TryBindManaged<System.Action<ExfiltrationPoint, bool>>(this, "OnEpInteraction", "CoopGame.OnEpInteraction", out var handler))
		{
			localPlayer.OnEpInteraction += handler;
		}
		_localPlayer = localPlayer.TryCast<FikaPlayer>() ?? throw new System.InvalidOperationException("Local player factory did not return a FikaPlayer");
		GameController.SetLocalPlayer(_localPlayer);
		_logger.LogInfo("Local player created");
		return localPlayer;
	}

	internal static void AnnounceCharacter(FikaPlayer fikaPlayer)
	{
		if (!(fikaPlayer == null) && !(FikaSingleton<FikaClient>.Instance == null))
		{
			SendCharacterPacket sendCharacterPacket = SendCharacterPacket.FromValue(new PlayerInfoPacket
			{
				Profile = fikaPlayer.Profile,
				ControllerId = fikaPlayer.InventoryController.CurrentId,
				FirstOperationId = fikaPlayer.InventoryController.NextOperationId
			}, fikaPlayer.HealthController.IsAlive, isAi: false, fikaPlayer.Transform.position, fikaPlayer.NetId);
			if (fikaPlayer.ActiveHealthController != null)
			{
				sendCharacterPacket.PlayerInfoPacket.HealthByteArray = fikaPlayer.ActiveHealthController.SerializeState();
			}
			if (fikaPlayer.HandsController != null)
			{
				sendCharacterPacket.PlayerInfoPacket.ControllerType = HandsControllerTypeConvert.FromController(fikaPlayer.HandsController);
				sendCharacterPacket.PlayerInfoPacket.ItemId = fikaPlayer.HandsController.Item?.Id;
				sendCharacterPacket.PlayerInfoPacket.IsStationary = fikaPlayer.MovementContext.IsStationaryWeaponInHands;
			}
			FikaGlobals.LogInfo($"Announcing our character to the host: netId={fikaPlayer.NetId}, profile={fikaPlayer.Profile.ProfileId}, scavLateJoin={FikaBackendUtils.IsScavLateJoin}", "AnnounceCharacter");
			FikaClient instance = FikaSingleton<FikaClient>.Instance;
			instance.NoteCharacterAnnounced();
			instance.SendGenericPacket(EGenericSubPacketType.SendCharacter, sendCharacterPacket, broadcast: true);
		}
	}

	internal static void ReannounceLocalCharacter()
	{
		MainThreadDispatcher.Post(() =>
		{
			if (FikaSingleton<IFikaGame>.Instance is CoopGame coopGame && !(coopGame._localPlayer == null) && !coopGame.GameController.IsServer)
			{
				AnnounceCharacter(coopGame._localPlayer);
			}
		});
	}

	private void GenerateNewDogTagId()
	{
		Item containedItem = Profile.Inventory.Equipment.GetSlot(EquipmentSlot.Dogtag).ContainedItem;
		if (containedItem != null)
		{
			containedItem._Id_k__BackingField = MongoID.Generate();
		}
		else
		{
			_logger.LogError("Could not find DogTag when generating new ID!");
		}
	}

	private async System.Threading.Tasks.Task SetStatus(LocalPlayer myPlayer, LobbyEntry.ELobbyStatus status)
	{
		await FikaRequestHandler.UpdateSetStatus(new SetStatusModel(myPlayer.ProfileId, status));
		_logger.LogInfo("Setting game status to: " + status);
	}

	public override Il2CppSystem.Threading.Tasks.Task LocalBotsControllerInitialization(BotControllerSettings controllerSettings, ISpawnSystem spawnSystem)
	{
		return NativeTask.FromManaged(MainThreadDispatcher.RunAsync(() => GameController.StartBotSystemsAndCountdown(controllerSettings, GameWorld)));
	}

	public override IEnumerator SessionRun(Il2CppSystem.Action runCallback)
	{
		SessionPump.Start(this, runCallback ?? FikaGlobals.EmptyNativeAction);
		return NativeRoutines.Completed();
	}

	public override void Spawn()
	{
		(LocalPlayer.ActiveHealthController?.TryCast<ClientHealthController>())?.Start();
		if (_onLocalPlayerDied == null)
		{
			_onLocalPlayerDied = HealthController_DiedEvent;
		}
		_playerOwner.Player.HealthController.remove_DiedEvent(_onLocalPlayerDied);
		_playerOwner.Player.HealthController.add_DiedEvent(_onLocalPlayerDied);
		_playerOwner.Init();
	}

	public override void SessionRun()
	{
		_sessionRunReached = true;
		FikaBoundaries.Run("CoopGame.SessionRun -> GameController.SetupEventsAndExfils", () =>
		{
			GameController.SetupEventsAndExfils(_playerOwner.Player);
		});
		SessionStartTime = DateTimeExtensions.Now;
	}

	public override void FixedUpdate()
	{
		FikaBoundaries.Run("CoopGame.FixedUpdate (il2cpp -> managed)", () =>
		{
			FikaRoutinePump.Instance.Tick();
		});
	}

	public void UpdateExfilPointFromServer(ExfiltrationPoint point, bool enable)
	{
		if (GameController.ExfilManager != null)
		{
			GameController.ExfilManager.UpdateExfilPointFromServer(point, enable);
		}
		else
		{
			_logger.LogError("CoopGame::UpdateExfilPointFromServer: ExfilManager was null!");
		}
	}

	public override void Dispose()
	{
		if (_sessionRoutine != null)
		{
			FikaRoutinePump.Instance.Stop(_sessionRoutine, "the game is being disposed");
			_sessionRoutine = null;
		}
		WorldLifecycle.MarkWorldTornDown("CoopGame.Dispose");
		ClientHearingTable.Instance = null;
		foreach (Player value in _players.Values)
		{
			try
			{
				if (value != null)
				{
					value.Dispose();
					FikaPoolRelease.ReturnToPool(value.gameObject, "coopgame-player-teardown");
				}
			}
			catch (System.Exception data)
			{
				_logger.LogError(data);
			}
		}
		_players.Clear();
		NativeBaseCalls.Call70(this);
	}

	public void Extract(FikaPlayer player, ExfiltrationPoint exfiltrationPoint, TransitPoint transitPoint = null)
	{
		GameController.Extract(player, exfiltrationPoint, transitPoint);
		MainPlayerExtracted?.Invoke(player);
	}

	private void HealthController_DiedEvent(EDamageType damageType)
	{
		MainThreadDispatcher.RunAsync(HandleLocalPlayerDeath).Forget();
	}

	internal void EnsurePlayerOwnerReady()
	{
		if ((UnityEngine.Object)(object)_playerOwner == null || _playerOwner.Player == null)
		{
			return;
		}
		if (_playerOwner.State == EFT.PlayerOwner.EState.None)
		{
			_playerOwner.Init();
		}
		if (_playerOwner.PlayerInputTranslator == null || _playerOwner.HandsInputTranslator == null)
		{
			_playerOwner.CreateInputTranslators();
		}
		if (_playerOwner.State != EFT.PlayerOwner.EState.Started)
		{
			_playerOwner.Run();
		}
		if (_playerOwner.InputTree != null)
		{
			if (_playerOwner.InputTree.Contains(_playerOwner))
			{
				_playerOwner.InputTree.Remove(_playerOwner);
			}
			_playerOwner.InputTree.AddWithLowPriority(_playerOwner);
		}
		if (_playerOwner.BattleUIScreenController == null)
		{
			_playerOwner.InitBattleUIScreen();
		}
		EftScreenManager instance = EftScreenManager.Instance;
		if ((object)instance == null || !instance.CheckCurrentScreen(EEftScreenType.BattleUI))
		{
			_playerOwner.ShowBattleUIScreen();
		}
		EftScreenManager instance2 = EftScreenManager.Instance;
		if ((object)instance2 != null && instance2.CheckCurrentScreen(EEftScreenType.BattleUI) && (!FikaSingleton<FreeCameraController>.Instantiated || !FikaSingleton<FreeCameraController>.Instance.IsScriptActive))
		{
			GamePlayerOwner.SetIgnoreInput(ignore: false, EIgnoreInputSource.Common);
		}
	}

	private static void RegisterNativePlayerWithWorld(GameWorld gameWorld, Player player)
	{
		if (gameWorld == null || player == null)
		{
			return;
		}
		bool isEnabled;
		try
		{
			gameWorld.RegisterGameOwner(player);
		}
		catch (System.Exception ex)
		{
			ManualLogSource logger = _logger;
			if (logger != null)
			{
				BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(26, 1, out isEnabled);
				if (isEnabled)
				{
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("RegisterGameOwner failed: ");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(ex.Message);
				}
				logger.LogWarning(bepInExWarningLogInterpolatedStringHandler);
			}
		}
		try
		{
			Il2CppSystem.Collections.Generic.List<IPlayer> registeredPlayers = gameWorld.RegisteredPlayers;
			bool flag = false;
			if (registeredPlayers != null)
			{
				for (int i = 0; i < registeredPlayers.Count; i++)
				{
					IPlayer player2 = registeredPlayers[i];
					if (player2 != null && player2.Pointer == player.Pointer)
					{
						flag = true;
						break;
					}
				}
			}
			if (!flag)
			{
				gameWorld.RegisterPlayer(player);
			}
		}
		catch (System.Exception ex2)
		{
			ManualLogSource logger = _logger;
			if (logger != null)
			{
				BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(23, 1, out isEnabled);
				if (isEnabled)
				{
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("RegisterPlayer failed: ");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(ex2.Message);
				}
				logger.LogWarning(bepInExWarningLogInterpolatedStringHandler);
			}
		}
	}

	private async System.Threading.Tasks.Task HandleLocalPlayerDeath()
	{
		Player player = _playerOwner.Player;
		if (player.TryCast<FikaPlayer>()?.FikaQuests is ClientSharedQuestController clientSharedQuestController)
		{
			clientSharedQuestController.ToggleQuestSharing(state: false);
		}
		if (GameController.TimeManager != null)
		{
			UnityEngine.Object.Destroy(GameController.TimeManager);
		}
		if (FikaUiPanels.CanDrive((Component)(object)GameUi.TimerPanel, "CoopGame.HandleLocalPlayerDeath.TimerPanel.Close"))
		{
			GameUi.TimerPanel.Close();
		}
		player.HealthController.remove_DiedEvent(_onLocalPlayerDied);
		PlayerOwner.Stop();
		ExitStatus = ExitStatus.Killed;
		ExitLocation = string.Empty;
		if (!FikaPlugin.Instance.Settings.ForceSaveOnDeath)
		{
			return;
		}
		FikaPlayer fikaPlayer = player.TryCast<FikaPlayer>();
		if ((object)fikaPlayer != null)
		{
			await _deathSave.SaveOnce(() => SavePlayer(fikaPlayer, ExitStatus, string.Empty, fromDeath: true));
		}
	}

	public override void Stop(string profileId, ExitStatus exitStatus, string exitName, float delay = 0f)
	{
		if (FikaFinalMissionDirector.DeferStop || Status == GameStatus.Stopping || Status == GameStatus.Stopped)
		{
			return;
		}
		FikaPlayer? fikaPlayer = Singleton<GameWorld>.Instance?.MainPlayer?.TryCast<FikaPlayer>();
		(fikaPlayer?.InventoryController?.TryCast<ClientInventoryController>())?.SyncInventoryToProfile();
		RaidEndProfile.Capture(Profile);
		FikaEventDispatcher.DispatchEvent(new FikaGameEndedEvent(GameController.IsServer, exitStatus, exitName));
		if (exitStatus < ExitStatus.Transit)
		{
			FikaBackendUtils.IsTransit = false;
		}
		if (FikaBackendUtils.IsTransit)
		{
			TransitSettings transitData = FikaBackendUtils.TransitData;
			transitData.transitionType = ELocationTransition.Common;
			transitData.transitionCount++;
			transitData.visitedLocations = new Il2CppStringArray(transitData.visitedLocations.Append(Location.Id).ToArray());
			FikaBackendUtils.TransitData = transitData;
		}
		else
		{
			FikaBackendUtils.ResetTransitData();
		}
		ToggleDebug(enabled: false);
		GameController.DestroyDebugComponent();
		if ((object)fikaPlayer == null)
		{
			throw new System.InvalidOperationException("Main player was unavailable while stopping the raid");
		}
		FikaPlayer fikaPlayer2 = fikaPlayer;
		fikaPlayer2.PacketSender.DestroyThis();
		if (fikaPlayer2.Side != EPlayerSide.Savage && fikaPlayer2.Equipment.GetSlot(EquipmentSlot.Dogtag).ContainedItem != null && ItemManipulator.Remove(fikaPlayer2.Equipment.GetSlot(EquipmentSlot.Dogtag).ContainedItem, fikaPlayer2.InventoryController).Error != null)
		{
			_logger.LogError("Error removing dog tag!");
		}
		if (!fikaPlayer2.ActiveHealthController.IsAlive && exitStatus == ExitStatus.Survived)
		{
			exitStatus = ExitStatus.Killed;
		}
		Il2CppSystem.Nullable<Il2CppSystem.TimeSpan> nullable = NativeNullable<Il2CppSystem.TimeSpan>.Read(GameTimer, "<SessionTime>k__BackingField");
		if (!ExtractedPlayers.Contains(fikaPlayer2.NetId) && nullable.HasValue && GameTimer.PastTime >= nullable.Value)
		{
			exitStatus = ExitStatus.MissingInAction;
		}
		if (GameController.IsServer && GameController is HostGameController hostGameController)
		{
			hostGameController.StopBotsSystem(fromCancel: false);
		}
		int num = 0;
		bool isEnabled;
		if (GameController.CoopHandler != null)
		{
			FikaPlayer[] array = GameController.CoopHandler.Players.Values.ToArray();
			foreach (FikaPlayer fikaPlayer3 in array)
			{
				if (fikaPlayer3 == null || fikaPlayer3.IsYourPlayer)
				{
					continue;
				}
				try
				{
					fikaPlayer3.Dispose();
					FikaPoolRelease.ReturnToPool(fikaPlayer3.gameObject, "coopgame-player-teardown");
				}
				catch (System.Exception t)
				{
					ManualLogSource logger = _logger;
					BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(43, 2, out isEnabled);
					if (isEnabled)
					{
						bepInExErrorLogInterpolatedStringHandler.AppendLiteral("There was an error disposing of player [");
						bepInExErrorLogInterpolatedStringHandler.AppendFormatted(fikaPlayer3.Profile.GetCorrectedNickname());
						bepInExErrorLogInterpolatedStringHandler.AppendLiteral("]: ");
						bepInExErrorLogInterpolatedStringHandler.AppendFormatted(t);
					}
					logger.LogError(bepInExErrorLogInterpolatedStringHandler);
					num++;
				}
			}
		}
		else
		{
			_logger.LogError("Could not find CoopHandler!");
		}
		if (num > 0)
		{
			NotificationManager.DisplayWarningNotification($"Failed to dispose of {num} players/bots. Please check your log files and restart the client after this raid.");
			ManualLogSource logger2 = _logger;
			BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(35, 1, out isEnabled);
			if (isEnabled)
			{
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral("Failed to dispose of ");
				bepInExErrorLogInterpolatedStringHandler.AppendFormatted(num);
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral(" players/bots.");
			}
			logger2.LogError(bepInExErrorLogInterpolatedStringHandler);
		}
		if (!FikaBackendUtils.IsTransit)
		{
			UnityEngine.Object.Destroy(GameController.CoopHandler);
		}
		ExitManager exitManager = new ExitManager
		{
			baseLocalGame_0 = this,
			profileId = profileId,
			exitStatus = exitStatus,
			exitName = exitName,
			delay = delay
		};
		GameUI instance = MonoBehaviourSingleton<GameUI>.Instance;
		GameController.ExfilManager.Stop();
		base.Status = GameStatus.Stopping;
		GameTimer.TryStop();
		if (FikaUiPanels.CanDrive((Component)(object)instance.TimerPanel, "CoopGame.Stop.TimerPanel.Close"))
		{
			instance.TimerPanel.Close();
		}
		if (EnvironmentManager.Instance != null)
		{
			EnvironmentManager.Instance.Stop();
		}
		MonoBehaviourSingleton<PreloaderUI>.Instance.StartBlackScreenShow(1f, 1f, (System.Action)exitManager.ExitOverride);
		AppEnvironment.Config.UseSpiritPlayer = false;
	}

	private async System.Threading.Tasks.Task SavePlayer(FikaPlayer player, ExitStatus exitStatus, string exitName, bool fromDeath)
	{
		TarkovApplication.Exist(out var application);
		application?.ResetGameOverSaveStatus();
		if (fromDeath)
		{
			player.Profile.EftStats.LastPlayerState = null;
			player.StatisticsManager.EndStatisticsSession(exitStatus, PastTime);
			player.CheckAndResetControllers(exitStatus, PastTime, Location.Id, exitName);
		}
		Il2CppSystem.TimeSpan value = DateTimeExtensions.Now - SessionStartTime;
		(player.InventoryController?.TryCast<ClientInventoryController>())?.SyncInventoryToProfile();
		if (!fromDeath)
		{
			SyncHealthToProfile();
		}
		SessionResult results = new SessionResult
		{
			profile = new ProfileDescriptor(Profile, FikaGlobals.SearchControllerSerializer).ToUnparsedData(),
			result = exitStatus,
			killerId = _playerOwner.Player.KillerId,
			killerAid = _playerOwner.Player.KillerAccountId,
			exitName = exitName,
			inSession = true,
			favorite = (Profile.Info.Side == EPlayerSide.Savage),
			playTime = (int)value.ToManaged().Duration().TotalSeconds,
			ProfileId = Profile.Id
		};
		player.InventoryController?.TryCast<ClientInventoryController>();
		Il2CppSystem.Collections.Generic.Dictionary<string, Il2CppReferenceArray<FlatItem>> transferItems = GetOwnSentItems(player.ProfileId).ToDictionary((System.Collections.Generic.KeyValuePair<string, FlatItem[]> pair) => pair.Key, (System.Collections.Generic.KeyValuePair<string, FlatItem[]> pair) => new Il2CppReferenceArray<FlatItem>(pair.Value)).ToNativeDictionary();
		await _backEnd.LocalRaidEnded(_raidSettings, results, GetLostInsuredItems(), transferItems).AsManaged();
		if (application != null)
		{
			application.GameOverSaveStatusReceived = true;
		}
	}

	private void SyncHealthToProfile()
	{
		try
		{
			Player player = (((UnityEngine.Object)(object)_playerOwner != null) ? _playerOwner.Player : null);
			if (player == null)
			{
				FikaGlobals.LogWarning("[Health] 撤离写回跳过：本地玩家为空", "SyncHealthToProfile");
				return;
			}
			ActiveHealthController activeHealthController = player.ActiveHealthController;
			if (activeHealthController == null)
			{
				FikaGlobals.LogWarning("[Health] 撤离写回跳过：本地血量控制器为空", "SyncHealthToProfile");
				return;
			}
			Profile.HealthInfo healthInfo = activeHealthController.Store();
			if (healthInfo == null)
			{
				FikaGlobals.LogWarning("[Health] 撤离写回跳过：Store() 返回空", "SyncHealthToProfile");
				return;
			}
			Profile profile = Profile;
			if (profile == null)
			{
				FikaGlobals.LogWarning("[Health] 撤离写回跳过：档案为空", "SyncHealthToProfile");
				return;
			}
			Profile.HealthInfo health = profile.Health;
			if (health == null)
			{
				FikaGlobals.LogWarning("[Health] 撤离写回跳过：档案里没有血量对象", "SyncHealthToProfile");
				return;
			}
			if (healthInfo.Hydration != null && health.Hydration != null)
			{
				health.Hydration.Current = healthInfo.Hydration.Current;
			}
			if (healthInfo.Energy != null && health.Energy != null)
			{
				health.Energy.Current = healthInfo.Energy.Current;
			}
			FikaGlobals.LogInfo($"[Health] 撤离写回档案: 水分={health.Hydration?.Current:F1} 能量={health.Energy?.Current:F1}", "SyncHealthToProfile");
		}
		catch (System.Exception ex)
		{
			FikaGlobals.LogError("[Health] 撤离写回失败(已忽略): " + ex.Message, "SyncHealthToProfile");
		}
	}

	public System.Collections.Generic.Dictionary<string, FlatItem[]> GetOwnSentItems(string profileId)
	{
		GameWorld instance = Singleton<GameWorld>.Instance;
		System.Collections.Generic.Dictionary<string, FlatItem[]> dictionary = new System.Collections.Generic.Dictionary<string, FlatItem[]>();
		BtrController btrController = instance.BtrController;
		if (btrController?.TransferItemsController.Stash != null)
		{
			Stash stash = btrController.TransferItemsController.Stash;
			string key = stash.Id + "_btr";
			foreach (IContainer container in stash.Containers)
			{
				if (container.ID == profileId && !dictionary.ContainsKey(key))
				{
					dictionary.Add(key, Singleton<ItemFactory>.Instance.TreeToFlatItems(container.Items));
					break;
				}
			}
		}
		if (TransitController.Exist<TransitController>(out var transitController) && !(transitController == null) && transitController.TransferItemsController?.Stash != null)
		{
			Stash stash2 = transitController.TransferItemsController.Stash;
			string key2 = stash2.Id + "_transit";
			foreach (IContainer container2 in stash2.Containers)
			{
				if (container2.ID == profileId && !dictionary.ContainsKey(key2))
				{
					dictionary.Add(key2, Singleton<ItemFactory>.Instance.TreeToFlatItems(container2.Items));
					break;
				}
			}
		}
		return dictionary;
	}

	public void StopFromCancel(string profileId, ExitStatus exitStatus)
	{
		RaidEndProfile.Clear();
		if (exitStatus < ExitStatus.Transit)
		{
			FikaBackendUtils.IsTransit = false;
		}
		_logger.LogWarning("Game init was cancelled!");
		FikaPlayer fikaPlayer = Singleton<GameWorld>.Instance?.MainPlayer?.TryCast<FikaPlayer>();
		if (fikaPlayer == null)
		{
			_logger.LogWarning("Game init cancellation had no Fika main player");
			return;
		}
		fikaPlayer.PacketSender.DestroyThis();
		if (fikaPlayer.Side != EPlayerSide.Savage && fikaPlayer.Equipment.GetSlot(EquipmentSlot.Dogtag).ContainedItem != null && ItemManipulator.Remove(fikaPlayer.Equipment.GetSlot(EquipmentSlot.Dogtag).ContainedItem, fikaPlayer.InventoryController).Error != null)
		{
			_logger.LogWarning("StopFromError: Error removing dog tag!");
		}
		FikaRequestHandler.RaidLeave(new PlayerLeftRequest(FikaBackendUtils.Profile.ProfileId));
		if (GameController.CoopHandler != null)
		{
			FikaPlayer[] array = GameController.CoopHandler.Players.Values.ToArray();
			foreach (FikaPlayer fikaPlayer2 in array)
			{
				if (!(fikaPlayer2 == null))
				{
					fikaPlayer2.Dispose();
					FikaPoolRelease.ReturnToPool(fikaPlayer2.gameObject, "coopgame-player-teardown");
				}
			}
			GameController.CoopHandler.Players.Clear();
		}
		else
		{
			_logger.LogError("Stop: Could not find CoopHandler!");
		}
		UnityEngine.Object.Destroy(GameController.CoopHandler);
		if (GameController.IsServer && GameController is HostGameController hostGameController)
		{
			hostGameController.StopBotsSystem(fromCancel: true);
		}
		CancelExitManager cancelExitManager = new CancelExitManager
		{
			baseLocalGame_0 = this,
			profileId = profileId,
			exitStatus = exitStatus,
			exitName = null,
			delay = 0f
		};
		GameUI instance = MonoBehaviourSingleton<GameUI>.Instance;
		if (GameController.ExfilManager != null)
		{
			GameController.ExfilManager.Stop();
		}
		base.Status = GameStatus.Stopping;
		if (GameTimer != null)
		{
			GameTimer.TryStop();
		}
		if (FikaUiPanels.CanDrive((Component)(object)instance.TimerPanel, "CoopGame.StopFromCancel.TimerPanel.Close"))
		{
			instance.TimerPanel.Close();
		}
		if (EnvironmentManager.Instance != null)
		{
			EnvironmentManager.Instance.Stop();
		}
		MonoBehaviourSingleton<PreloaderUI>.Instance.StartBlackScreenShow(1f, 1f, (System.Action)cancelExitManager.ExitOverride);
		AppEnvironment.Config.UseSpiritPlayer = false;
	}

	public void TeardownForDisconnect()
	{
		if (_disconnectTeardownDone)
		{
			return;
		}
		_disconnectTeardownDone = true;
		_logger.LogWarning("[Disconnect] the native LeaveRaidAfterDisconnect owns the settlement; tearing the Fika side down first (bots / coop handler / players)");
		try
		{
			RaidEndProfile.Clear();
			CoopHandler coopHandler = ((GameController != null) ? GameController.CoopHandler : null);
			if (coopHandler != null)
			{
				FikaPlayer[] array = coopHandler.Players.Values.ToArray();
				foreach (FikaPlayer fikaPlayer in array)
				{
					if (!(fikaPlayer == null))
					{
						try
						{
							fikaPlayer.Dispose();
							FikaPoolRelease.ReturnToPool(fikaPlayer.gameObject, "disconnect-teardown");
						}
						catch (System.Exception ex)
						{
							_logger.LogWarning("[Disconnect] could not tear a Fika player down: " + ex.GetType().Name + ": " + ex.Message);
						}
					}
				}
				coopHandler.Players.Clear();
				UnityEngine.Object.Destroy(coopHandler);
			}
			if (GameController != null && GameController.IsServer && GameController is HostGameController hostGameController)
			{
				hostGameController.StopBotsSystem(fromCancel: true);
				_logger.LogInfo("[Disconnect] bot systems stopped before the native settlement");
			}
			if (GameController != null && GameController.ExfilManager != null)
			{
				GameController.ExfilManager.Stop();
			}
			base.Status = GameStatus.Stopping;
			if (GameTimer != null)
			{
				GameTimer.TryStop();
			}
			if (EnvironmentManager.Instance != null)
			{
				EnvironmentManager.Instance.Stop();
			}
		}
		catch (System.Exception ex2)
		{
			_logger.LogError("[Disconnect] teardown failed, the native settlement continues anyway: " + ex2.GetType().Name + ": " + ex2.Message);
		}
	}

	public void ToggleDebug(bool enabled)
	{
		GameController.ToggleDebug(enabled);
	}

	public override ClientMetrics CollectMetrics()
	{
		if (!FikaBackendUtils.IsTransit)
		{
			try
			{
				FikaRequestHandler.RaidLeave(new PlayerLeftRequest(FikaBackendUtils.Profile.ProfileId));
			}
			catch (System.Exception ex)
			{
				_logger.LogError("Unable to send RaidLeave request to server: " + ex.Message);
			}
		}
		_metricsCollector.Stop();
		return new ClientMetrics();
	}

	public override void CleanUp()
	{
		foreach (Player value in _players.Values)
		{
			try
			{
				if (value != null)
				{
					value.Dispose();
					FikaPoolRelease.ReturnToPool(value.gameObject, "coopgame-player-teardown");
				}
			}
			catch (System.Exception data)
			{
				_logger.LogError(data);
			}
		}
		_players.Clear();
		GameController.CleanUp();
		FikaRaidGate.Disarm("CoopGame.CleanUp");
		FikaBackendUtils.CleanUpVariables();
		BTRSide_Patches.Passengers.Clear();
		HostOperationWatchdog.Reset();
		WorldLifecycle.MarkWorldTornDown("CoopGame.CleanUp");
	}

	public bool IsHeard()
	{
		if (Status != GameStatus.Started)
		{
			return false;
		}
		if (_localPlayer == null)
		{
			return true;
		}
		bool flag = VoiceClient.IsTalkDetected();
		_localPlayer.TalkDateTime = (flag ? DateTimeExtensions.UtcNow.ToManaged() : default(System.DateTime));
		bool flag2;
		bool flag3;
		if (_players.Count == 1)
		{
			flag2 = true;
			flag3 = true;
		}
		else
		{
			flag2 = false;
			flag3 = false;
			Vector3 voicePos = _localPlayer.Position;
			foreach (FikaPlayer humanPlayer in GameController.CoopHandler.HumanPlayers)
			{
				if (!humanPlayer.IsYourPlayer)
				{
					Il2CppSystem.ValueTuple<bool, bool> valueTuple = humanPlayer.IsHeard(ref voicePos, _voipDistance);
					bool item = valueTuple.Item1;
					bool item2 = valueTuple.Item2;
					flag2 |= item;
					flag3 |= item2;
					if (flag2 & flag3)
					{
						break;
					}
				}
			}
		}
		VoiceClient.Blocked = !flag3;
		return flag2;
	}

	public void ReportAbuse()
	{
		_logger.LogInfo("NO");
	}
}
