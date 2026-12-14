using System;
using System.Threading;
using System.Threading.Tasks;
using BepInEx.Core.Logging.Interpolation;
using BepInEx.Logging;
using Dissonance.Networking;
using Fika.Core.Bundles;
using Fika.Core.Main.Components;
using Fika.Core.Main.Players;
using Fika.Core.Main.Utils;
using Fika.Core.Modding;
using Fika.Core.Modding.Events;
using Fika.Core.Networking.Http;
using Fika.Core.Networking.LiteNetLib;
using Fika.Core.Networking.Models;
using Fika.Core.UI.Custom;
using UnityEngine;

namespace Fika.Core.Networking;

public static class NetManagerUtils
{
	public static GameObject FikaGameObject;

	private static readonly ManualLogSource _logger = BepInEx.Logging.Logger.CreateLogSource("NetManagerUtils");

	private static CancellationTokenSource _pingTokenSource;

	public static void ApplySimulationSettings(NetManager manager)
	{
		if (manager == null)
		{
			return;
		}
		FikaConfig settings = FikaPlugin.Instance.Settings;
		int num = Math.Max(0, settings.SimulatedLatencyMs.Value);
		int num2 = Math.Clamp(settings.SimulatedPacketLossPercent.Value, 0, 100);
		manager.SimulateLatency = num > 0;
		manager.SimulationMinLatency = num;
		manager.SimulationMaxLatency = num;
		manager.SimulatePacketLoss = num2 > 0;
		manager.SimulationPacketLossChance = num2;
		if (manager.SimulateLatency || manager.SimulatePacketLoss)
		{
			BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(54, 2, out var isEnabled);
			if (isEnabled)
			{
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Network simulation active: latency ");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(num);
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral(" ms, packet loss ");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(num2);
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral(" %");
			}
			_logger.LogWarning(bepInExWarningLogInterpolatedStringHandler);
		}
	}

	public static void CreateFikaGameObject()
	{
		FikaGameObject = new GameObject("FikaGameObject");
		UnityEngine.Object.DontDestroyOnLoad(FikaGameObject);
		_logger.LogInfo("FikaGameObject has been created!");
	}

	public static void CreateNetManager(bool isServer)
	{
		TrafficCounters.Reset();
		FikaChatUIScript.IsActive = false;
		if (FikaGameObject == null)
		{
			CreateFikaGameObject();
		}
		CreateLoadingScreenUI();
		if (isServer)
		{
			FikaServer instance = FikaGameObject.AddComponent<FikaServer>();
			FikaSingleton<FikaServer>.Create(instance);
			_logger.LogInfo("FikaServer has created!");
			FikaSingleton<IFikaNetworkManager>.Create(instance);
		}
		else
		{
			FikaClient instance2 = FikaGameObject.AddComponent<FikaClient>();
			FikaSingleton<FikaClient>.Create(instance2);
			_logger.LogInfo("FikaClient has created!");
			FikaSingleton<IFikaNetworkManager>.Create(instance2);
		}
	}

	public static void CreateLoadingScreenUI()
	{
		if (LoadingScreenUI.Instance != null)
		{
			LoadingScreenUI.Instance.gameObject.SetActive(value: true);
			return;
		}
		GameObject gameObject = UnityEngine.Object.Instantiate(InternalBundleLoader.Instance.GetFikaAsset(InternalBundleLoader.EFikaAsset.LoadingScreenUI), FikaGameObject.transform);
		FikaFontRepair.RepairHierarchy(gameObject);
		LoadingScreenUI.Instance = gameObject.GetComponent<LoadingScreenUI>();
	}

	public static void DisableLoadingScreenUI()
	{
		if (LoadingScreenUI.Instance != null)
		{
			LoadingScreenUI.Instance.ClearData();
			LoadingScreenUI.Instance.gameObject.SetActive(value: false);
		}
	}

	public static void DestroyLoadingScreenUI()
	{
		if (LoadingScreenUI.Instance != null)
		{
			UnityEngine.Object.Destroy(LoadingScreenUI.Instance);
			LoadingScreenUI.Instance = null;
		}
	}

	public static Task<FikaPingingClient> CreatePingingClient()
	{
		if (FikaGameObject == null)
		{
			CreateFikaGameObject();
		}
		FikaPingingClient fikaPingingClient = new FikaPingingClient();
		FikaSingleton<FikaPingingClient>.Create(fikaPingingClient);
		_logger.LogInfo("FikaPingingClient has started!");
		return Task.FromResult(fikaPingingClient);
	}

