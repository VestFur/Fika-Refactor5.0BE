using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BepInEx.Core.Logging.Interpolation;
using BepInEx.Logging;
using Comfort.Common;
using CommonAssets.Scripts.Game;
using EFT;
using EFT.Bots;
using EFT.Communications;
using EFT.Game.Spawning;
using EFT.Interactive;
using EFT.Interactive.SecretExfiltrations;
using EFT.UI;
using EFT.UI.Screens;
using EFT.Weather;
using Fika.Core.Main.BaseClasses;
using Fika.Core.Main.ClientClasses;
using Fika.Core.Main.FreeCamera;
using Fika.Core.Main.Players;
using Fika.Core.Main.Utils;
using Fika.Core.Networking;
using Fika.Core.Networking.Http;
using Fika.Core.Networking.LiteNetLib;
using Fika.Core.Networking.Models;
using Fika.Core.Networking.Packets;
using Fika.Core.Networking.Packets.Backend;
using Fika.Core.Networking.Packets.Generic;
using Fika.Core.Networking.Packets.Generic.SubPackets;
using Fika.Core.Networking.Packets.World;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppSystem;
using JsonType;
using UnityEngine;

namespace Fika.Core.Main.GameMode;

public class ClientGameController : BaseGameController
{
	public bool ExfiltrationReceived { get; set; }

	public bool HasReceivedLoot { get; set; }

	public bool InteractablesInitialized { get; set; }

	public ClientGameController(IFikaGame game, EUpdateQueue updateQueue, GameWorld gameWorld, IEftSession session)
		: base(game, updateQueue, gameWorld, session)
	{
	}

	public override IEnumerator WaitForHostInit(int timeBeforeDeployLocal)
	{
		Logger.LogInfo("Waiting for host init");
		_abstractGame.SetMatchmakerStatus("F_UI_WaitForHostFinishInit".Localized());
		FikaClient client = FikaSingleton<FikaClient>.Instance;
		float startedAt = Time.realtimeSinceStartup;
		int hostInitCeiling = LoadSyncGate.ClientCeilingSeconds(FikaBackendUtils.IsTransit);
		float nextReport = LoadSyncGate.ClientSilentWarnSeconds;
		WaitForEndOfFrame waitForEndOfFrame = new WaitForEndOfFrame();
		do
		{
			yield return waitForEndOfFrame;
			if (!client.HostReady)
			{
				NetPeer serverConnection = client.ServerConnection;
				if (serverConnection == null || serverConnection.ConnectionState != ConnectionState.Connected)
				{
					throw new System.InvalidOperationException("Connection to the raid host was lost while waiting for the host to finish its raid initialisation (HostReady). " + DescribeHostReadyWait(Time.realtimeSinceStartup - startedAt));
				}
				float num = Time.realtimeSinceStartup - startedAt;
				if (num >= (float)hostInitCeiling)
				{
					throw new System.InvalidOperationException("This client waited " + hostInitCeiling + "s for the host to finish its raid initialisation (HostReady was never set). " + DescribeHostReadyWait(num) + " - see the [LoadSync] lines for the host's side.");
				}
				if (num >= nextReport)
				{
					nextReport = num + 15f;
					LoadSync.Warn("ClientGameController.WaitForHostInit", DescribeHostReadyWait(num) + " => the host has not set HostReady yet; the wait continues until " + hostInitCeiling + "s");
				}
			}
		}
		while (!client.HostReady);
		LootItems = null;
		Logger.LogInfo("Host init complete");
		string DescribeHostReadyWait(float elapsed)
		{
			return "stage=host-init role=client hostLoaded=" + client.HostLoaded + " hostReady=" + client.HostReady + " responses=" + client.HostResponseCount + " elapsed=" + elapsed.ToString("0") + "s, " + LoadSync.DescribePeerTraffic() + ", " + DescribeLocalProgress() + " (" + LoadSync.DescribeScreen() + ")";
		}
	}

