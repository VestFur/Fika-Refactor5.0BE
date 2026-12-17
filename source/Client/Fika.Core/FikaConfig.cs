using System;
using System.Collections.Generic;
using System.IO;
using BepInEx.Configuration;
using Comfort.Common;
using EFT;
using EFT.UI;
using Fika.Core.Main.Components;
using Fika.Core.Main.GameMode;
using Fika.Core.Main.HostClasses;
using Fika.Core.Main.Utils;
using Fika.Core.Networking;
using Fika.Core.Networking.Http;
using Fika.Core.Networking.Models;
using Fika.Core.UI.Patches;
using Il2CppSystem;
using UnityEngine;

namespace Fika.Core;

public sealed class FikaConfig(ConfigFile config)
{
	private readonly ConfigFile _config = config;

	private const string DisplayCoop = "Coop | 联机总览";

	private const string DisplayCoopCore = "Coop | Core";

	private const string DisplayCoopTransit = "Coop | Transit";

	private const string DisplayCoopLoadSync = "Coop | Load Sync";

	private const string DisplayCoopCutscene = "Coop | Cutscene";

	private const string DisplayCoopRally = "Coop | Rally";

	private const string DisplayCoopExfil = "Coop | Exfil & Flare";

	private const string DisplayCoopNamePlates = "Coop | Name Plates";

	private const string DisplayCoopPinging = "Coop | Pinging";

	private const string DisplayCoopQuestSharing = "Coop | Quest Sharing";

	private const string DisplayCoopRevival = "Coop | Revival";

	private const string DisplayCoopDebug = "Coop | Debug";

	private const string DisplayCoopBossSpawns = "Coop | Boss & Spawns";

	private const string DisplayDebugDiagnostics = "Debug | Diagnostics";

	private const string DisplayGameplay = "Gameplay";

	private const string DisplayNetwork = "Network";

	private const string DisplayAdvanced = "Advanced";

	public ConfigEntry<string> LastVersion { get; set; }

	public ConfigEntry<bool> OfficialVersion { get; set; }

	public ConfigEntry<bool> DevMode { get; set; }

	public ConfigEntry<bool> NoAI { get; set; }

	public ConfigEntry<bool> NoLoot { get; set; }

	public ConfigEntry<FikaPlugin.ELoadPriority> LoadPriority { get; set; }

	public ConfigEntry<int> MaxBundleLock { get; set; }

	public ConfigEntry<bool> UseHeadlessIfAvailable { get; set; }

	public ConfigEntry<bool> ShowNotifications { get; set; }

	public ConfigEntry<bool> AutoExtract { get; set; }

	public ConfigEntry<bool> ShowExtractMessage { get; set; }

	public ConfigEntry<KeyboardShortcut> ExtractKey { get; set; }

	public ConfigEntry<KeyboardShortcut> ForceKickKey { get; set; }

	public ConfigEntry<bool> ShowPlayerList { get; set; }

	public ConfigEntry<bool> EnableChat { get; set; }

	public ConfigEntry<KeyboardShortcut> ChatKey { get; set; }

	public ConfigEntry<bool> EnableOnlinePlayers { get; set; }

	public ConfigEntry<bool> FlareExtractSquadSharesActivation { get; set; }

	public ConfigEntry<bool> FlareReplicateExitVisual { get; set; }

	public ConfigEntry<bool> PaidExfilHostSharesSquad { get; set; }

	public ConfigEntry<int> ExpandedExitPlayers { get; set; }

	public ConfigEntry<float> FlareExfilFeedbackSeconds { get; set; }

	public ConfigEntry<bool> HonorMapFixedTime { get; set; }

	public ConfigEntry<bool> TransitRequireAllTeammates { get; set; }

	public ConfigEntry<int> TransitCountdownFallbackSeconds { get; set; }

	public ConfigEntry<bool> TransitHostWholeMap { get; set; }

	public ConfigEntry<bool> TransitClientLocalMatching { get; set; }

	public ConfigEntry<bool> TransitFreshSync { get; set; }

	public ConfigEntry<bool> RelayOriginalCharacterBytes { get; set; }

	public ConfigEntry<bool> TransitSuppressCoLocatedExits { get; set; }

	public ConfigEntry<bool> TransitAbortWhenSomeoneLeaves { get; set; }

	public ConfigEntry<int> LoadSyncHostPeerTimeout { get; set; }

	public ConfigEntry<int> LoadSyncClientHostWaitCeiling { get; set; }

	public ConfigEntry<int> LoadSyncClientTransitCeiling { get; set; }

	public ConfigEntry<int> LoadSyncSilentWarnSeconds { get; set; }

	public ConfigEntry<int> HostSyncConfirmSeconds { get; set; }

	public ConfigEntry<int> TransitReloadHoldSeconds { get; set; }

	public ConfigEntry<float> OnlinePlayersScale { get; set; }

	public ConfigEntry<bool> OnlinePlayersFastRefresh { get; set; }

	public ConfigEntry<int> OnlinePlayersRefreshSeconds { get; set; }

	public ConfigEntry<int> OnlinePlayersIdleRefreshSeconds { get; set; }

	public ConfigEntry<bool> WriteOnlinePlayerCounter { get; set; }

	public ConfigEntry<bool> DownloadProfileButton { get; set; }

	public ConfigEntry<bool> CountdownRestoreHud { get; set; }

	public ConfigEntry<bool> CountdownPlayOpening { get; set; }

	public ConfigEntry<bool> UseNamePlates { get; set; }

	public ConfigEntry<bool> HideHealthBar { get; set; }

	public ConfigEntry<bool> UseHealthNumber { get; set; }

	public ConfigEntry<bool> UsePlateFactionSide { get; set; }

	public ConfigEntry<bool> HideNamePlateInOptic { get; set; }

	public ConfigEntry<bool> NamePlateUseOpticZoom { get; set; }

	public ConfigEntry<bool> DecreaseOpacityNotLookingAt { get; set; }

	public ConfigEntry<float> NamePlateScale { get; set; }

	public ConfigEntry<float> OpacityInADS { get; set; }

	public ConfigEntry<float> MaxDistanceToShow { get; set; }

	public ConfigEntry<float> MinimumOpacity { get; set; }

	public ConfigEntry<bool> ShowEffects { get; set; }

	public ConfigEntry<bool> UseOcclusion { get; set; }

	public ConfigEntry<Color> FullHealthColor { get; set; }

	public ConfigEntry<Color> LowHealthColor { get; set; }

	public ConfigEntry<Color> NamePlateTextColor { get; set; }

	public ConfigEntry<bool> ShowBrokenLimbs { get; set; }

	public ConfigEntry<FikaPlugin.EQuestSharingTypes> QuestTypesToShareAndReceive { get; set; }

	public ConfigEntry<bool> QuestSharingNotifications { get; set; }

	public ConfigEntry<bool> EasyKillConditions { get; set; }

	public ConfigEntry<bool> SharedKillExperience { get; set; }

	public ConfigEntry<bool> SharedBossExperience { get; set; }

	public ConfigEntry<bool> UsePingSystem { get; set; }

	public ConfigEntry<KeyboardShortcut> PingButton { get; set; }

	public ConfigEntry<Color> PingColor { get; set; }

	public ConfigEntry<float> PingSize { get; set; }

	public ConfigEntry<int> PingTime { get; set; }

	public ConfigEntry<bool> PlayPingAnimation { get; set; }

	public ConfigEntry<bool> ShowPingDuringOptics { get; set; }

	public ConfigEntry<bool> PingUseOpticZoom { get; set; }

	public ConfigEntry<bool> PingScaleWithDistance { get; set; }

	public ConfigEntry<float> PingMinimumOpacity { get; set; }

	public ConfigEntry<bool> ShowPingRange { get; set; }

	public ConfigEntry<FikaPlugin.EPingSound> PingSound { get; set; }

	public ConfigEntry<KeyboardShortcut> GiveUpKey { get; set; }

	public ConfigEntry<KeyboardShortcut> FreeCamButton { get; set; }

	public ConfigEntry<bool> AZERTYMode { get; set; }

	public ConfigEntry<bool> DroneMode { get; set; }

	public ConfigEntry<bool> KeybindOverlay { get; set; }

	public ConfigEntry<string> ForceIP { get; set; }

	public ConfigEntry<string> ForceBindIP { get; set; }

	public ConfigEntry<ushort> UDPPort { get; set; }

	public ConfigEntry<bool> UseUPnP { get; set; }

	public ConfigEntry<bool> UseNATPunching { get; set; }

	public ConfigEntry<int> ConnectionTimeout { get; set; }

	public ConfigEntry<IFikaNetworkManager.ESendRate> SendRate { get; set; }

	public ConfigEntry<bool> UseFikaNATPunchServer { get; set; }

	public ConfigEntry<bool> AllowVOIP { get; set; }

	public ConfigEntry<bool> UseIPv6 { get; set; }

	public ConfigEntry<bool> PreferIPv6 { get; set; }

	public ConfigEntry<int> SimulatedLatencyMs { get; set; }

	public ConfigEntry<int> SimulatedPacketLossPercent { get; set; }

	public ConfigEntry<bool> DisableBotMetabolism { get; set; }

	public ConfigEntry<bool> StrictInventorySync { get; set; }

	public ConfigEntry<bool> GroundLootPickupBypass { get; set; }

	public ConfigEntry<bool> GroundLootPickupAutoFallback { get; set; }

	public ConfigEntry<bool> PlantInteractionFix { get; set; }

	public ConfigEntry<bool> PlantConsumesItem { get; set; }

	public ConfigEntry<bool> PlantConsumeOnClient { get; set; }

	public ConfigEntry<bool> PlantRelayGuard { get; set; }

	public ConfigEntry<bool> KeypadRelayClientSubmit { get; set; }

	public ConfigEntry<bool> InertOutsideFikaRaids { get; set; }

	public ConfigEntry<bool> MirrorOfflineSpawnFlags { get; set; }

	public ConfigEntry<bool> EnableAmbientBotCapFallback { get; set; }

	public ConfigEntry<bool> PoseWriteGuards { get; set; }

	public ConfigEntry<int> NetPollBudget { get; set; }

	public ConfigEntry<bool> AiThrottleEnabled { get; set; }

	public ConfigEntry<float> AiThrottleNear { get; set; }

	public ConfigEntry<float> AiThrottleFar { get; set; }

	public ConfigEntry<float> AiThrottleMidHz { get; set; }

	public ConfigEntry<float> AiThrottleFarHz { get; set; }

	public ConfigEntry<bool> BotStateSkipWhenNoPeers { get; set; }

	public ConfigEntry<bool> AiPerfProbe { get; set; }

	public ConfigEntry<bool> FinalMissionEndingRepair { get; set; }

	public ConfigEntry<bool> SentrySyncCardAccess { get; set; }

	public ConfigEntry<bool> TransitClientPressFallback { get; set; }

	public ConfigEntry<bool> TransitRearmAfterRefusal { get; set; }

	public ConfigEntry<bool> TransitPerPlayerTransferStash { get; set; }

	public ConfigEntry<bool> TransitActivateCountdownPanel { get; set; }

	public bool UseBTR { get; set; }

	public bool FriendlyFire { get; set; }

	public bool DynamicVExfils { get; set; }

	public bool AllowFreeCam { get; set; }

	public bool AllowSpectateFreeCam { get; set; }

	public bool AllowItemSending { get; set; }