	private static void ResetSyncStateForNextRaid(bool isServer, string reason)
	{
		FikaPlugin instance = FikaPlugin.Instance;
		if (instance != null && instance.Settings?.TransitFreshSync?.Value == false)
		{
			_logger.LogWarning("[TransitSync] " + reason + ": the per-raid sync reset is switched off; the previous raid's acknowledgements and counters stay in place");
			return;
		}
		try
		{
			if (isServer)
			{
				FikaServer instance2 = FikaSingleton<FikaServer>.Instance;
				if (!(instance2 == null))
				{
					string text = instance2.ResetPerRaidSyncState(reason);
					_logger.LogWarning("[TransitSync] " + reason + " (host): sync state reset to a fresh-raid baseline (was " + text + ")");
				}
			}
			else
			{
				FikaClient instance3 = FikaSingleton<FikaClient>.Instance;
				if (!(instance3 == null))
				{
					string text2 = instance3.ResetPerRaidSyncState(reason);
					_logger.LogWarning("[TransitSync] " + reason + " (client): sync state reset to a fresh-raid baseline (was " + text2 + ")");
				}
			}
		}
		catch (Exception ex)
		{
			_logger.LogWarning("[TransitSync] " + reason + ": resetting the per-raid sync state failed: " + ex.Message);
		}
	}

	public static void DestroyNetManager(bool isServer)
	{
		NetworkUtils.ResetReaderAndWriter();
		if (isServer)
		{
			FikaSingleton<FikaServer>.Instance?.ShutdownVOIP();
		}
		else
		{
			FikaSingleton<FikaClient>.Instance?.ShutdownVOIP();
		}
		WorldLifecycle.MarkWorldTornDown(isServer ? ("NetManagerUtils.DestroyNetManager (host), transit=" + FikaBackendUtils.IsTransit) : ("NetManagerUtils.DestroyNetManager (client), transit=" + FikaBackendUtils.IsTransit));
		if (FikaBackendUtils.IsTransit)
		{
			CreateLoadingScreenUI();
			LoadingScreenUI.Instance.ReInitAfterTransit();
			FikaSingleton<IFikaNetworkManager>.Instance.CoopHandler.CleanUpForTransit();
			if (!isServer)
			{
				FikaSingleton<FikaClient>.Instance?.ArmWorldPacketQueue("transit world swap");
				FikaRaidMemory.NoteWorldSwap("DestroyNetManager: transit teardown, client world is down");
			}
			if (isServer)
			{
				FikaServer instance = FikaSingleton<FikaServer>.Instance;
				instance.HostReady = false;
				instance.RaidInitialized = false;
				instance.ResetReadyClients();
				instance.LocationReceived = false;
				ResetSyncStateForNextRaid(isServer: true, "transit world swap");
				FikaRaidMemory.NoteWorldSwap("DestroyNetManager: transit teardown, host world is down");
			}
			else
			{
				FikaClient instance2 = FikaSingleton<FikaClient>.Instance;
				instance2.HostReady = false;
				instance2.HostLoaded = false;
				instance2.ReadyClients = 0;
				ResetSyncStateForNextRaid(isServer, "transit world swap");
			}
			return;
		}
		DestroyLoadingScreenUI();
		FikaBackendUtils.ClientType = EClientType.None;
		if (!(FikaGameObject != null))
		{
			return;
		}
		if (isServer)
		{
			FikaServer instance3 = FikaSingleton<FikaServer>.Instance;
			if (instance3 == null)
			{
				_logger.LogWarning("DestroyNetManager: no FikaServer to destroy");
				return;
			}
			if (!FikaSingleton<IFikaNetworkManager>.TryRelease(instance3))
			{
				_logger.LogError("Unable to release Server from Singleton!");
			}
			try
			{
				instance3.PrintStatistics();
				instance3.NetServer.Stop();
			}
			catch (Exception ex)
			{
				_logger.LogError("DestroyNetManager: " + ex.Message);
			}
			FikaSingleton<FikaServer>.TryRelease(instance3);
			UnityEngine.Object.Destroy(instance3);
			_logger.LogInfo("Destroyed FikaServer");
			return;
		}
		FikaClient instance4 = FikaSingleton<FikaClient>.Instance;
		if (instance4 == null)
		{
			_logger.LogWarning("DestroyNetManager: no FikaClient to destroy");
			return;
		}
		if (!FikaSingleton<IFikaNetworkManager>.TryRelease(instance4))
		{
			_logger.LogError("Unable to release Client from Singleton!");
		}
		try
		{
			instance4.PrintStatistics();
			instance4.NetClient.Stop();
		}
		catch (Exception ex2)
		{
			_logger.LogError("DestroyNetManager: " + ex2.Message);
		}
		FikaSingleton<FikaClient>.TryRelease(instance4);
		UnityEngine.Object.Destroy(instance4);
		_logger.LogInfo("Destroyed FikaClient");
	}