	public override async Task WaitForHostToStart()
	{
		await base.WaitForHostToStart();
		GameObject startButton = null;
		if (FikaBackendUtils.IsHeadlessRequester || FikaPlugin.Instance.Settings.AnyoneCanStartRaid)
		{
			startButton = CreateStartButton() ?? throw new System.NullReferenceException("Start button could not be created!");
			if (FikaPlugin.Instance.Settings.DevMode.Value)
			{
				Logger.LogWarning("DevMode is enabled, skipping wait...");
				FikaNotifications.DisplayMessageNotification("DevMode enabled, starting automatically...", ENotificationDurationType.Default, ENotificationIconType.Note);
				FikaClient fikaClient = FikaSingleton<FikaClient>.Instance ?? throw new System.NullReferenceException("CreateStartButton::FikaClient was null!");
				InformationPacket packet = new InformationPacket
				{
					RequestStart = true
				};
				fikaClient.SendData(ref packet, DeliveryMethod.ReliableOrdered);
			}
		}
		FikaClient client = FikaSingleton<FikaClient>.Instance;
		InformationPacket packet2 = default;
		client.SendData(ref packet2, DeliveryMethod.ReliableOrdered);
		do
		{
			client.SendData(ref packet2, DeliveryMethod.ReliableOrdered);
			await Task.Delay(250);
		}
		while (!RaidStarted);
		if (startButton != null)
		{
			UnityEngine.Object.Destroy(startButton);
		}
	}