	public string[] BlacklistedItems { get; set; }

	public bool ForceSaveOnDeath { get; set; }

	public bool UseInertia { get; set; }

	public bool SharedQuestProgression { get; set; }

	public bool CanEditRaidSettings { get; set; }

	public bool EnableTransits { get; set; }

	public bool AnyoneCanStartRaid { get; set; }

	public bool AllowNamePlates { get; set; }

	public bool RandomLabyrinthSpawns { get; set; }

	public bool PMCFoundInRaid { get; set; }

	public bool AllowSpectateBots { get; set; }

	public bool InstantLoad { get; set; }

	public bool FastLoad { get; set; }

	public ClientReviveConfig ReviveConfig { get; set; }

	private ConfigEntry<T> SetupSetting<T>(string section, string key, T defValue, ConfigDescription configDescription, string fallback, ref bool failed, List<string> error)
	{
		try
		{
			return _config.Bind(section, key, defValue, configDescription);
		}
		catch (System.Exception ex)
		{
			FikaGlobals.LogError("Could not set up section " + fallback + "! Exception:\n" + ex.Message, "SetupSetting");
			failed = true;
			error.Add(fallback);
			return _config.Bind(section, fallback, defValue, configDescription);
		}
	}

	public void SetupConfig()
	{
		//IL_04fc: Unknown result type (might be due to invalid IL or missing references)
		//IL_0579: Unknown result type (might be due to invalid IL or missing references)
		//IL_06ad: Unknown result type (might be due to invalid IL or missing references)
		//IL_1cbc: Unknown result type (might be due to invalid IL or missing references)
		//IL_2181: Unknown result type (might be due to invalid IL or missing references)
		//IL_21fb: Unknown result type (might be due to invalid IL or missing references)
		try
		{
			RetireRemovedEntries();
		}
		catch (System.Exception value)
		{
			FikaGlobals.LogError($"RetireRemovedEntries failed: {value}", "SetupConfig");
		}
		try
		{
			ColorConfigConverter.Register();
		}
		catch (System.Exception value2)
		{
			FikaGlobals.LogError($"ColorConfigConverter.Register failed: {value2}", "SetupConfig");
		}
		bool failed = false;
		List<string> list = new List<string>();
		string text = "F_UI_DisabledByServerHost".Localized();
		LastVersion = _config.Bind("Hidden", "Last Version", "0", new ConfigDescription("Last loaded version of Fika", null, new ConfigurationManagerAttributes
		{
			Browsable = false
		}));
		OfficialVersion = SetupSetting("Advanced", "显示正式版本", defValue: false, new ConfigDescription("F_BepInEx_OfficialVersion_D".Localized(), null, new ConfigurationManagerAttributes
		{
			IsAdvanced = true,
			Category = "Advanced",
			DispName = "F_BepInEx_OfficialVersion_T".Localized(),
			Order = 6
		}), "Official Version", ref failed, list);
		DevMode = SetupSetting("Advanced", "开发者模式", defValue: false, new ConfigDescription("开：启用开发者功能。关（默认）：保持关闭。仅影响本机界面与调试入口。", null, new ConfigurationManagerAttributes
		{
			IsAdvanced = true,
			Category = "Advanced",
			DispName = "Developer Mode | 开发者模式",
			Order = 50
		}), "开发者模式", ref failed, list);
		NoAI = SetupSetting("Advanced", "No AI", defValue: false, new ConfigDescription("开：不生成任何 AI（Scav/Boss 等）。关（默认）：正常生成。用于加快加载速度与排查 AI 相关问题。", null, new ConfigurationManagerAttributes
		{
			IsAdvanced = true,
			Category = "Advanced",
			DispName = "No AI | 不刷 AI",
			Order = 40
		}), "No AI", ref failed, list);
		NoLoot = SetupSetting("Advanced", "不生成战利品", defValue: false, new ConfigDescription("开：不生成地面物资。关（默认）：正常生成。用于加快加载速度、排查物资相关问题时使用。", null, new ConfigurationManagerAttributes
		{
			IsAdvanced = true,
			Category = "Advanced",
			DispName = "No Loot | 不刷物资",
			Order = 30
		}), "不生成战利品", ref failed, list);
		LoadPriority = SetupSetting("Advanced", "玩家加载优先级", FikaPlugin.ELoadPriority.Low, new ConfigDescription("加载其他玩家（作客机时含 AI）时使用的线程优先级。默认 Low。效果可能不明显，卡加载时可试 Medium/High。", null, new ConfigurationManagerAttributes
		{
			IsAdvanced = true,
			Category = "Advanced",
			DispName = "Player Load Priority | 玩家加载优先级",
			Order = 20
		}), "玩家加载优先级", ref failed, list);
		MaxBundleLock = SetupSetting("Advanced", "最大打包锁定", 5, new ConfigDescription("同时并行加载的资源包数量上限（1-10，默认 5）。作客机加载 bot 很慢时可调高；游戏默认值是 1，这里调高是为了缓解原版资源包加载过慢的问题。", new AcceptableValueRange<int>(1, 10), new ConfigurationManagerAttributes
		{
			IsAdvanced = true,
			Category = "Advanced",
			DispName = "Max Bundle Lock | 并行加载包数量",
			Order = 10
		}), "最大打包锁定", ref failed, list);
		UseHeadlessIfAvailable = SetupSetting("Coop", "自动使用无头主机", defValue: false, new ConfigDescription("F_BepInEx_UseHeadless_D".Localized(), null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Core",
			DispName = "F_BepInEx_UseHeadless_T".Localized(),
			Order = 9
		}), "自动使用无头主机", ref failed, list);
		ShowNotifications = SetupSetting("Coop", "显示击杀信息", defValue: true, new ConfigDescription("F_BepInEx_ShowFeed_D".Localized(), null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Core",
			DispName = "F_BepInEx_ShowFeed_T".Localized(),
			Order = 8
		}), "显示击杀信息", ref failed, list);
		AutoExtract = SetupSetting("Coop", "自动撤离", defValue: false, new ConfigDescription("F_BepInEx_AutoExtract_D".Localized(), null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Core",
			DispName = "F_BepInEx_AutoExtract_T".Localized(),
			Order = 7
		}), "自动撤离", ref failed, list);
		ShowExtractMessage = SetupSetting("Coop", "显示撤离提示", defValue: true, new ConfigDescription("F_BepInEx_ShowExtractMessage_D".Localized(), null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Core",
			DispName = "F_BepInEx_ShowExtractMessage_T".Localized(),
			Order = 6
		}), "显示撤离提示", ref failed, list);
		ExtractKey = SetupSetting<KeyboardShortcut>("Coop", "撤离按键", new KeyboardShortcut(KeyCode.F8, System.Array.Empty<KeyCode>()), new ConfigDescription("F_BepInEx_ExtractKey_D".Localized(), null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Core",
			DispName = "F_BepInEx_ExtractKey_T".Localized(),
			Order = 5
		}), "撤离按键", ref failed, list);
		ForceKickKey = SetupSetting<KeyboardShortcut>("Coop", "强制踢出所有客机", new KeyboardShortcut(KeyCode.F10, new KeyCode[1] { KeyCode.LeftControl }), new ConfigDescription("主机专用。按下后断开所有仍连着的客机，然后就能按撤离键正常撤离。用于某个客机挂死、卡住主机退出的情况。", null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Core",
			DispName = "Force Kick All Clients | 强制踢出所有客机",
			Order = 4
		}), "强制踢出所有客机", ref failed, list);
		ShowPlayerList = SetupSetting("Coop", "显示局内玩家列表", defValue: true, new ConfigDescription("F_BepInEx_ShowPlayersList_D".Localized(), null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Core",
			DispName = "F_BepInEx_ShowPlayersList_T".Localized(),
			Order = 4
		}), "显示局内玩家列表", ref failed, list);
		EnableChat = SetupSetting("Coop", "启用聊天", defValue: false, new ConfigDescription("F_BepInEx_EnableChat_D".Localized(), null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Core",
			DispName = "F_BepInEx_EnableChat_T".Localized(),
			Order = 3
		}), "启用聊天", ref failed, list);
		ChatKey = SetupSetting<KeyboardShortcut>("Coop", "聊天按键", new KeyboardShortcut(KeyCode.RightControl, System.Array.Empty<KeyCode>()), new ConfigDescription("F_BepInEx_ChatKey_D".Localized(), null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Core",
			DispName = "F_BepInEx_ChatKey_T".Localized(),
			Order = 2
		}), "聊天按键", ref failed, list);
		FlareExtractSquadSharesActivation = SetupSetting("Coop", "信号弹撤离：小队共享激活", defValue: true, new ConfigDescription("开（默认，原版队伍通道）：一发绿烟开启射手所属小队的撒离点，队友不用自己开枪。关：只有开枪者本人能用，每人必须自己打一发。", null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Exfil & Flare",
			DispName = "Flare Extract: Squad Shares Activation | 绿烟对友共享",
			Order = 100
		}), "信号弹撤离：小队共享激活", ref failed, list);
		FlareReplicateExitVisual = SetupSetting("Coop", "信号弹撤离：复制撤离视觉", defValue: true, new ConfigDescription("开（默认）：开枪者那台机器跑过的本地链（直升机落地、旋翼气流、撒离点活过来）在全队各机同步重放，队友能看到同一动画并离场。关：只有开枪机器播放动画（修复前行为）；它不会为未被激活的玩家打开撒离点。", null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Exfil & Flare",
			DispName = "Flare Extract: Replicate Exit Visual | 同步撒离点动画",
			Order = 95
		}), "信号弹撤离：复制撤离视觉", ref failed, list);
		PaidExfilHostSharesSquad = SetupSetting("Coop", "付费撤离：主机付款全队共享", defValue: true, new ConfigDescription("开（默认）：主机自己在付费撤离点（黑车 / 直升机那类）付款、点位进入倒计时的那一刻，点位圈内还活着的队友全部按“已付款”入队，倒计时结束时一起撤离，不需要每人各付一次。只有主机确实付过款时才共享；圈外的人不受影响。关：回到每人各自付费。", null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Core",
			DispName = "Paid Exfil: Host Payment Covers The Squad | 付费撤离：主机付款全队共享",
			Order = 105
		}), "Paid Exfil: Host Shares Payment", ref failed, list);
		ExpandedExitPlayers = SetupSetting("Coop", "撤离点人数上限", 16, new ConfigDescription("原版每个出口/撤离点按点位配“最多几个人”（付费撤离常见是 4）。我们经常 8 人以上一起撤，超出的人会被点位挡在门外。开局时把所有出口的上限抬到这个值（默认 16，只抬不降）。0 = 不改动原版数值。只影响主机。", new AcceptableValueRange<int>(0, 64), new ConfigurationManagerAttributes
		{
			Category = "Coop | Core",
			DispName = "Exit Player Limit | 撤离点人数上限",
			Order = 106
		}), "Exit Player Limit", ref failed, list);
		FlareExfilFeedbackSeconds = SetupSetting("Coop", "信号弹撤离：反馈秒数", 5f, new ConfigDescription("绿烟把本玩家加入狙击手免疫名单后，“道路已开放”横幅在屏幕上停留的秒数（默认 5）。≤ 0 表示一直留到战局结束。每次弹出时读取，不需重启。", new AcceptableValueRange<float>(0f, 60f), new ConfigurationManagerAttributes
		{
			Category = "Coop | Exfil & Flare",
			DispName = "Flare Extract: Feedback Seconds | 成功提示显示秒数",
			Order = 90
		}), "Flare Extract: Feedback Seconds", ref failed, list);
		HonorMapFixedTime = SetupSetting("Coop", "遵从地图固定时间", defValue: true, new ConfigDescription("开（默认）：主机开局时用地图自带的固定时间（如破冰船），忽略玩家自己设的小时；日志行 'Raid time: ... fixed=HH:mm' 会记下来源。关：回到玩家自己的设置（旧行为）。重连与转移都保持当前时钟。主机开局时读取。", null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Core",
			DispName = "Honor Map Fixed Time | 遵从地图固定时间",
			Order = 20
		}), "Honor Map Fixed Time", ref failed, list);
		TransitRequireAllTeammates = SetupSetting("Coop", "转移：需要所有队友就绪", defValue: true, new ConfigDescription("Strict transit start gate (default on). The countdown only starts once every teammate of this raid has interacted with the transit point and is standing inside it. Off: it starts as soon as the host interacted and every alive human player is inside the point.", null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Transit",
			DispName = "Transit: Require All Teammates Ready",
			Order = 100
		}), "Transit: Require All Teammates Ready", ref failed, list);
		TransitHostWholeMap = SetupSetting("Coop", "转移：主机一键整队（实验）", defValue: true, new ConfigDescription("EXPERIMENTAL, default ON for the current test round (host side only). On: the host interacting with a transit point counts every alive teammate as standing in the point and having pressed it, so the whole group is registered at once and lands together. Off: the original strict gate (everyone inside and everyone pressed). The host still has to pass the access/entry checks; the range expansion only happens on the host's own press.", null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Transit",
			DispName = "Transit: Host Starts For Everyone (experimental)",
			Order = 105
		}), "Transit: Host Starts For Everyone", ref failed, list);
		TransitCountdownFallbackSeconds = SetupSetting("Coop", "转移：倒计时兜底", 30, new ConfigDescription("Countdown length in seconds used when the transit point itself does not define one (TransitParameters.time == 0).", null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Transit",
			DispName = "Transit: Countdown Fallback",
			Order = 80
		}), "Transit: Countdown Fallback", ref failed, list);
		TransitStartGate.RequireAllTeammatesInteracted = TransitRequireAllTeammates.Value;
		TransitStartGate.CountdownFallbackSeconds = TransitCountdownFallbackSeconds.Value;
		TransitRequireAllTeammates.SettingChanged += (object? _, System.EventArgs _) =>
		{
			TransitStartGate.RequireAllTeammatesInteracted = TransitRequireAllTeammates.Value;
		};
		TransitCountdownFallbackSeconds.SettingChanged += (object? _, System.EventArgs _) =>
		{
			TransitStartGate.CountdownFallbackSeconds = TransitCountdownFallbackSeconds.Value;
		};
		TransitStartGate.HostStartsForEveryone = TransitHostWholeMap.Value;
		TransitHostWholeMap.SettingChanged += (object? _, System.EventArgs _) =>
		{
			TransitStartGate.HostStartsForEveryone = TransitHostWholeMap.Value;
		};
		TransitClientLocalMatching = SetupSetting("Coop", "转移：客机本地换图", defValue: true, new ConfigDescription("On (default): after a transit landing the client no longer asks the backend for an online match - it starts the next map through the same local entry point a normal raid start uses (LocalGameMatching inTransition), with the destination taken from TransitionStatus. Off: the original behaviour, where SPT answers the matching request with 'the game server is too busy' and the client never enters the next map. Client side only.", null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Transit",
			DispName = "Transit: Client Starts The Next Map Locally",
			Order = 106
		}), "Transit: Client Local Next Map", ref failed, list);
		TransitFreshSync = SetupSetting("Coop", "转移：换图按新局重建同步", defValue: true, new ConfigDescription("On (default): when a transit swaps the world, both sides clear the previous raid's sync bookkeeping (host ready/loaded, response counters, location confirmation, character acknowledgements, roster version confirmations), so the next map runs the very same announce -> ack -> version compare -> wait-for-everyone -> load-sync sequence a normal raid start runs. Off: the previous behaviour, where the last raid's acknowledgements and counters carry into the next map.", null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Transit",
			DispName = "Transit: Rebuild Sync State Like A Fresh Raid",
			Order = 107
		}), "Transit: Fresh Sync On World Swap", ref failed, list);
		RelayOriginalCharacterBytes = SetupSetting("Coop", "角色：原样转发字节", defValue: true, new ConfigDescription("On (default): when the host forwards another player's character to a third client, it relays the exact profile bytes that player originally sent, instead of re-serialising the Profile the host rebuilt. The extra rebuild is where a client can end up with a profile the next client cannot parse (symptom: the host sees a player, another client never does). Off: the old behaviour, for comparison.", null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Transit",
			DispName = "Character: Relay Original Bytes",
			Order = 108
		}), "Character: Relay Original Bytes", ref failed, list);
		LoadSyncHostPeerTimeout = SetupSetting("Coop", "加载同步：主机等待同伴上限（秒）", 300, new ConfigDescription("主机等已连接但始终未声明角色的同伴的上限（秒，默认 300）；超时后仍会放行赛前闸门并丢弃该同伴。连接已断的同伴不消耗这个预算。只影响主机。", new AcceptableValueRange<int>(30, 1800), new ConfigurationManagerAttributes
		{
			Category = "Coop | Load Sync",
			DispName = "Load Sync: Host Peer Timeout | 主机等同伴上限（秒）",
			Order = 100
		}), "Load Sync: Host Peer Timeout", ref failed, list);
		LoadSyncClientHostWaitCeiling = SetupSetting("Coop", "加载同步：客机等待主机上限（秒）", 600, new ConfigDescription("客机入局后等待主机握手的上限（秒，默认 600）。连接已断会立即失败；这个上限只用于“连接还在但主机永远不推进”。只影响客机。", new AcceptableValueRange<int>(60, 3600), new ConfigurationManagerAttributes
		{
			Category = "Coop | Load Sync",
			DispName = "Load Sync: Client Host-Wait Ceiling | 客机等主机上限（秒）",
			Order = 95
		}), "Load Sync: Client Host-Wait Ceiling", ref failed, list);
		HostSyncConfirmSeconds = SetupSetting("Coop", "加载同步：主机等角色确认上限（秒）", 90, new ConfigDescription("主机开局前等每个客机确认当前角色名单的上限（秒，默认 90）。等待期间主机每 2 秒重推一遍整张角色表，落后的客机收到即可确认；到上限才放行。以前是固定 5 秒，5 秒没跟上就开局，那台客机之后永远追不上。已断开的对端不占这个预算。只影响主机。", new AcceptableValueRange<int>(10, 600), new ConfigurationManagerAttributes
		{
			Category = "Coop | Load Sync",
			DispName = "Load Sync: Host Sync Confirmation | 主机等角色确认上限（秒）",
			Order = 97
		}), "Load Sync: Host Sync Confirmation", ref failed, list);
		LoadSyncClientTransitCeiling = SetupSetting("Coop", "加载同步：客机转移重载上限（秒）", 900, new ConfigDescription("同上，但用于转移重载：双方同时加载新地图，较慢的一方曾被旧的固定 40 秒上限切断（秒，默认 900）。只影响客机。", new AcceptableValueRange<int>(60, 3600), new ConfigurationManagerAttributes
		{
			Category = "Coop | Load Sync",
			DispName = "Load Sync: Client Transit Reload Ceiling | 客机转移重载上限（秒）",
			Order = 90
		}), "Load Sync: Client Transit Reload Ceiling", ref failed, list);
		LoadSyncSilentWarnSeconds = SetupSetting("Coop", "加载同步：无包警告间隔（秒）", 30, new ConfigDescription("多久没收到对方数据包就把 [LoadSync] 行升为 warning（秒，默认 30）。仅影响日志可读性，不会自己结束等待。", new AcceptableValueRange<int>(5, 300), new ConfigurationManagerAttributes
		{
			Category = "Coop | Load Sync",
			DispName = "Load Sync: Silent Warning Seconds | 无包警告间隔（秒）",
			Order = 85
		}), "Load Sync: Silent Warning Seconds", ref failed, list);
		LoadSyncGate.HostPeerLoadTimeoutSeconds = LoadSyncHostPeerTimeout.Value;
		LoadSyncGate.ClientHostWaitCeilingSeconds = LoadSyncClientHostWaitCeiling.Value;
		LoadSyncGate.ClientTransitReloadCeilingSeconds = LoadSyncClientTransitCeiling.Value;
		LoadSyncGate.ClientSilentWarnSeconds = LoadSyncSilentWarnSeconds.Value;
		LoadSyncHostPeerTimeout.SettingChanged += (object? _, System.EventArgs _) =>
		{
			LoadSyncGate.HostPeerLoadTimeoutSeconds = LoadSyncHostPeerTimeout.Value;
		};
		LoadSyncClientHostWaitCeiling.SettingChanged += (object? _, System.EventArgs _) =>
		{
			LoadSyncGate.ClientHostWaitCeilingSeconds = LoadSyncClientHostWaitCeiling.Value;
		};
		LoadSyncClientTransitCeiling.SettingChanged += (object? _, System.EventArgs _) =>
		{
			LoadSyncGate.ClientTransitReloadCeilingSeconds = LoadSyncClientTransitCeiling.Value;
		};
		LoadSyncSilentWarnSeconds.SettingChanged += (object? _, System.EventArgs _) =>
		{
			LoadSyncGate.ClientSilentWarnSeconds = LoadSyncSilentWarnSeconds.Value;
		};
		TransitReloadHoldSeconds = SetupSetting("Coop", "转移：客机重载等待上限（秒）", 240, new ConfigDescription("客机已结束本局后，等待主机重载信号时持住地图加载的上限（秒，默认 240）。正常情况信号一个往返就到，该上限只保护“主机永远不发信号”（旧版本、连接已断、无通知的 headless 主机）。只影响客机。", new AcceptableValueRange<int>(5, 600), new ConfigurationManagerAttributes
		{
			Category = "Coop | Load Sync",
			DispName = "Transit: Client Reload Hold | 客机重载等待上限（秒）",
			Order = 80
		}), "Transit: Client Reload Hold", ref failed, list);
		TransitReloadGate.ClientHoldSeconds = TransitReloadHoldSeconds.Value;
		TransitReloadHoldSeconds.SettingChanged += (object? _, System.EventArgs _) =>
		{
			TransitReloadGate.ClientHoldSeconds = TransitReloadHoldSeconds.Value;
		};
		EnableOnlinePlayers = SetupSetting("Coop", "启用在线玩家", defValue: true, new ConfigDescription("F_BepInEx_EnableOnlinePlayers_D".Localized(), null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Core",
			DispName = "F_BepInEx_EnableOnlinePlayers_T".Localized(),
			Order = 100
		}), "Enable Online Players", ref failed, list);
		OnlinePlayersScale = SetupSetting("Coop", "在线玩家缩放", 1f, new ConfigDescription("F_BepInEx_OnlinePlayersScale_D".Localized(), new AcceptableValueRange<float>(0.5f, 1.5f), new ConfigurationManagerAttributes
		{
			Category = "Coop | Core",
			DispName = "F_BepInEx_OnlinePlayersScale_T".Localized(),
			Order = 95
		}), "Online Players Scale", ref failed, list);
		OnlinePlayersFastRefresh = SetupSetting("Coop", "在线玩家快速刷新", defValue: true, new ConfigDescription("开（默认）：面板可见时按下方的短周期拉取名单，面板重开时立即刷新，名单没变则不重建行。关：回到早前行为——固定 10 秒一轮，每轮重建全部行。仅影响本机。", null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Core",
			DispName = "Online Players Fast Refresh | 在线玩家快速刷新",
			Order = 90
		}), "Online Players Fast Refresh", ref failed, list);
		OnlinePlayersRefreshSeconds = SetupSetting("Coop", "可见刷新间隔（秒）", 3, new ConfigDescription("面板可见时两次刷新的间隔（秒），默认 3。改回 10 就恢复原来的节奏；只影响本机面板。", new AcceptableValueRange<int>(1, 60), new ConfigurationManagerAttributes
		{
			Category = "Coop | Core",
			DispName = "Online Players Refresh Seconds | 可见刷新间隔（秒）",
			Order = 85
		}), "Online Players Refresh Seconds", ref failed, list);
		OnlinePlayersIdleRefreshSeconds = SetupSetting("Coop", "不可见刷新间隔（秒）", 10, new ConfigDescription("面板不可见时的刷新间隔（秒），默认 10，即面板一直在用的旧周期。战局或加载界面期间引擎不会调用面板，此时不发任何请求。", new AcceptableValueRange<int>(1, 300), new ConfigurationManagerAttributes
		{
			Category = "Coop | Core",
			DispName = "Online Players Idle Refresh Seconds | 不可见刷新间隔（秒）",
			Order = 80
		}), "Online Players Idle Refresh Seconds", ref failed, list);
		WriteOnlinePlayerCounter = SetupSetting("Coop", "写入在线玩家计数", defValue: true, new ConfigDescription("开（默认）：把在线玩家数写进主菜单面板的文本。关：面板照常运行，但不碰动 prefab 里的 TextMeshProUGUI——主菜单崩溃时用来排除这一步。仅影响本机显示。", null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Core",
			DispName = "Write Online Player Counter | 写入在线玩家计数",
			Order = 40
		}), "Write Online Player Counter", ref failed, list);
		DownloadProfileButton = SetupSetting("Coop", "下载档案按钮", defValue: true, new ConfigDescription("开（默认）：在主菜单任务栏创建“下载档案”按钮，并向游戏 MenuTaskBar 注册其切换与提示。关：主菜单不再碰任务栏。仅影响本机。", null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Core",
			DispName = "Download Profile Button | 下载档案按钮",
			Order = 35
		}), "下载档案按钮", ref failed, list);
		CountdownRestoreHud = SetupSetting("Coop", "倒计时：恢复战局内 HUD", defValue: true, new ConfigDescription("开（默认）：部署等待后，把战局 HUD（撤离点列表 + 剩余时间、撤离倒计时）重新激活并绑定到本档案。它只重复函数体里的两条 HUD 语句（1/8、2/8），不会重新打开任何被跳过的语句。关：整个战局 HUD 不可见。", null, new ConfigurationManagerAttributes
		{
			Category = "Debug | Diagnostics",
			DispName = "Countdown: Restore In-Raid HUD | 恢复战局内 HUD",
			Order = 26
		}), "Countdown: Restore In-Raid HUD", ref failed, list);
		CountdownPlayOpening = SetupSetting("Coop", "倒计时：播放开局倒计时", defValue: true, new ConfigDescription("开（默认）：在跳过倒计时函数体的同时，用一条自己的流程把玩家要看的倒计时放回来，部署等待结束再收回（倒计时时长正好等于本局部署时间）。关：完全没有倒计时遮罩。遮罩/关闭/视图恢复/再确认四步已并入本条（config-audit-2），不再各自占一个开关。", null, new ConfigurationManagerAttributes
		{
			Category = "Debug | Diagnostics",
			DispName = "Countdown: Play Opening Countdown | 播放开局倒计时",
			Order = 25
		}), "Countdown: Play Opening Countdown", ref failed, list);
		UseNamePlates = SetupSetting("Coop | Name Plates", "显示玩家名牌", defValue: true, new ConfigDescription(AllowNamePlates ? "F_BepInEx_UseNamePlates_D".Localized() : text, null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Name Plates",
			DispName = "F_BepInEx_UseNamePlates_T".Localized(),
			Order = 16,
			ReadOnly = !AllowNamePlates
		}), "显示玩家名牌", ref failed, list);
		HideHealthBar = SetupSetting("Coop | Name Plates", "隐藏血条", defValue: false, new ConfigDescription("F_BepInEx_HideHealthBar_D".Localized(), null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Name Plates",
			DispName = "F_BepInEx_HideHealthBar_T".Localized(),
			Order = 15
		}), "隐藏血条", ref failed, list);
		UseHealthNumber = SetupSetting("Coop | Name Plates", "显示血量百分比而非血条", defValue: false, new ConfigDescription("F_BepInEx_UsePercent_D".Localized(), null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Name Plates",
			DispName = "F_BepInEx_UsePercent_T".Localized(),
			Order = 14
		}), "显示血量百分比而非血条", ref failed, list);
		ShowEffects = SetupSetting("Coop | Name Plates", "显示特效", defValue: true, new ConfigDescription("F_BepInEx_ShowEffects_D".Localized(), null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Name Plates",
			DispName = "F_BepInEx_ShowEffects_T".Localized(),
			Order = 13
		}), "显示特效", ref failed, list);
		UsePlateFactionSide = SetupSetting("Coop | Name Plates", "显示玩家阵营图标", defValue: true, new ConfigDescription("F_BepInEx_ShowFactionIcon_D".Localized(), null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Name Plates",
			DispName = "F_BepInEx_ShowFactionIcon_T".Localized(),
			Order = 12
		}), "显示玩家阵营图标", ref failed, list);
		HideNamePlateInOptic = SetupSetting("Coop | Name Plates", "开镜时隐藏名牌", defValue: true, new ConfigDescription("F_BepInEx_HideInOptic_D".Localized(), null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Name Plates",
			DispName = "F_BepInEx_HideInOptic_T".Localized(),
			Order = 11
		}), "开镜时隐藏名牌", ref failed, list);
		NamePlateUseOpticZoom = SetupSetting("Coop | Name Plates", "名牌使用开镜缩放", defValue: true, new ConfigDescription("F_BepInEx_OpticUseZoom_D".Localized(), null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Name Plates",
			DispName = "F_BepInEx_OpticUseZoom_T".Localized(),
			Order = 10,
			IsAdvanced = true
		}), "名牌使用开镜缩放", ref failed, list);
		DecreaseOpacityNotLookingAt = SetupSetting("Coop | Name Plates", "周边视野降低不透明度", defValue: true, new ConfigDescription("F_BepInEx_DecOpacPeri_D".Localized(), null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Name Plates",
			DispName = "F_BepInEx_DecOpacPeri_T".Localized(),
			Order = 9
		}), "周边视野降低不透明度", ref failed, list);
		NamePlateScale = SetupSetting("Coop | Name Plates", "名牌缩放", 1f, new ConfigDescription("F_BepInEx_NamePlateScale_D".Localized(), new AcceptableValueRange<float>(0.5f, 1.5f), new ConfigurationManagerAttributes
		{
			Category = "Coop | Name Plates",
			DispName = "F_BepInEx_NamePlateScale_T".Localized(),
			Order = 8
		}), "名牌缩放", ref failed, list);
		OpacityInADS = SetupSetting("Coop | Name Plates", "开镜时不透明度", 0.75f, new ConfigDescription("F_BepInEx_AdsOpac_D".Localized(), new AcceptableValueRange<float>(0.1f, 1f), new ConfigurationManagerAttributes
		{
			Category = "Coop | Name Plates",
			DispName = "F_BepInEx_AdsOpac_T".Localized(),
			Order = 7
		}), "开镜时不透明度", ref failed, list);
		MaxDistanceToShow = SetupSetting("Coop | Name Plates", "显示的最大距离", 500f, new ConfigDescription("F_BepInEx_MaxDistance_D".Localized(), new AcceptableValueRange<float>(10f, 1000f), new ConfigurationManagerAttributes
		{
			Category = "Coop | Name Plates",
			DispName = "F_BepInEx_MaxDistance_T".Localized(),
			Order = 6
		}), "显示的最大距离", ref failed, list);
		MinimumOpacity = SetupSetting("Coop | Name Plates", "最小不透明度", 0.1f, new ConfigDescription("F_BepInEx_MinOpac_D".Localized(), new AcceptableValueRange<float>(0f, 1f), new ConfigurationManagerAttributes
		{
			Category = "Coop | Name Plates",
			DispName = "F_BepInEx_MinOpac_T".Localized(),
			Order = 5
		}), "最小不透明度", ref failed, list);
		UseOcclusion = SetupSetting("Coop | Name Plates", "使用遮挡剔除", defValue: false, new ConfigDescription("F_BepInEx_UseOcclusion_D".Localized(), null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Name Plates",
			DispName = "F_BepInEx_UseOcclusion_T".Localized(),
			Order = 4
		}), "使用遮挡剔除", ref failed, list);
		FullHealthColor = SetupSetting("Coop | Name Plates", "满血颜色", Color.green, new ConfigDescription("F_BepInEx_HealthColorFull_D".Localized(), null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Name Plates",
			DispName = "F_BepInEx_HealthColorFull_T".Localized(),
			Order = 3
		}), "满血颜色", ref failed, list);
		LowHealthColor = SetupSetting("Coop | Name Plates", "低血颜色", Color.red, new ConfigDescription("F_BepInEx_HealthColorLow_D".Localized(), null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Name Plates",
			DispName = "F_BepInEx_HealthColorLow_T".Localized(),
			Order = 2
		}), "低血颜色", ref failed, list);
		NamePlateTextColor = SetupSetting("Coop | Name Plates", "名牌文字颜色", Color.white, new ConfigDescription("F_BepInEx_NamePlateColor_D".Localized(), null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Name Plates",
			DispName = "F_BepInEx_NamePlateColor_T".Localized(),
			Order = 1
		}), "名牌文字颜色", ref failed, list);
		ShowBrokenLimbs = SetupSetting("Coop | Name Plates", "显示骨折", failed, new ConfigDescription("F_BepInEx_ShowBrokenLimbs_D".Localized(), null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Core",
			DispName = "F_BepInEx_ShowBrokenLimbs_T".Localized(),
			Order = 15
		}), "显示骨折", ref failed, list);
		bool sharedQuestProgression = SharedQuestProgression;
		QuestTypesToShareAndReceive = SetupSetting("Coop | Quest Sharing", "任务类型", FikaPlugin.EQuestSharingTypes.All, new ConfigDescription(sharedQuestProgression ? "F_BepInEx_QuestTypes_D".Localized() : text, null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Quest Sharing",
			DispName = "F_BepInEx_QuestTypes_T".Localized(),
			Order = 4,
			ReadOnly = !sharedQuestProgression
		}), "任务类型", ref failed, list);
		QuestSharingNotifications = SetupSetting("Coop | Quest Sharing", "显示通知", defValue: true, new ConfigDescription(sharedQuestProgression ? "F_BepInEx_QSNotifications_D".Localized() : text, null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Quest Sharing",
			DispName = "F_BepInEx_QSNotifications_T".Localized(),
			Order = 3,
			ReadOnly = !sharedQuestProgression
		}), "显示通知", ref failed, list);
		EasyKillConditions = SetupSetting("Coop | Quest Sharing", "简化击杀条件", defValue: false, new ConfigDescription(sharedQuestProgression ? "F_BepInEx_EasyKillConditions_D".Localized() : text, null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Quest Sharing",
			DispName = "F_BepInEx_EasyKillConditions_T".Localized(),
			Order = 2,
			ReadOnly = !sharedQuestProgression
		}), "简化击杀条件", ref failed, list);
		SharedKillExperience = SetupSetting("Coop | Quest Sharing", "共享击杀经验", defValue: false, new ConfigDescription(sharedQuestProgression ? "F_BepInEx_SharedKillXP_D".Localized() : text, null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Quest Sharing",
			DispName = "F_BepInEx_SharedKillXP_T".Localized(),
			Order = 1,
			ReadOnly = !sharedQuestProgression
		}), "共享击杀经验", ref failed, list);
		SharedBossExperience = SetupSetting("Coop | Quest Sharing", "共享首领经验", defValue: false, new ConfigDescription(sharedQuestProgression ? "F_BepInEx_SharedBossXP_D".Localized() : text, null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Quest Sharing",
			DispName = "F_BepInEx_SharedBossXP_T".Localized(),
			Order = 0,
			ReadOnly = !sharedQuestProgression
		}), "共享首领经验", ref failed, list);
		UsePingSystem = SetupSetting("Coop | Pinging", "标记系统", defValue: true, new ConfigDescription("F_BepInEx_PingSystem_D".Localized(), null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Pinging",
			DispName = "F_BepInEx_PingSystem_T".Localized(),
			Order = 11
		}), "标记系统", ref failed, list);
		PingButton = SetupSetting<KeyboardShortcut>("Coop | Pinging", "标记按键", new KeyboardShortcut(KeyCode.Semicolon, System.Array.Empty<KeyCode>()), new ConfigDescription("F_BepInEx_PingButton_D".Localized(), null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Pinging",
			DispName = "F_BepInEx_PingButton_T".Localized(),
			Order = 10
		}), "标记按键", ref failed, list);
		PingColor = SetupSetting("Coop | Pinging", "标记颜色", Color.white, new ConfigDescription("F_BepInEx_PingColor_D".Localized(), null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Pinging",
			DispName = "F_BepInEx_PingColor_T".Localized(),
			Order = 9
		}), "标记颜色", ref failed, list);
		PingSize = SetupSetting("Coop | Pinging", "标记大小", 1f, new ConfigDescription("F_BepInEx_PingSize_D".Localized(), new AcceptableValueRange<float>(0.1f, 2f), new ConfigurationManagerAttributes
		{
			Category = "Coop | Pinging",
			DispName = "F_BepInEx_PingSize_T".Localized(),
			Order = 8
		}), "标记大小", ref failed, list);
		PingTime = SetupSetting("Coop | Pinging", "标记持续时间", 3, new ConfigDescription("F_BepInEx_PingTime_D".Localized(), new AcceptableValueRange<int>(2, 10), new ConfigurationManagerAttributes
		{
			Category = "Coop | Pinging",
			DispName = "F_BepInEx_PingTime_T".Localized(),
			Order = 7
		}), "标记持续时间", ref failed, list);
		PlayPingAnimation = SetupSetting("Coop | Pinging", "播放标记动画", defValue: false, new ConfigDescription("F_BepInEx_PingAnimation_D".Localized(), null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Pinging",
			DispName = "F_BepInEx_PingAnimation_T".Localized(),
			Order = 6
		}), "播放标记动画", ref failed, list);
		ShowPingDuringOptics = SetupSetting("Coop | Pinging", "开镜时显示标记", defValue: false, new ConfigDescription("F_BepInEx_PingOptics_D".Localized(), null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Pinging",
			DispName = "F_BepInEx_PingOptics_T".Localized(),
			Order = 5
		}), "开镜时显示标记", ref failed, list);
		PingUseOpticZoom = SetupSetting("Coop | Pinging", "标记使用开镜缩放", defValue: true, new ConfigDescription("F_BepInEx_PingOpticZoom_D".Localized(), null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Pinging",
			DispName = "F_BepInEx_PingOpticZoom_T".Localized(),
			Order = 4,
			IsAdvanced = true
		}), "标记使用开镜缩放", ref failed, list);
		PingScaleWithDistance = SetupSetting("Coop | Pinging", "标记随距离缩放", defValue: true, new ConfigDescription("F_BepInEx_PingScaleDistance_D".Localized(), null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Pinging",
			DispName = "F_BepInEx_PingScaleDistance_T".Localized(),
			Order = 3,
			IsAdvanced = true
		}), "标记随距离缩放", ref failed, list);
		PingMinimumOpacity = SetupSetting("Coop | Pinging", "标记最小不透明度", 0.05f, new ConfigDescription("F_BepInEx_PingMinOpac_D".Localized(), new AcceptableValueRange<float>(0f, 0.5f), new ConfigurationManagerAttributes
		{
			Category = "Coop | Pinging",
			DispName = "F_BepInEx_PingMinOpac_T".Localized(),
			Order = 2,
			IsAdvanced = true
		}), "标记最小不透明度", ref failed, list);
		ShowPingRange = SetupSetting("Coop | Pinging", "显示标记距离", defValue: false, new ConfigDescription("F_BepInEx_PingRange_D".Localized(), null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Pinging",
			DispName = "F_BepInEx_PingRange_T".Localized(),
			Order = 1
		}), "显示标记距离", ref failed, list);
		PingSound = SetupSetting("Coop | Pinging", "标记音效", FikaPlugin.EPingSound.SubQuestComplete, new ConfigDescription("F_BepInEx_PingSound_D".Localized(), null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Pinging",
			DispName = "F_BepInEx_PingSound_T".Localized(),
			Order = 0
		}), "标记音效", ref failed, list);
		GiveUpKey = SetupSetting<KeyboardShortcut>("Coop | Revival", "放弃按键", new KeyboardShortcut(KeyCode.End, System.Array.Empty<KeyCode>()), new ConfigDescription(CleanConfigString("F_BepInEx_GiveUpKey_D".Localized()), null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Revival",
			DispName = "F_BepInEx_GiveUpKey_T".Localized(),
			Order = 0
		}), "放弃按键", ref failed, list);
		FreeCamButton = SetupSetting<KeyboardShortcut>("Coop | Debug", "自由视角按键", new KeyboardShortcut(KeyCode.F9, System.Array.Empty<KeyCode>()), new ConfigDescription(CleanConfigString("F_BepInEx_FreeCamButton_D".Localized()), null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Debug",
			DispName = "F_BepInEx_FreeCamButton_T".Localized(),
			Order = 4
		}), "自由视角按键", ref failed, list);
		AZERTYMode = SetupSetting("Coop | Debug", "AZERTY 键位", defValue: false, new ConfigDescription(CleanConfigString("F_BepInEx_AZERTYMode_D".Localized()), null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Debug",
			DispName = "F_BepInEx_AZERTYMode_T".Localized(),
			Order = 2
		}), "AZERTY 键位", ref failed, list);
		DroneMode = SetupSetting("Coop | Debug", "无人机模式", defValue: false, new ConfigDescription("F_BepInEx_DroneMode_D".Localized(), null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Debug",
			DispName = "F_BepInEx_DroneMode_T".Localized(),
			Order = 1
		}), "无人机模式", ref failed, list);
		KeybindOverlay = SetupSetting("Coop | Debug", "按键提示层", defValue: true, new ConfigDescription("F_BepInEx_KeybindOverlay_T".Localized(), null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Debug",
			DispName = "F_BepInEx_KeybindOverlay_T".Localized(),
			Order = 0
		}), "按键提示层", ref failed, list);
		ForceIP = SetupSetting("Network", "强制 IP", "", new ConfigDescription("F_BepInEx_ForceIP_D".Localized(), null, new ConfigurationManagerAttributes
		{
			Category = "Network",
			DispName = "F_BepInEx_ForceIP_T".Localized(),
			Order = 8
		}), "强制 IP", ref failed, list);
		ForceBindIP = SetupSetting("Network", "强制绑定 IP", "Disabled", new ConfigDescription("F_BepInEx_ForceBindIP_D".Localized(), new AcceptableValueList<string>(FikaPlugin.Instance.GetLocalAddresses()), new ConfigurationManagerAttributes
		{
			Category = "Network",
			DispName = "F_BepInEx_ForceBindIP_T".Localized(),
			Order = 7
		}), "强制绑定 IP", ref failed, list);
		UseIPv6 = SetupSetting("Network", "启用 IPv6", defValue: true, new ConfigDescription("开（默认）：主机同时提供 IPv4+IPv6 双栈并接受 IPv6 加入地址。关：回到仅 IPv4 的旧行为。影响联机连通方式，主机侧决定。", null, new ConfigurationManagerAttributes
		{
			Category = "Network",
			DispName = "Enable IPv6 | 启用 IPv6",
			Order = 50
		}), "启用 IPv6", ref failed, list);
		PreferIPv6 = SetupSetting("Network", "优先 IPv6", defValue: true, new ConfigDescription("开（默认）：主机同时通告两族地址时优先选 IPv6。IPv6 没有 NAT，直连通常延迟更低。仅影响本机选路。", null, new ConfigurationManagerAttributes
		{
			Category = "Network",
			DispName = "Prefer IPv6 | 优先 IPv6",
			Order = 45
		}), "优先 IPv6", ref failed, list);
		SimulatedLatencyMs = SetupSetting("Network", "模拟延迟（毫秒）", 0, new ConfigDescription("给每个数据包人为加上的延迟（毫秒），0 表示关闭模拟（默认 0）。用于在本机复现依赖延迟的问题，平时保持 0。", null, new ConfigurationManagerAttributes
		{
			Category = "Network",
			DispName = "Simulated Latency (ms) | 模拟延迟（毫秒）",
			Order = 20
		}), "模拟延迟（毫秒）", ref failed, list);
		SimulatedPacketLossPercent = SetupSetting("Network", "模拟丢包（%）", 0, new ConfigDescription("人为丢包百分比，0 表示关闭模拟（默认 0）。用于本机复现丢包相关问题，平时保持 0。", null, new ConfigurationManagerAttributes
		{
			Category = "Network",
			DispName = "Simulated Packet Loss (%) | 模拟丢包（%）",
			Order = 15
		}), "模拟丢包（%）", ref failed, list);
		UDPPort = SetupSetting("Network", "UDP 端口", (ushort)25565, new ConfigDescription("F_BepInEx_UDPPort_D".Localized(), new AcceptableValueRange<ushort>(0, ushort.MaxValue), new ConfigurationManagerAttributes
		{
			Category = "Network",
			DispName = "F_BepInEx_UDPPort_T".Localized(),
			Order = 6
		}), "UDP 端口", ref failed, list);
		UseUPnP = SetupSetting("Network", "使用端口映射", defValue: false, new ConfigDescription("F_BepInEx_UseUPnP_D".Localized(), null, new ConfigurationManagerAttributes
		{
			Category = "Network",
			DispName = "F_BepInEx_UseUPnP_T".Localized(),
			Order = 5,
			IsAdvanced = true
		}), "Use UPnP", ref failed, list);
		UseNATPunching = SetupSetting("Network", "使用 NAT 穿透", defValue: false, new ConfigDescription("F_BepInEx_UseNatPunch_D".Localized(), null, new ConfigurationManagerAttributes
		{
			Category = "Network",
			DispName = "F_BepInEx_UseNatPunch_T".Localized(),
			Order = 4,
			IsAdvanced = true
		}), "使用 NAT 穿透", ref failed, list);
		UseFikaNATPunchServer = SetupSetting("Network", "使用 Fika NAT 穿透服务器", defValue: false, new ConfigDescription("F_BepInEx_UseFikaNatPunchServer_D".Localized(), null, new ConfigurationManagerAttributes
		{
			Category = "Network",
			DispName = "F_BepInEx_UseFikaNatPunchServer_T".Localized(),
			Order = 3,
			IsAdvanced = true
		}), "使用 Fika NAT 穿透服务器", ref failed, list);
		ConnectionTimeout = SetupSetting("Network", "连接超时", 45, new ConfigDescription("F_BepInEx_ConnectionTimeout_D".Localized(), new AcceptableValueRange<int>(5, 120), new ConfigurationManagerAttributes
		{
			Category = "Network",
			DispName = "F_BepInEx_ConnectionTimeout_T".Localized(),
			Order = 2
		}), "Connection Timeout", ref failed, list);
		BotStateManager.PeerTimeoutSeconds = System.Math.Max(120, ConnectionTimeout.Value);
		ConnectionTimeout.SettingChanged += (object? _, System.EventArgs _) =>
		{
			BotStateManager.PeerTimeoutSeconds = System.Math.Max(120, ConnectionTimeout.Value);
		};
		SendRate = SetupSetting("Network", "发送频率", IFikaNetworkManager.ESendRate.Medium, new ConfigDescription("F_BepInEx_SendRate_D".Localized(), null, new ConfigurationManagerAttributes
		{
			Category = "Network",
			DispName = "F_BepInEx_SendRate_T".Localized(),
			Order = 1
		}), "发送频率", ref failed, list);
		AllowVOIP = SetupSetting("Network", "允许语音", defValue: false, new ConfigDescription("F_BepInEx_VOIP_D".Localized(), null, new ConfigurationManagerAttributes
		{
			Category = "Network",
			DispName = "F_BepInEx_VOIP_T".Localized(),
			Order = 0
		}), "允许语音", ref failed, list);
		DisableBotMetabolism = SetupSetting("Gameplay", "Disable Bot Metabolism", defValue: false, new ConfigDescription("F_BepInEx_DisableBotMetabolism_D".Localized(), null, new ConfigurationManagerAttributes
		{
			Category = "Gameplay",
			DispName = "F_BepInEx_DisableBotMetabolism_T".Localized(),
			Order = 1
		}), "Disable Bot Metabolism", ref failed, list);
		StrictInventorySync = SetupSetting("Gameplay", "Strict Inventory Sync", defValue: true, new ConfigDescription("F_BepInEx_StrictInventorySync_D".Localized(), null, new ConfigurationManagerAttributes
		{
			Category = "Gameplay",
			DispName = "F_BepInEx_StrictInventorySync_T".Localized(),
			Order = 2
		}), "Strict Inventory Sync", ref failed, list);
		GroundLootPickupBypass = SetupSetting("Gameplay", "Ground Loot Pickup Bypass", defValue: false, new ConfigDescription("关（2026-10-12 起的默认）：地面拾取走原生交互路径，像其他背包操作一样转发给主机。开：恢复旧的 Fika 行为——跳过原生拾取状态、自己构造背包操作（analysis/pickup-stuck-again），一次翻转即可回到旧行为、无需重编。自 2026-10-12 起也覆盖主机自己的玩家。诊断标签：[LootDiag]。", null, new ConfigurationManagerAttributes
		{
			Category = "Gameplay",
			DispName = "Ground Loot Pickup Bypass | 地面物资绕过原生拾取",
			Order = 60
		}), "Ground Loot Pickup Bypass", ref failed, list);
		GroundLootPickupAutoFallback = SetupSetting("Gameplay", "Ground Loot Pickup Auto Fallback", defValue: true, new ConfigDescription("开（默认）：一旦看门狗确认真的卡住拾取（本地玩家整个 5 秒预算都停在拾取状态，远长于原生拾取动画），本机本局剩余时间的地面拾取自动切到 Fika 绕过路径——不用改配置、不用重启，每局最多一次。绕过路径跳过原生拾取状态，所以卡住不会再发生。关：永不自动切换，拾取一直走原生路径，卡住只能等看门狗释放（2026-10-12 之前的行为）。切换不会带到下一局。诊断标签：[LootDiag] pickup-mode。", null, new ConfigurationManagerAttributes
		{
			Category = "Gameplay",
			DispName = "Ground Loot Pickup Auto Fallback | 卡拾取自动回退",
			Order = 55
		}), "Ground Loot Pickup Auto Fallback", ref failed, list);
		PlantInteractionFix = SetupSetting("Gameplay", "Plant Interaction Fix", defValue: true, new ConfigDescription("开（默认）：当安放需求判定在本地背包（含背包内）确实有该物品却回答“不能安放”时，把答案强制改为“可以”，让安放能开始、门能被炸开。关：原样转发原生答案，只保留 [PlantDiag] 行（本版本之前的行为）。", null, new ConfigurationManagerAttributes
		{
			Category = "Gameplay",
			DispName = "Plant Interaction Fix | 安放交互修复",
			Order = 50
		}), "Plant Interaction Fix", ref failed, list);
		PlantConsumesItem = SetupSetting("Gameplay", "Plant Consumes Item", defValue: true, new ConfigDescription("开（默认）：安放成功后执行原生消耗步骤（与游戏自己同样的移除操作），让被安放的炸药离开背包。关：背包不变，只保留 [PlantDiag] consume 行。一次翻转即可回退（analysis/plant-item-consumption）。", null, new ConfigurationManagerAttributes
		{
			Category = "Gameplay",
			DispName = "Plant Consumes Item | 安放消耗物品",
			Order = 45
		}), "Plant Consumes Item", ref failed, list);
		PlantConsumeOnClient = SetupSetting("Gameplay", "Plant Consume On Client", defValue: true, new ConfigDescription("开（默认）：客机安放成功后，把自己的消耗移除精确转发一次给主机，炸药离开背包、两端一致。关：消耗只在主机自己做；客机安放后炸药留在背包、也不发移除（种植修复前的行为）。证据：[PlantDiag] consume / [PlantGuard] host-accept-removal。", null, new ConfigurationManagerAttributes
		{
			Category = "Gameplay",
			DispName = "Plant Consume On Client | 客机转发消耗",
			Order = 44
		}), "Plant Consume On Client", ref failed, list);
		PlantRelayGuard = SetupSetting("Gameplay", "Plant Relay Guard", defValue: true, new ConfigDescription("开（默认）：主机在重建客机发来的移除操作前先自检能否完成（描述符可读、且不是刚接受过的重复），失败则按普通拒绝回答（Failed + 权威背包）并写一行 [PlantGuard]。关：所有描述符原样进入原生重建（本版本之前的行为）。证据：[PlantGuard] 行，analysis/plant-client-host-crash。", null, new ConfigurationManagerAttributes
		{
			Category = "Gameplay",
			DispName = "Plant Relay Guard | 主机中继守卫",
			Order = 43
		}), "Plant Relay Guard", ref failed, list);
		KeypadRelayClientSubmit = SetupSetting("Gameplay", "Keypad Relay Client Submit", defValue: true, new ConfigDescription("开（默认）。统管整条密码门链：① 由主机按原生方式在战局内生成码表并推给客机（主机自己没有控制器时也按原生构造一个，否则主机自己也会报 Tried to enter code on location without passcodes）；② 客机装一个本地原生控制器、用主机那套码在本地判定对错（不再让 Fika 决定对错）；③ 万一表还没到、客机就先提交了，才用既有的密码尝试包转给主机兜底。关：整条链停（等同于改动前：客机无法输入密码，主机输码也可能报错）。判据：[KeypadDiag] 的 stage=codes/keys/submit/broadcast 行，analysis/icebreaker-keypad-3。", null, new ConfigurationManagerAttributes
		{
			Category = "Gameplay",
			DispName = "Keypad Relay Client Submit | 密码门提交中继",
			Order = 41
		}), "Keypad Relay Client Submit", ref failed, list);
		KeypadDiag.RepairEnabled = KeypadRelayClientSubmit.Value;
		KeypadRelayClientSubmit.SettingChanged += (object? _, System.EventArgs _) =>
		{
			KeypadDiag.RepairEnabled = KeypadRelayClientSubmit.Value;
		};
		TransitSuppressCoLocatedExits = SetupSetting("Coop", "转移：抑制同位撤离点", defValue: true, new ConfigDescription("开（默认）：当转移点与撒离点重叠在同一触发器上时，从转移交互被接受到它完成或取消期间屏蔽该撒离点，避免倒计时跑完却什么都没发生（Factory 案例）。关：只写日志，不做任何处理。主客机都生效，改完立即生效。", null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Transit",
			DispName = "Transit: Suppress Co-Located Exfiltration | 镇压同位撒离点",
			Order = 95
		}), "Transit: Suppress Co-Located Exfiltration", ref failed, list);
		TransitCoLocatedExits.SuppressCoLocatedExits = TransitSuppressCoLocatedExits.Value;
		TransitSuppressCoLocatedExits.SettingChanged += (object? _, System.EventArgs _) =>
		{
			TransitCoLocatedExits.SuppressCoLocatedExits = TransitSuppressCoLocatedExits.Value;
		};
		TransitAbortWhenSomeoneLeaves = SetupSetting("Coop", "转移：有人离开则取消", defValue: true, new ConfigDescription("开（默认）：倒计时期间已登记的队友走出转移点，则取消倒计时并终止转移（原生行为）。关：倒计时继续跑，与修复前一致。作用于战局内转移逻辑，主机侧生效。", null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Transit",
			DispName = "Transit: Abort When Someone Leaves | 有人离开则取消",
			Order = 90
		}), "Transit: Abort When Someone Leaves", ref failed, list);
		TransitCountdownGuard.AbortWhenSomeoneLeaves = TransitAbortWhenSomeoneLeaves.Value;
		TransitAbortWhenSomeoneLeaves.SettingChanged += (object? _, System.EventArgs _) =>
		{
			TransitCountdownGuard.AbortWhenSomeoneLeaves = TransitAbortWhenSomeoneLeaves.Value;
		};
		TransitCountdownGuard.AbortWhenSomeoneDies = false;
		InertOutsideFikaRaids = SetupSetting("Coop", "非 Fika 战局中不生效", defValue: true, new ConfigDescription("开（默认）：本端口所有战局内钩子（物资掉落、弹匣卸载、世界与集合点交互、过场诊断、逐帧采样）在非 Fika 战局（从地图选择界面直接开的单人战局）里完全不介入，每个被挡回的钩子写一行 [Inert] skip=... reason=not-a-fika-raid side=single。关：回到修复前的行为——补丁在原生单人战局里也会动作（2026-10-12 23:52 那次崩溃就是在这种状态下打的）。", null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Core",
			DispName = "Inert Outside Fika Raids | 非 Fika 战局内静默",
			Order = 50
		}), "非 Fika 战局中不生效", ref failed, list);
		FikaRaidGate.InertOutsideFikaRaids = InertOutsideFikaRaids.Value;
		InertOutsideFikaRaids.SettingChanged += (object? _, System.EventArgs _) =>
		{
			FikaRaidGate.InertOutsideFikaRaids = InertOutsideFikaRaids.Value;
		};
		MirrorOfflineSpawnFlags = SetupSetting("Coop", "出生：镜像离线标志", defValue: true, new ConfigDescription("开：按原生离线准备镜像 OfflineOldSpawn/OfflineNewSpawn 与 WAVE_COEF_* 缩放，让“是否放行刷新”的判断与无头主机及原版游戏一致（它本身不决定刷不刷）。关：使用未镜像的原始标志。排障用，平时保持开启。主机侧开关，准备战局时读取。", null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Boss & Spawns",
			DispName = "Spawn: Mirror Offline Flags | 镜像离线刷新标志",
			Order = 90
		}), "Spawn: Mirror Offline Flags", ref failed, list);
		EnableAmbientBotCapFallback = SetupSetting("Coop", "出生：环境杂兵兜底上限", defValue: false, new ConfigDescription("关（默认）：地图数据的 BotMax 保持原值，破冰船 BotMax=0 因此不刷常规杂兵（符合“不动原版刷新”）。开：仅当 BotMax<=0 且 BotStop>0 时兜底 SPT 风格的上限（18，仍受本局机器人预算限制），该图会开始刷环境杂兵；一般不要开。排障用，主机侧开关。", null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Boss & Spawns",
			DispName = "Spawn: Ambient Bot Cap Fallback | 环境杂兵兜底上限",
			Order = 80
		}), "Spawn: Ambient Bot Cap Fallback", ref failed, list);
		HostGameController.CollapseBossWavesPerTrigger = false;
		HostGameController.MirrorOfflineSpawnFlags = MirrorOfflineSpawnFlags.Value;
		HostGameController.EnableAmbientBotCapFallback = EnableAmbientBotCapFallback.Value;
		MirrorOfflineSpawnFlags.SettingChanged += (object? _, System.EventArgs _) =>
		{
			HostGameController.MirrorOfflineSpawnFlags = MirrorOfflineSpawnFlags.Value;
		};
		EnableAmbientBotCapFallback.SettingChanged += (object? _, System.EventArgs _) =>
		{
			HostGameController.EnableAmbientBotCapFallback = EnableAmbientBotCapFallback.Value;
		};
		NetPollBudget = SetupSetting("Coop", "每帧最大网络事件数", 96, new ConfigDescription("默认 96（实测一帧曾一次投递 185 条事件）。一帧最多投递这么多条已到达的网络事件（含每包的解析与回调），这一帧没处理完的留在队列里，下一帧按原顺序继续投递——不丢包、不乱序，只是把「一次网络突发全压在一帧」摊到多帧，去掉那个 100ms 级的大帧。判据：开「Stutter Probe」看 clientUpdate 的 max（应从 ~164ms 降到 <60ms）与 [Stutter] 串时长、[NetPoll] 行的 bursts/max/deferredTotal。**设为 0 = 完全回到改动前行为**（一键回退）；觉得还卡可以再降到 48 试。下一个战局生效。", null, new ConfigurationManagerAttributes
		{
			Category = "Debug | Diagnostics",
			DispName = "Net Maximum Events Per Frame | 单帧网络事件上限",
			Order = 12
		}), "每帧最大网络事件数", ref failed, list);
		AiThrottleEnabled = SetupSetting("Coop", "AI: 主机侧降频", defValue: true, new ConfigDescription("开（默认）：主机按距离给远处 bot 的思考降频——离任何人类（含客机）80m 内、或正在和真人交火，永远每帧；80–250m 30Hz；更远 15Hz，并把跳过的帧时间补给记忆计时器。关：完全原行为。只影响主机；客机不跑这段（客机上没有 BotOwner）。判据：日志 [Perf] 行的 bot(run/skip)。", null, new ConfigurationManagerAttributes
		{
			Category = "Debug | Diagnostics",
			DispName = "AI: Host Throttle | 主机侧 AI 降频",
			Order = 20
		}), "AI: Host Throttle", ref failed, list);
		AiThrottleNear = SetupSetting("Coop", "AI: 降频近距半径", 80f, new ConfigDescription("这个距离内（到任何人类，含远程客机）永远每帧思考。默认 80 米。", null, new ConfigurationManagerAttributes
		{
			Category = "Debug | Diagnostics",
			DispName = "AI: Near Radius | 近距半径",
			Order = 21
		}), "AI: Near Radius", ref failed, list);
		AiThrottleFar = SetupSetting("Coop", "AI: 降频远距半径", 250f, new ConfigDescription("近距到远距之间用「中距频率」，超出用「远距频率」。默认 250 米。", null, new ConfigurationManagerAttributes
		{
			Category = "Debug | Diagnostics",
			DispName = "AI: Far Radius | 远距半径",
			Order = 22
		}), "AI: Far Radius", ref failed, list);
		AiThrottleMidHz = SetupSetting("Coop", "AI: 中距频率", 30f, new ConfigDescription("中距 bot 的思考频率（Hz）。0 = 不降频。默认 30。", null, new ConfigurationManagerAttributes
		{
			Category = "Debug | Diagnostics",
			DispName = "AI: Mid Hz | 中距频率",
			Order = 23
		}), "AI: Mid Hz", ref failed, list);
		AiThrottleFarHz = SetupSetting("Coop", "AI: 远距频率", 15f, new ConfigDescription("远距 bot 的思考频率（Hz）。0 = 不降频。默认 15。", null, new ConfigurationManagerAttributes
		{
			Category = "Debug | Diagnostics",
			DispName = "AI: Far Hz | 远距频率",
			Order = 24
		}), "AI: Far Hz", ref failed, list);
		BotStateSkipWhenNoPeers = SetupSetting("Coop", "网络：零客机时停止广播 bot 状态", defValue: true, new ConfigDescription("主机没有任何已连接客机时，跳过每帧的 bot 状态序列化与发送。默认开。判据：[Perf] 行的 zeroPeerSkip。", null, new ConfigurationManagerAttributes
		{
			Category = "Debug | Diagnostics",
			DispName = "Net: Skip Bot Broadcast With No Peers | 零客机停发",
			Order = 25
		}), "Net: Skip Bot Broadcast With No Peers", ref failed, list);
		AiPerfProbe = SetupSetting("Coop", "诊断：AI 性能行", defValue: true, new ConfigDescription("每 5 秒往日志写一行 [Perf]（bot 数、降频命中、脑调用、欠账、零客机跳过）。默认开；只影响日志。", null, new ConfigurationManagerAttributes
		{
			Category = "Debug | Diagnostics",
			DispName = "Diagnostics: AI Perf Line | AI 性能行",
			Order = 26
		}), "Diagnostics: AI Perf Line", ref failed, list);
		AiThrottle.Enabled = AiThrottleEnabled.Value;
		AiThrottle.NearDistance = AiThrottleNear.Value;
		AiThrottle.FarDistance = AiThrottleFar.Value;
		AiThrottle.MidHz = AiThrottleMidHz.Value;
		AiThrottle.FarHz = AiThrottleFarHz.Value;
		BotStateManager.SkipWhenNoPeers = BotStateSkipWhenNoPeers.Value;
		BotStateManager.ProbeEnabled = AiPerfProbe.Value;
		AiThrottleEnabled.SettingChanged += (object? _, System.EventArgs _) =>
		{
			AiThrottle.Enabled = AiThrottleEnabled.Value;
		};
		AiThrottleNear.SettingChanged += (object? _, System.EventArgs _) =>
		{
			AiThrottle.NearDistance = AiThrottleNear.Value;
		};
		AiThrottleFar.SettingChanged += (object? _, System.EventArgs _) =>
		{
			AiThrottle.FarDistance = AiThrottleFar.Value;
		};
		AiThrottleMidHz.SettingChanged += (object? _, System.EventArgs _) =>
		{
			AiThrottle.MidHz = AiThrottleMidHz.Value;
		};
		AiThrottleFarHz.SettingChanged += (object? _, System.EventArgs _) =>
		{
			AiThrottle.FarHz = AiThrottleFarHz.Value;
		};
		BotStateSkipWhenNoPeers.SettingChanged += (object? _, System.EventArgs _) =>
		{
			BotStateManager.SkipWhenNoPeers = BotStateSkipWhenNoPeers.Value;
		};
		AiPerfProbe.SettingChanged += (object? _, System.EventArgs _) =>
		{
			BotStateManager.ProbeEnabled = AiPerfProbe.Value;
		};
		try
		{
			string path = Path.Combine(Path.GetDirectoryName(typeof(FikaConfig).Assembly.Location) ?? ".", "fika-schema-2.flag");
			if (!File.Exists(path))
			{
				if (!AiThrottleEnabled.Value)
				{
					AiThrottleEnabled.Value = true;
					FikaGlobals.LogInfo("[Config] one-time migration: 'AI: 主机侧降频' was false (written by an older build) -> set to true", "SetupConfig");
				}
				if (!AiPerfProbe.Value)
				{
					AiPerfProbe.Value = true;
				}
				File.WriteAllText(path, System.DateTime.Now.ToString("s"));
			}
		}
		catch (System.Exception ex)
		{
			FikaGlobals.LogWarning("[Config] one-time migration skipped: " + ex.GetType().Name + ": " + ex.Message, "SetupConfig");
		}
		FinalMissionEndingRepair = SetupSetting("Coop", "终局任务：结局修复", defValue: true, new ConfigDescription("默认开。终点站结局（救世主结局等）的修复：完成信号两种 id 都接受（原生送的是场景名，不是 cutsceneId）、结局场景的采样/救援/收尾看门狗、完成确认重发，以及把 CoopGame.Stop 的 DeferStop 在 90 秒后强制放行——否则结局界面会永久卡住、不结算。关：回到改动前行为（仍会写 [FinalDiag] 判据）。", null, new ConfigurationManagerAttributes
		{
			Category = "Debug | Diagnostics",
			DispName = "Final Mission: Ending Repair | 结局结算修复",
			Order = 21
		}), "终局任务：结局修复", ref failed, list);
		FikaFinalMissionDirector.EndingRepair = FinalMissionEndingRepair.Value;
		FinalMissionEndingRepair.SettingChanged += (object? _, System.EventArgs _) =>
		{
			FikaFinalMissionDirector.EndingRepair = FinalMissionEndingRepair.Value;
		};
		PoseWriteGuards = SetupSetting("Coop", "Pose Write Guards", defValue: true, new ConfigDescription("默认开。开：观察者玩家的姿态/移动/动画写入加「值未变就不写」守卫，避免每帧重复推 animator。关：完全恢复改前行为（每个写入点每帧都写），只多一次静态 bool 读取。本机生效。", null, new ConfigurationManagerAttributes
		{
			Category = "Debug | Diagnostics",
			DispName = "Pose Write Guards | 姿态写入守卫",
			Order = 15
		}), "Pose Write Guards", ref failed, list);
		Fika.Core.Main.Utils.PoseWriteGuards.Enabled = PoseWriteGuards.Value;
		PoseWriteGuards.SettingChanged += (object? _, System.EventArgs _) =>
		{
			Fika.Core.Main.Utils.PoseWriteGuards.Enabled = PoseWriteGuards.Value;
		};
		SentrySyncCardAccess = SetupSetting("Coop", "哨兵：同步刷卡放行", defValue: true, new ConfigDescription("默认开。终点站哨兵（RAUF）的「刷卡放行」原本只存在于主机那台机器的哨兵集合里，客机永远被当成敌人——本条把这条事实按原生形状同步给每台机器（对每台机器的哨兵调用原生 OnTerminalAccessGained，并用原生 HaveAccess 复核）。关：只写 [SentryDiag] 判据，不做同步（改动前行为）。", null, new ConfigurationManagerAttributes
		{
			Category = "Debug | Diagnostics",
			DispName = "Sentry: Sync Card Access | 哨兵刷卡放行同步",
			Order = 22
		}), "Sentry: Sync Card Access", ref failed, list);
		FikaSentryAccess.RepairEnabled = SentrySyncCardAccess.Value;
		SentrySyncCardAccess.SettingChanged += (object? _, System.EventArgs _) =>
		{
			FikaSentryAccess.RepairEnabled = SentrySyncCardAccess.Value;
		};
		TransitClientPressFallback = SetupSetting("Coop", "转移：客机按下兜底", defValue: true, new ConfigDescription("默认开。客机在转移点按下后 2.5 秒内本机没有产出、主机也没有受理时，由客机用同一个原生构造器重发一次等价请求（前提与原生一致：在点内、有访问权、满足入场条件、处于 idle 状态），每次按下最多一次、每局最多 8 次；主机的全部门照旧，不做任何绕过。关：只写判据行（改动前行为）。", null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Transit",
			DispName = "Transit: Client Press Fallback | 客机转移请求补发",
			Order = 56
		}), "转移：客机按下兜底", ref failed, list);
		TransitClientPressFallback.SettingChanged += (object? _, System.EventArgs _) =>
		{
			FikaLocalCutsceneTrigger.UseNativeClientTrigger = true;
		};
		FikaLocalCutsceneTrigger.SingleLocalViewer = true;
		FikaLocalCutsceneTrigger.LocalTriggerDelaySeconds = 0f;
		TransitRearmAfterRefusal = SetupSetting("Coop", "转移：被拒后重新就绪", defValue: true, new ConfigDescription("开（默认）：客机被主机拒绝后，把这一轮被拒的后果一次收拾干净——复位本机按键闩锁（可以立刻再按一次；修复前提示不清也无法再按，观感就是「卡在互动」），并重报一次「我在点内」，避免主机把客机当成已经离开转移点。两件事都由这一个开关控制（config-audit-2 把重复的「Reassert Presence After Refusal」并了进来）。关：两件事都不做（修复前行为）。客机侧开关。", null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Transit",
			DispName = "Transit: Rearm After Refusal | 被拒后恢复（按键 + 在点内重报）",
			Order = 54
		}), "Transit: Rearm After Refusal", ref failed, list);
		TransitPerPlayerTransferStash = SetupSetting("Coop", "转移：按玩家转移容器", defValue: true, new ConfigDescription("开（默认）：进入终点站时给每个玩家（含客机）补建“装备转移容器”——仅在缺失或尺寸为 0×0 时补建，绝不清空已有内容，也就是原生 OnPlayerEnter 该做的事；关：回到旧行为（客机拿不到转移容器）。主机侧开关。", null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Transit",
			DispName = "Transit: Per-Player Transfer Stash | 每人补建转移容器",
			Order = 52
		}), "Transit: Per-Player Transfer Stash", ref failed, list);
		TransitActivateCountdownPanel = SetupSetting("Coop", "转移：唤醒倒计时面板", defValue: true, new ConfigDescription("默认开。转移倒计时开始时，主动把转移计时面板（LocationTransitTimerPanel）自己打开一次（只开面板本身；祖先没开就只写判据、不强行打开），让客机也能看到倒计时。关：只写判据行（改动前行为）。离开点仍然隐藏并暂停，回来继续。", null, new ConfigurationManagerAttributes
		{
			Category = "Coop | Transit",
			DispName = "Transit: Activate Countdown Panel | 唤醒转移倒计时面板",
			Order = 59
		}), "Transit: Activate Countdown Panel", ref failed, list);
		if (failed)
		{
			string text2 = string.Join(", ", list);
			Singleton<PreloaderUI>.Instance.ShowErrorScreen("F_UI_LocaleError_H".Localized(), string.Format("F_UI_LocaleError_D".Localized(), text2), (Il2CppSystem.Action)null);
			FikaGlobals.LogError("SetupConfig: Headers failed: " + text2, "SetupConfig");
		}
		SetupConfigEventHandlers();
	}

	private void RetireRemovedEntries()
	{
		string[][] array = new string[57][]
		{
			new string[2] { "Coop", "Show Final Countdown Screen" },
			new string[2] { "Coop", "Raid Start Audio Fades" },
			new string[2] { "Coop", "Raid Start Menu Music" },
			new string[2] { "Coop", "Countdown: Activate Game UI" },
			new string[2] { "Coop", "Countdown: Bind Extraction Timer Panel" },
			new string[2] { "Coop", "Countdown: Deploy Wait" },
			new string[2] { "Coop", "Countdown: Restore Raid View" },
			new string[2] { "Coop", "Countdown: Start Raid View Routine" },
			new string[2] { "Coop", "Countdown: Sync Transit Controllers" },
			new string[2] { "Coop", "Countdown: Dispatch Raid Started Event" },
			new string[2] { "Coop", "Countdown: VOIP Audio Fix" },
			new string[2] { "Coop", "Countdown: Opening Countdown Overlay" },
			new string[2] { "Coop", "Countdown: Opening Countdown Close" },
			new string[2] { "Coop", "Countdown: Opening Countdown View Restore" },
			new string[2] { "Coop", "Countdown: Opening Countdown Reassert" },
			new string[2] { "Coop", "Cutscene: Rescue Local Scene" },
			new string[2] { "Coop", "Cutscene: Forward AfterPlayerTick" },
			new string[2] { "Coop", "Cutscene: Repair Bridge Playback" },
			new string[2] { "Coop", "Cutscene: Dismiss Skip Overlay" },
			new string[2] { "Coop", "Cutscene: Join Cutscenes Started By The Host" },
			new string[2] { "Coop", "Cutscene: Accept Signals From Unlisted Viewers" },
			new string[2] { "Coop", "Cutscene: Every Participant Joins The Cutscene" },
			new string[2] { "Coop", "Cutscene: Client Triggers Locally" },
			new string[2] { "Coop", "Cutscene: Client Trigger Single Viewer" },
			new string[2] { "Coop", "Cutscene: Client Trigger Delay Seconds" },
			new string[2] { "Coop", "Cutscene: Real Time Ticks" },
			new string[2] { "Coop", "Rally: Use Fika Player Count" },
			new string[2] { "Coop", "Rally: Allow Skip Without All Viewers" },
			new string[2] { "Coop", "Transit: Abort When Someone Dies" },
			new string[2] { "Coop", "Transit: Press Fallback Limit" },
			new string[2] { "Coop", "Transit: Client Transfer Stash" },
			new string[2] { "Coop", "Transit: Reassert Presence After Refusal" },
			new string[2] { "Coop", "Commit Watch Hard Release" },
			new string[2] { "Coop", "Reconnect: Rejoin After Disconnect" },
			new string[2] { "Coop", "Reconnect: Settle Expired Rejoin" },
			new string[2] { "Coop", "Boss: One Boss Per Trigger Point" },
			new string[2] { "Coop", "Net Poll Budget" },
			new string[2] { "Coop", "Net Timeout Diagnostic" },
			new string[2] { "Coop", "Main Menu Ref Trace" },
			new string[2] { "Coop", "Diagnostics Verbose" },
			new string[2] { "Coop", "Diagnostics" },
			new string[2] { "Coop", "Crash Forensics" },
			new string[2] { "Coop", "Commit Watch" },
			new string[2] { "Coop", "Commit Watch Warn MiB" },
			new string[2] { "Coop", "Commit Watch Critical MiB" },
			new string[2] { "Coop", "Commit Watch Relief" },
			new string[2] { "Coop", "Skip Countdown Body" },
			new string[2] { "Coop", "Skip Post Wait Block" },
			new string[2] { "Coop", "Frame Cost Probe" },
			new string[2] { "Coop", "Pose Write Probe" },
			new string[2] { "Coop", "Stutter Probe" },
			new string[2] { "Coop", "Log Archive" },
			new string[2] { "Coop", "Mirror Diagnostics" },
			new string[2] { "Coop", "Cutscene: Sync Probe" },
			new string[2] { "Coop", "Log Archive Async" },
			new string[2] { "Coop", "Transit: Verdict Log Lines" },
			new string[2] { "Gameplay", "Keypad Diagnostics" }
		};
		int num = 0;
		string[][] array2 = array;
		foreach (string[] array3 in array2)
		{
			try
			{
				if (_config.Remove(new ConfigDefinition(array3[0], array3[1])))
				{
					num++;
				}
			}
			catch (System.Exception ex)
			{
				FikaGlobals.LogWarning($"Could not retire the setting {array3[0]} / {array3[1]}: {ex.Message}", "RetireRemovedEntries");
			}
		}
		_ = 0;
	}

	private void SetupConfigEventHandlers()
	{
		OfficialVersion.SettingChanged += OfficialVersion_SettingChanged;
	}

	private void OfficialVersion_SettingChanged(object sender, System.EventArgs e)
	{
		FikaVersionLabel_Patch.UpdateVersionLabel();
	}

	private string CleanConfigString(string header)
	{
		string value = string.Copy(header);
		bool flag = false;
		char[] array = new char[7] { '\n', '\t', '\\', '"', '\'', '[', ']' };
		foreach (char c in array)
		{
			if (header.Contains(c))
			{
				FikaGlobals.LogWarning($"Header '{value}' contains an illegal character: {c}\nReport this to the developers!", "CleanConfigString");
				header = header.Replace(c, '\0');
				flag = true;
			}
		}
		if (flag)
		{
			FikaGlobals.LogWarning($"Header '{value}' was changed to '{header}'", "CleanConfigString");
		}
		return header;
	}

	internal void GetClientConfig()
	{
		ClientConfigModel clientConfig = FikaRequestHandler.GetClientConfig();
		UseBTR = clientConfig.UseBTR;
		FriendlyFire = clientConfig.FriendlyFire;
		DynamicVExfils = clientConfig.DynamicVExfils;
		AllowFreeCam = clientConfig.AllowFreeCam;
		AllowSpectateFreeCam = clientConfig.AllowSpectateFreeCam;
		AllowItemSending = clientConfig.AllowItemSending;
		BlacklistedItems = clientConfig.BlacklistedItems;
		ForceSaveOnDeath = clientConfig.ForceSaveOnDeath;
		UseInertia = clientConfig.UseInertia;
		SharedQuestProgression = clientConfig.SharedQuestProgression;
		CanEditRaidSettings = clientConfig.CanEditRaidSettings;
		EnableTransits = clientConfig.EnableTransits;
		AnyoneCanStartRaid = clientConfig.AnyoneCanStartRaid;
		AllowNamePlates = clientConfig.AllowNamePlates;
		RandomLabyrinthSpawns = clientConfig.RandomLabyrinthSpawns;
		PMCFoundInRaid = clientConfig.PMCFoundInRaid;
		AllowSpectateBots = clientConfig.AllowSpectateBots;
		InstantLoad = clientConfig.InstantLoad;
		FastLoad = clientConfig.FastLoad && !InstantLoad;
		ReviveConfig = clientConfig.ReviveConfig;
		clientConfig.LogValues();
	}
}