	public static void AbortFailedJoin(bool isServer, string reason)
	{
		bool isTransit = FikaBackendUtils.IsTransit;
		try
		{
			LoadSync.Warn("NetManagerUtils.AbortFailedJoin", "aborting role=" + (isServer ? "host" : "client") + " (clientType=" + FikaBackendUtils.ClientType.ToString() + ", transit=" + isTransit + "): " + reason + " => the raid start is given up, the session is torn down");
			FikaBackendUtils.IsTransit = false;
			TransitReloadGate.Disarm("the raid start was given up (" + reason + ")");
			DisableLoadingScreenUI();
			DestroyLoadingScreenUI();
			DestroyNetManager(isServer);
		}
		catch (Exception)
		{
		}
		finally
		{
			if (FikaBackendUtils.ClientType == EClientType.Client)
			{
				FikaBackendUtils.ClientType = EClientType.None;
			}
			LoadSync.Warn("NetManagerUtils.AbortFailedJoin", "aborted: clientType=" + FikaBackendUtils.ClientType.ToString() + ", transit=" + FikaBackendUtils.IsTransit + ", connected=" + (FikaSingleton<FikaClient>.Instantiated && FikaSingleton<FikaClient>.Instance.ServerConnection != null) + " => a peer that gave up is no longer connected, so the host's pre-raid barrier cannot wait for it");
		}
	}

	public static async Task InitNetManager(bool isServer)
	{
		if (FikaGameObject != null)
		{
			if (isServer)
			{
				FikaServer server = FikaSingleton<FikaServer>.Instance;
				if (!server.Started)
				{
					await server.Init();
				}
				FikaEventDispatcher.DispatchEvent(new FikaNetworkManagerCreatedEvent(server));
				return;
			}
			FikaClient client = FikaSingleton<FikaClient>.Instance;
			if (client == null)
			{
				_logger.LogError("InitNetManager: FikaClient singleton was null!");
				throw new InvalidOperationException("The Fika client was not created before the raid started (FikaClient singleton was null).");
			}
			if (!client.Started)
			{
				await client.Init();
			}
			FikaEventDispatcher.DispatchEvent(new FikaNetworkManagerCreatedEvent(client));
			return;
		}
		_logger.LogError("InitNetManager: FikaGameObject was null!");
		throw new InvalidOperationException("The Fika game object was not created before the raid started.");
	}

	public static Task SetupGameVariables(FikaPlayer fikaPlayer)
	{
		_logger.LogInfo("Setting up game variables...");
		FikaSingleton<IFikaNetworkManager>.Instance.SetupGameVariables(fikaPlayer);
		return Task.CompletedTask;
	}

	public static void StartPinger()
	{
		_pingTokenSource = new CancellationTokenSource();
		Task.Run(() => PingBackend(_pingTokenSource.Token));
	}

	public static void StopPinger()
	{
		_pingTokenSource.Cancel();
	}

	private static async Task PingBackend(CancellationToken token)
	{
		PingRequest pingRequest = new PingRequest();
		while (!token.IsCancellationRequested)
		{
			await FikaRequestHandler.UpdatePing(pingRequest);
			await Task.Delay(TimeSpan.FromSeconds(30L));
		}
	}

	public static Task CreateCoopHandler()
	{
		if (FikaBackendUtils.IsTransit)
		{
			return Task.CompletedTask;
		}
		_logger.LogInfo("Creating CoopHandler...");
		IFikaNetworkManager instance = FikaSingleton<IFikaNetworkManager>.Instance;
		if (instance == null)
		{
			_logger.LogError("CreateCoopHandler: IFikaNetworkManager was null!");
			return Task.FromException(new InvalidOperationException("The Fika network manager was not created, so the raid could not be joined."));
		}
		if (FikaGameObject == null)
		{
			_logger.LogError("CreateCoopHandler: FikaGameObject was null!");
			return Task.FromException(new InvalidOperationException("The Fika game object was not created, so the raid could not be joined."));
		}
		CoopHandler coopHandler = (instance.CoopHandler = FikaGameObject.AddComponent<CoopHandler>());
		if (string.IsNullOrEmpty(FikaBackendUtils.GroupId))
		{
			UnityEngine.Object.Destroy(coopHandler);
			_logger.LogError("No ServerId found, deleting CoopHandler!");
			return Task.FromException(new InvalidOperationException("The raid group id was empty, so the host could not be contacted."));
		}
		coopHandler.ServerId = FikaBackendUtils.GroupId;
		return Task.CompletedTask;
	}
}