	public override async Task WaitForOtherPlayersToLoad()
	{
		IFikaNetworkManager networkManager = FikaSingleton<IFikaNetworkManager>.Instance;
		FikaClient client = FikaSingleton<FikaClient>.Instance;
		int initialPlayerCount = System.Math.Max(1, networkManager.PlayerAmount);
		float charactersStartedAt = Time.realtimeSinceStartup;
		int charactersCeiling = LoadSyncGate.ClientCeilingSeconds(FikaBackendUtils.IsTransit);
		float nextCharacterReport = 0f;
		float lastResponseAt = Time.realtimeSinceStartup;
		float silentSeconds = 0f;
		float nextSilentWarnSeconds = LoadSyncGate.ClientSilentWarnSeconds;
		int lastResponseCount = client.HostResponseCount;
		float nextCharacterReannounce = 5f;
		int characterReannounces = 0;
		float nextMissingCheck = 1f;
		int missingChecks = 0;
		int gateBudgetBefore = client.NetClient.MaxEventsPerPoll;
		client.NetClient.MaxEventsPerPoll = 0;
		Logger.LogWarning("[CharGate] the load gate lifts the per-frame network budget (was " + gateBudgetBefore + ") so the character packets already queued are applied now instead of frames later");
		try
		{
			do
			{
				await Task.Delay(100);
				EnsureConnected();
				int num = ExpectedHumans();
				_abstractGame.SetMatchmakerStatus("F_UI_WaitForOtherPlayers".Localized(), (num == 0) ? 1f : System.Math.Min(1f, (float)_coopHandler.AmountOfHumans / (float)num));
				if (client.HostResponseCount != lastResponseCount)
				{
					lastResponseCount = client.HostResponseCount;
					lastResponseAt = Time.realtimeSinceStartup;
					nextSilentWarnSeconds = LoadSyncGate.ClientSilentWarnSeconds;
				}
				silentSeconds = Time.realtimeSinceStartup - lastResponseAt;
				float num2 = Time.realtimeSinceStartup - charactersStartedAt;
				if (num2 >= nextCharacterReport)
				{
					nextCharacterReport = num2 + 5f;
				}
				if (_coopHandler.AmountOfHumans < num && !client.CharacterAcknowledged && num2 >= nextCharacterReannounce && characterReannounces < 12)
				{
					nextCharacterReannounce = num2 + 5f;
					characterReannounces++;
					LoadSync.Warn("ClientGameController.WaitForOtherPlayersToLoad", "the host has not acknowledged our character yet (humans=" + _coopHandler.AmountOfHumans + "/" + num + ", elapsed=" + num2.ToString("0") + "s): re-announcing it (" + characterReannounces + "/" + 12 + ")");
					CoopGame.ReannounceLocalCharacter();
				}
				if (num2 >= nextMissingCheck)
				{
					nextMissingCheck = num2 + 1f;
					List<int> list = MissingCharacterIds(networkManager.PlayerAmount, num);
					if (list.Count > 0 && client.RequestMissingCharacters(list, "load barrier stuck at " + _coopHandler.AmountOfHumans + "/" + num + " for " + num2.ToString("0") + "s"))
					{
						missingChecks++;
					}
				}
				if (silentSeconds >= LoadSyncGate.ClientSilentWarnSeconds && silentSeconds >= nextSilentWarnSeconds)
				{
					nextSilentWarnSeconds = silentSeconds + 15f;
					LoadSync.Warn("ClientGameController.WaitForOtherPlayersToLoad", DescribeCharacterWait(num, silentSeconds, num2) + " => no application-level response for " + silentSeconds.ToString("0") + "s while the transport is connected: the host's main thread is most likely loading its own copy of the raid; the wait continues until " + charactersCeiling + "s");
				}
				if (num2 >= (float)charactersCeiling)
				{
					throw new System.InvalidOperationException("This client waited " + charactersCeiling + "s for the other players' characters. " + DescribeCharacterWait(num, silentSeconds, num2) + " - see the [LoadSync] lines for the host's side of the barrier.");
				}
			}
			while (_coopHandler.AmountOfHumans < ExpectedHumans());
		}
		finally
		{
			NetManager netClient = client.NetClient;
			if (netClient != null && netClient.MaxEventsPerPoll == 0)
			{
				netClient.MaxEventsPerPoll = gateBudgetBefore;
			}
			string restoredBudget = (netClient == null) ? "unavailable (no NetClient)" : netClient.MaxEventsPerPoll.ToString();
			Logger.LogWarning("[CharGate] the load gate restores the per-frame network budget to " + restoredBudget + " (was " + gateBudgetBefore + ", humans=" + _coopHandler.AmountOfHumans + "/" + ExpectedHumans() + ")");
		}
		InformationPacket packet = new InformationPacket
		{
			ReadyPlayers = 1
		};
		client.SendData(ref packet, DeliveryMethod.ReliableOrdered);
		float readyStartedAt = Time.realtimeSinceStartup;
		int readyCeiling = LoadSyncGate.ClientCeilingSeconds(FikaBackendUtils.IsTransit);
		float nextReadyReport = 0f;
		float lastReadyResponseAt = Time.realtimeSinceStartup;
		float readySilentSeconds = 0f;
		float nextReadySilentWarnSeconds = LoadSyncGate.ClientSilentWarnSeconds;
		int lastReadyResponseCount = client.HostResponseCount;
		do
		{
			await Task.Delay(100);
			EnsureConnected();
			int num3 = ExpectedPlayers();
			_abstractGame.SetMatchmakerStatus("F_UI_WaitForOtherPlayers".Localized(), System.Math.Min(1f, (float)client.ReadyClients / (float)num3));
			if (client.HostResponseCount != lastReadyResponseCount)
			{
				lastReadyResponseCount = client.HostResponseCount;
				lastReadyResponseAt = Time.realtimeSinceStartup;
				nextReadySilentWarnSeconds = LoadSyncGate.ClientSilentWarnSeconds;
			}
			readySilentSeconds = Time.realtimeSinceStartup - lastReadyResponseAt;
			float num4 = Time.realtimeSinceStartup - readyStartedAt;
			if (num4 >= nextReadyReport)
			{
				nextReadyReport = num4 + 5f;
			}
			if (readySilentSeconds >= LoadSyncGate.ClientSilentWarnSeconds && readySilentSeconds >= nextReadySilentWarnSeconds)
			{
				nextReadySilentWarnSeconds = readySilentSeconds + 15f;
				LoadSync.Warn("ClientGameController.WaitForOtherPlayersToLoad", DescribeReadyWait(num3, readySilentSeconds, num4) + " => no application-level response for " + readySilentSeconds.ToString("0") + "s while the transport is connected; the wait continues until " + readyCeiling + "s");
			}
			if (num4 >= (float)readyCeiling)
			{
				throw new System.InvalidOperationException("This client waited " + readyCeiling + "s for the host's ready barrier. " + DescribeReadyWait(num3, readySilentSeconds, num4) + " - see the [LoadSync] lines for the host's side of the barrier.");
			}
		}
		while (client.ReadyClients < ExpectedPlayers());
		InformationPacket packet2 = new InformationPacket
		{
			RemoteNetId = client.NetId
		};
		client.SendData(ref packet2, DeliveryMethod.ReliableOrdered);
		string DescribeCharacterWait(int expectedHumans, float silentFor, float elapsed)
		{
			List<int> list2 = new List<int>();
			foreach (FikaPlayer humanPlayer in _coopHandler.HumanPlayers)
			{
				if (humanPlayer != null)
				{
					list2.Add(humanPlayer.NetId);
				}
			}
			list2.Sort();
			List<int> list3 = new List<int>();
			foreach (int key in _coopHandler.Players.Keys)
			{
				list3.Add(key);
			}
			list3.Sort();
			string text = string.Join(",", list2);
			string text2 = string.Join(",", list3);
			return "stage=characters role=client humans=" + _coopHandler.AmountOfHumans + "/" + expectedHumans + " have=[" + text + "] registered=[" + text2 + "] playerAmount=" + networkManager.PlayerAmount + " responses=" + client.HostResponseCount + " hostLoaded=" + client.HostLoaded + " hostReady=" + client.HostReady + " elapsed=" + elapsed.ToString("0") + "s, " + LoadSync.DescribePeerTraffic() + ", " + DescribeLocalProgress() + " (" + LoadSync.DescribeScreen() + ")";
		}
		string DescribeReadyWait(int expectedPlayers, float silentFor, float elapsed)
		{
			return "stage=ready role=client readyClients=" + client.ReadyClients + "/" + expectedPlayers + " playerAmount=" + networkManager.PlayerAmount + " responses=" + client.HostResponseCount + " hostLoaded=" + client.HostLoaded + " hostReady=" + client.HostReady + " elapsed=" + elapsed.ToString("0") + "s, " + LoadSync.DescribePeerTraffic() + ", " + DescribeLocalProgress() + " (" + LoadSync.DescribeScreen() + ")";
		}
		void EnsureConnected()
		{
			NetPeer serverConnection = client.ServerConnection;
			if (serverConnection == null || serverConnection.ConnectionState != ConnectionState.Connected)
			{
				throw new System.InvalidOperationException("Connection to the raid host was lost while waiting for players to load.");
			}
		}
		int ExpectedHumans()
		{
			return System.Math.Max(0, ExpectedPlayers() - (FikaBackendUtils.IsHeadlessGame ? 1 : 0));
		}
		int ExpectedPlayers()
		{
			return System.Math.Max(1, System.Math.Min(initialPlayerCount, networkManager.PlayerAmount));
		}
	}

	private static string DescribeLocalProgress()
	{
		try
		{
			LoadingScreenUI instance = LoadingScreenUI.Instance;
			return (instance == null) ? "local=absent (no screen)" : instance.DescribeLocalRow();
		}
		catch (System.Exception)
		{
			return "local=absent";
		}
	}

	private List<int> MissingCharacterIds(int playerAmount, int expectedHumans)
	{
		List<int> list = new List<int>();
		try
		{
			Dictionary<int, FikaPlayer> dictionary = _coopHandler?.Players;
			if (dictionary == null)
			{
				return list;
			}
			int num = System.Math.Max(playerAmount, expectedHumans);
			for (int i = 1; i <= num; i++)
			{
				if (!dictionary.ContainsKey(i))
				{
					list.Add(i);
				}
			}
		}
		catch (System.Exception)
		{
		}
		return list;
	}

	public override async Task GenerateWeathers()
	{
		if (WeatherController.Instance != null)
		{
			_abstractGame.SetMatchmakerStatus("F_UI_InitWeather".Localized());
			Logger.LogInfo("Generating and initializing weather...");
			await GetWeather();
			WeatherController.Instance.SetWeatherNodes(WeatherClasses);
		}
	}

	private async Task GetWeather()
	{
		RequestPacket packet = new RequestPacket
		{
			Type = ERequestSubPacketType.Weather
		};
		FikaClient client = FikaSingleton<FikaClient>.Instance;
		client.SendData(ref packet, DeliveryMethod.ReliableOrdered);
		while (!WeatherReady)
		{
			await Task.Delay(1000);
			if (!WeatherReady)
			{
				client.SendData(ref packet, DeliveryMethod.ReliableOrdered);
			}
		}
	}

	public override IEnumerator CountdownScreen(Profile profile, string profileId)
	{
		yield return base.CountdownScreen(profile, profileId);
		_localPlayer.PacketSender.Init();
	}

	public override async Task ReceiveSpawnPoint(Profile profile)
	{
		if (!CheckSpawnTogether())
		{
			Logger.LogInfo("Using random spawn points!");
			FikaNotifications.DisplayMessageNotification("F_Client_RandomSpawnPoints".Localized(), ENotificationDurationType.Default, ENotificationIconType.Alert);
			CreateSpawnSystem(profile);
			return;
		}
		_abstractGame.SetMatchmakerStatus("F_UI_RetrieveSpawnInfo".Localized());
		RequestPacket packet = new RequestPacket
		{
			Type = ERequestSubPacketType.SpawnPoint
		};
		FikaClient client = FikaSingleton<FikaClient>.Instance;
		do
		{
			client.SendData(ref packet, DeliveryMethod.ReliableOrdered);
			await Task.Delay(1000);
			if (string.IsNullOrEmpty(InfiltrationPoint))
			{
				await Task.Delay(2000);
			}
		}
		while (string.IsNullOrEmpty(InfiltrationPoint));
		ManualLogSource logger = Logger;
		BepInExInfoLogInterpolatedStringHandler bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(43, 1, out var isEnabled);
		if (isEnabled)
		{
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral("Retrieved infiltration point '");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(InfiltrationPoint);
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral("' from server");
		}
		logger.LogInfo(bepInExInfoLogInterpolatedStringHandler);
	}

	private bool CheckSpawnTogether()
	{
		if (string.Equals(RaidSettings.SelectedLocation.Id, "labyrinth", System.StringComparison.OrdinalIgnoreCase))
		{
			if (!FikaPlugin.Instance.Settings.RandomLabyrinthSpawns)
			{
				return RaidSettings.PlayersSpawnPlace == EPlayersSpawnPlace.SamePlace;
			}
			return false;
		}
		return RaidSettings.PlayersSpawnPlace == EPlayersSpawnPlace.SamePlace;
	}

	public override void CreateSpawnSystem(Profile profile)
	{
		_spawnPoints = SpawnPointsCollection.CreateFromScene(new Il2CppSystem.Nullable<Il2CppSystem.DateTime>(DateTimeExtensions.LocalDateTimeFromUnixTime(Location.UnixDateTime)), Location.SpawnPointParams);
		int spawnSafeDistance = ((Location.SpawnSafeDistanceMeters > 0) ? Location.SpawnSafeDistanceMeters : 100);
		SpawnSystemSettings settings = new SpawnSystemSettings(Location.MinDistToFreePoint, Location.MaxDistToFreePoint, Location.MaxBotPerZone, spawnSafeDistance, Location.NoGroupSpawn, Location.OneTimeSpawn);
		SpawnSystem = SpawnSystemFactory.CreateSpawnSystem(settings, (System.Func<float>)FikaGlobals.GetApplicationTime, Singleton<GameWorld>.Instance, null, _spawnPoints);
		_spawnPoint = SpawnSystem.SelectSpawnPoint(ESpawnCategory.Player, profile.Info.Side, null, null, null, null, profile.Id);
		InfiltrationPoint = (string.IsNullOrEmpty(_spawnPoint.Infiltration) ? "MissingInfiltration" : _spawnPoint.Infiltration);
		ClientSpawnPosition = _spawnPoint.Position;
		ClientSpawnRotation = _spawnPoint.Rotation;
	}

	public async Task WaitForHostToLoad()
	{
		FikaClient client = FikaSingleton<FikaClient>.Instance;
		Logger.LogInfo("Waiting for host to init");
		InformationPacket packet = default;
		float startedAt = Time.realtimeSinceStartup;
		int hostInitCeiling = LoadSyncGate.ClientCeilingSeconds(FikaBackendUtils.IsTransit);
		float nextReport = 0f;
		float lastResponseAt = Time.realtimeSinceStartup;
		float silentSeconds = 0f;
		float nextSilentWarnSeconds = LoadSyncGate.ClientSilentWarnSeconds;
		int lastResponseCount = client.HostResponseCount;
		do
		{
			_abstractGame.SetMatchmakerStatus("F_UI_WaitForHostInit".Localized());
			NetPeer serverConnection = client.ServerConnection;
			if (serverConnection == null || serverConnection.ConnectionState != ConnectionState.Connected)
			{
				throw new System.InvalidOperationException("Connection to the raid host was lost while waiting for its raid initialisation. " + DescribeHostInitWait(silentSeconds, Time.realtimeSinceStartup - startedAt));
			}
			client.SendData(ref packet, DeliveryMethod.ReliableOrdered);
			if (client.HostResponseCount != lastResponseCount)
			{
				lastResponseCount = client.HostResponseCount;
				lastResponseAt = Time.realtimeSinceStartup;
				nextSilentWarnSeconds = LoadSyncGate.ClientSilentWarnSeconds;
			}
			silentSeconds = Time.realtimeSinceStartup - lastResponseAt;
			float num = Time.realtimeSinceStartup - startedAt;
			if (num >= nextReport)
			{
				nextReport = num + 5f;
			}
			if (silentSeconds >= LoadSyncGate.ClientSilentWarnSeconds && silentSeconds >= nextSilentWarnSeconds)
			{
				nextSilentWarnSeconds = silentSeconds + 15f;
				LoadSync.Warn("ClientGameController.WaitForHostToLoad", DescribeHostInitWait(silentSeconds, num) + " => no application-level response for " + silentSeconds.ToString("0") + "s while the transport is connected; the wait continues until " + hostInitCeiling + "s");
			}
			if (num >= (float)hostInitCeiling)
			{
				throw new System.InvalidOperationException("This client waited " + hostInitCeiling + "s for the host's raid initialisation. " + DescribeHostInitWait(silentSeconds, num) + " - see the [LoadSync] lines.");
			}
			await Task.Delay(1000);
		}
		while (!client.HostLoaded);
		string DescribeHostInitWait(float silentFor, float elapsed)
		{
			return "stage=host-init role=client hostLoaded=" + client.HostLoaded + " hostReady=" + client.HostReady + " responses=" + client.HostResponseCount + " elapsed=" + elapsed.ToString("0") + "s, " + LoadSync.DescribePeerTraffic() + ", " + DescribeLocalProgress() + " (" + LoadSync.DescribeScreen() + ")";
		}
	}

	public override async Task InitializeLoot(LocationSettings.Location location)
	{
		_abstractGame.SetMatchmakerStatus("F_UI_RetrieveLoot".Localized());
		await RetrieveLootFromServer(register: true, location);
		location.Loot = LootItems;
	}

	private async Task RetrieveLootFromServer(bool register, LocationSettings.Location location)
	{
		FikaClient client = FikaSingleton<FikaClient>.Instance;
		WorldLootPacket packet = new WorldLootPacket
		{
			Data = System.Array.Empty<byte>()
		};
		do
		{
			client.SendData(ref packet, DeliveryMethod.ReliableOrdered);
			await Task.Delay(System.TimeSpan.FromSeconds(1L));
			if (!HasReceivedLoot && (LootItems == null || LootItems.Count < 1))
			{
				await Task.Delay(System.TimeSpan.FromSeconds(2L));
			}
		}
		while (!HasReceivedLoot);
		if (register)
		{
			await FikaRequestHandler.RegisterPlayer(new RegisterPlayerRequest(0, location.Id, 0));
		}
	}

	public async Task InitExfils()
	{
		_abstractGame.SetMatchmakerStatus("F_UI_RetrieveExfilData".Localized());
		FikaClient client = FikaSingleton<FikaClient>.Instance;
		RequestPacket request = new RequestPacket
		{
			Type = ERequestSubPacketType.Exfiltration
		};
		int attempts = 0;
		do
		{
			client.SendData(ref request, DeliveryMethod.ReliableOrdered);
			attempts++;
			if (attempts % 10 == 0)
			{
				FikaGlobals.LogWarning($"InitExfils: still waiting for the exfiltration data after {attempts} requests (controller={((ExfiltrationController.Instance == null) ? "null" : "ready")})", "InitExfils");
			}
			await Task.Delay(1000);
		}
		while (!ExfiltrationReceived);
	}

	public async Task InitInteractables()
	{
		_abstractGame.SetMatchmakerStatus("F_UI_RetrieveInteractables".Localized());
		FikaClient client = FikaSingleton<FikaClient>.Instance;
		InteractableInitPacket packet = new InteractableInitPacket(isRequest: true);
		do
		{
			client.SendData(ref packet, DeliveryMethod.ReliableOrdered);
			await Task.Delay(1000);
			if (!InteractablesInitialized)
			{
				await Task.Delay(2000);
			}
		}
		while (!InteractablesInitialized);
	}

	public override void SetupEventsAndExfils(Player player)
	{
		if (!(_fikaGame is CoopGame coopGame))
		{
			throw new System.NullReferenceException("Could not find CoopGame");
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
		Logger.LogInfo("[CLIENT] SpawnPosition: " + ClientSpawnPosition.ToString() + ", InfiltrationPoint: " + InfiltrationPoint);
		ExfiltrationController instance = ExfiltrationController.Instance;
		bool flag = player.Side == EPlayerSide.Savage;
		ExfiltrationController.Instance.InitSecretExfils(player);
		ExfiltrationPoint[] array;
		SecretExfiltrationPoint[] array2;
		if (flag)
		{
			instance.ScavExfiltrationClaim(player.Position, player.ProfileId, player.Profile.FenceInfo.AvailableExitsCount);
			int scavExfiltrationMask = instance.GetScavExfiltrationMask(player.ProfileId);
			array = instance.ScavExfiltrationClaim(scavExfiltrationMask, player.ProfileId);
			array2 = ExfiltrationController.Instance.GetScavSecretExits();
		}
		else
		{
			array = instance.EligiblePoints(coopGame.Profile);
			array2 = ExfiltrationController.Instance.SecretEligiblePoints();
		}
		if (FikaUiPanels.CanDrive((Component)(object)coopGame.GameUi.TimerPanel, "ClientGameController.Spawn.TimerPanel.SetTime"))
		{
			coopGame.GameUi.TimerPanel.SetTime(DateTimeExtensions.UtcNow, coopGame.Profile.Info.Side, coopGame.GameTimer.EscapeTimeSeconds(), array, array2);
		}
		FikaWorldControllers.Find<Fika.Core.Main.ClientClasses.ClientTransitController>(Singleton<GameWorld>.Instance.TransitController)?.Init();
		if (Location.EventTrapsData != null)
		{
			_gameWorld.SyncModule = new SyncModule();
		}
		ExfilManager.Run(array, array2);
		coopGame.Status = GameStatus.Started;
		ConsoleScreen.ApplyStartCommands();
	}

	public override void Extract(FikaPlayer player, ExfiltrationPoint exfiltrationPoint, TransitPoint transitPoint = null)
	{
		if (!(_fikaGame is CoopGame coopGame))
		{
			throw new System.NullReferenceException("CoopGame was missing");
		}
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
			else
			{
				Logger.LogError("Exit was transit, but could not find alreadyTransits data");
			}
		}
		if (_coopHandler != null)
		{
			try
			{
				FikaSingleton<IFikaNetworkManager>.Instance.SendGenericPacket(EGenericSubPacketType.ClientExtract, ClientExtract.FromValue(player.NetId), broadcast: true);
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
			if (FikaUiPanels.CanDrive((Component)(object)coopGame.GameUi.TimerPanel, "ClientGameController.Extract.TimerPanel.Close"))
			{
				coopGame.GameUi.TimerPanel.Close();
			}
			if (FikaPlugin.Instance.Settings.AutoExtract.Value || FikaBackendUtils.IsTransit)
			{
				coopGame.Stop(_localPlayer.ProfileId, coopGame.ExitStatus, _localPlayer.ActiveHealthController.IsAlive ? coopGame.ExitLocation : null);
			}
			return;
		}
		throw new System.NullReferenceException("Extract: CoopHandler was null!");
	}

	public override async Task StartBotSystemsAndCountdown(BotControllerSettings controllerSettings, GameWorld gameWorld)
	{
		LoadingScreenUI.Instance.UpdateAndBroadcast(80f);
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
		await WaitForOtherPlayersToLoad();
		_abstractGame.SetMatchmakerStatus("F_UI_FinishingRaidInit".Localized());
		Logger.LogInfo("All players are loaded, continuing...");
		FikaSingleton<FreeCameraController>.Create(gameWorld.gameObject.AddComponent<FreeCameraController>());
		await SetupRaidCode();
		LoadingScreenUI.Instance.UpdateAndBroadcast(85f);
		Singleton<GlobalConfiguration>.Instance.TimeBeforeDeployLocal = System.Math.Max(Singleton<GlobalConfiguration>.Instance.TimeBeforeDeployLocal, 3);
	}
}
