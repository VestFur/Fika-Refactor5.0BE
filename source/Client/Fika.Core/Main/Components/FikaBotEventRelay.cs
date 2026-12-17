using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT;
using EFT.GameTriggers;
using Fika.Core.Main.GameMode;
using Fika.Core.Main.Utils;
using Fika.Core.Networking;
using Fika.Core.Networking.Packets.World;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace Fika.Core.Main.Components;

/// <summary>
/// BK (analysis/icebreaker-blackdivision)：破冰船轮机房 Black Division（BlackDiv）不刷新的修复。
///
/// <para>原生链：地图触发器 -> <c>TriggersEmitter</c> -> <c>HandlerBotsEvent.OnTrigger</c>（只把
/// <c>_botsEventId</c> 交给本机的 <c>GlobalEventDispatcher.OnEventField</c>）-> 主机
/// <c>BossSpawnScenario</c> 按 <c>TriggerId</c> 激活波次 -> <c>ActivateBotsByWave</c>。客机本机的
/// 事件永远到不了主机的 dispatcher，所以主机从未激活轮机房波次。</para>
///
/// <para>修复：只有主机模拟 bot，客机只上报“本机已经抬升了哪个 botEvent id”；主机在自己的主线程上
/// 按原生入口 <c>GlobalEventDispatcher.OnEventField.Invoke(eventId)</c> 重放同一个事实，让原生
/// <c>BossSpawnScenario</c> 链继续完成刷怪。主机不创建 bot、不直接调用
/// <c>ActivateBotsByWave</c>，也不改动客机本地的原生派发。</para>
///
/// <para>过滤与去重（全部在主机）：只接受 icebreaker 地点；只接受
/// <c>BossSpawnScenario.BossSpawnWaves</c> 中 <c>TriggerId == eventId &amp;&amp;
/// TriggerName == "botEvent" &amp;&amp; BossZone == "BotZoneEngineHide"</c> 的波次；一个世界内同一个
/// event id 只重放一次；全波次已 <c>Activated</c> 时不重放。客户端重复触发只是发事实，
/// 主机去重与原生 <c>BossSpawnScenario</c> 的 <c>wave.Activated</c> 守卫共同防止重复刷怪。</para>
///
/// <para>线程：客机发送与主机重放都固定到主线程（<see cref="MainThreadDispatcher"/>）；
/// <c>FikaClient.SendData</c> 复用共享的 writer，也不应从任意线程调用。</para>
///
/// <para>回退：将 <see cref="Enabled"/> 设为 false 即可停用（客机不发包、主机不重放）；
/// 原生链路不受影响。</para>
/// </summary>
internal static class FikaBotEventRelay
{
    /// <summary>总开关：false 时客机不发包、主机不重放。</summary>
    internal static bool Enabled = true;

    private const string LocationId = "icebreaker";
    private const string EngineZone = "BotZoneEngineHide";
    private const string BotTriggerName = "botEvent";
    private const int MaxEventIdLength = 64;

    // 以下状态只在一个世界内有效，按世界实例（指针）自检重置；RaidInteractionSync 结束时也会 Reset。
    private static IntPtr _worldPointer;
    private static readonly HashSet<string> HostHandled = new(StringComparer.Ordinal);
    private static readonly HashSet<string> ClientLogged = new(StringComparer.Ordinal);
    private static readonly HashSet<string> HostLogged = new(StringComparer.Ordinal);

    internal static void RegisterOnServer(FikaServer server) =>
        server.RegisterPacket<BotEventPacket, NetPeer>(HostHandle);

    internal static void RegisterOnClient(FikaClient client) =>
        client.RegisterPacket<BotEventPacket>(OnClientPacket);

    /// <summary>raid 结束时清空每局状态（去重与日志各一份）。</summary>
    internal static void Reset()
    {
        _worldPointer = IntPtr.Zero;
        HostHandled.Clear();
        ClientLogged.Clear();
        HostLogged.Clear();
    }

    // 客户端只发送 BotEventPacket；主机不广播它。注册空处理器只是为了在回环/被转发时安全吞掉。
    private static void OnClientPacket(BotEventPacket packet)
    {
    }

    /// <summary>
    /// 客户端 <c>HandlerBotsEvent.OnTrigger</c> 的 postfix 入口。只上报事实，不在本机做任何
    /// 额外派发或刷怪。
    /// </summary>
    internal static void ClientObserve(HandlerBotsEvent handler)
    {
        if (!Enabled || handler == null) return;
        if (!FikaRaidGate.InFikaRaid || !FikaBackendUtils.IsClient) return;

        // 原生反向 P/Invoke 回调可能带着与初始化时不同的托管线程标识进来；
        // 任何 IL2CPP 字段读取都推迟到主线程，避免非主线程触碰原生对象。
        if (!MainThreadDispatcher.IsOnMainThread)
        {
            MainThreadDispatcher.Post(() => ClientObserveOnMainThread(handler));
            return;
        }

        ClientObserveOnMainThread(handler);
    }

    private static void ClientObserveOnMainThread(HandlerBotsEvent handler)
    {
        string eventId = null;
        string triggerId = null;
        try
        {
            if (!Enabled || handler == null) return;
            if (!FikaRaidGate.InFikaRaid || !FikaBackendUtils.IsClient) return;

            eventId = handler._botsEventId;
            triggerId = handler._triggerId;
            if (string.IsNullOrEmpty(eventId))
            {
                return;
            }
            if (eventId.Length > MaxEventIdLength)
            {
                ClientLogOnce("skip=event-id-too-long", eventId, triggerId, "location='" + LocationId + "'");
                return;
            }

            var world = RaidInteractionSync.World;
            if (world == null)
            {
                ClientLogOnce("skip=no-world", eventId, triggerId, "location='" + LocationId + "'");
                return;
            }

            var location = world.LocationId;
            if (!string.Equals(location, LocationId, StringComparison.OrdinalIgnoreCase))
            {
                ClientLogOnce("skip=wrong-location", eventId, triggerId, "location='" + location + "'");
                return;
            }

            EnsureWorld(world);
            Send(eventId, triggerId);
        }
        catch (Exception error)
        {
            FikaGlobals.LogError("[BotEventRelay] stage=client-exception event='" + eventId
                + "' trigger='" + triggerId + "' -> " + error.GetType().Name + ": " + error.Message,
                nameof(FikaBotEventRelay));
        }
    }

    private static void Send(string eventId, string triggerId)
    {
        try
        {
            // Post 后会跨一帧；届时若 raid 已结束（或开关已关）就不再发。
            if (!Enabled || !FikaRaidGate.InFikaRaid || !FikaBackendUtils.IsClient) return;

            var manager = FikaSingleton<IFikaNetworkManager>.Instance;
            if (manager == null)
            {
                ClientLogOnce("send-failed reason=no-network-manager", eventId, triggerId,
                    "location='" + LocationId + "'");
                return;
            }

            var packet = new BotEventPacket { EventId = eventId };
            manager.SendData(ref packet, DeliveryMethod.ReliableOrdered);

            ClientLogOnce("sent", eventId, triggerId,
                "location='" + LocationId + "' emitter='" + EmitterName() + "' authority=" + AuthorityName());
        }
        catch (Exception error)
        {
            FikaGlobals.LogError("[BotEventRelay] stage=client-send-exception event='" + eventId
                + "' trigger='" + triggerId + "' -> " + error.GetType().Name + ": " + error.Message,
                nameof(FikaBotEventRelay));
        }
    }

    private static void HostHandle(BotEventPacket packet, NetPeer peer) =>
        HostHandleEvent(packet.EventId, peer);

    /// <summary>
    /// 主机侧唯一入口（顶层包处理器调用）。在主机主线程上校验、去重，然后以原生入口重放。
    /// </summary>
    internal static void HostHandleEvent(string eventId, NetPeer peer)
    {
        if (!Enabled) return;

        if (!MainThreadDispatcher.IsOnMainThread)
        {
            MainThreadDispatcher.Post(() => HostHandleEvent(eventId, peer));
            return;
        }

        var added = false;
        try
        {
            if (!Enabled || !FikaBackendUtils.IsServer) return;
            if (string.IsNullOrEmpty(eventId))
            {
                HostLogOnce("host-receive", "skip=no-event", string.Empty, "peer=" + PeerId(peer));
                return;
            }
            if (eventId.Length > MaxEventIdLength)
            {
                HostLogOnce("host-receive", "skip=event-id-too-long", eventId, "peer=" + PeerId(peer));
                return;
            }
            if (peer == null)
            {
                HostLogOnce("host-receive", "skip=no-peer", eventId, "peer=null");
                return;
            }
            if (peer.Player == null)
            {
                HostLogOnce("host-receive", "skip=no-peer-player", eventId, "peer=" + peer.Id);
                return;
            }

            var world = RaidInteractionSync.World;
            if (world == null)
            {
                HostLogOnce("host-receive", "skip=no-world", eventId, "peer=" + peer.Id);
                return;
            }

            var location = world.LocationId;
            if (!string.Equals(location, LocationId, StringComparison.OrdinalIgnoreCase))
            {
                HostLogOnce("host-receive", "skip=wrong-location", eventId,
                    "peer=" + peer.Id + " location='" + location + "'");
                return;
            }

            EnsureWorld(world);

            if (!HostHandled.Add(eventId))
            {
                HostLogOnce("host-receive", "skip=duplicate", eventId, "peer=" + peer.Id);
                return;
            }
            added = true;

            var host = FikaSingleton<IFikaGame>.Instance?.GameController as HostGameController;
            var waves = host?.BossSpawnScenario?.BossSpawnWaves;
            if (waves == null)
            {
                // 没有可应用的状态：允许稍后合法重试。
                HostHandled.Remove(eventId);
                added = false;
                HostLogOnce("host-receive", "skip=no-scenario", eventId,
                    "peer=" + peer.Id + " location='" + location + "'");
                return;
            }

            CountEngineWaves(waves, eventId, out var matching, out var activated);
            if (matching == 0)
            {
                HostHandled.Remove(eventId);
                added = false;
                HostLogOnce("host-receive", "skip=no-engine-wave", eventId,
                    "peer=" + peer.Id + " matching=0 activated=0");
                return;
            }
            if (activated >= matching)
            {
                HostLogOnce("host-receive", "skip=already-activated", eventId,
                    "peer=" + peer.Id + " matching=" + matching + " activated=" + activated);
                return;
            }

            var dispatcher = Singleton<GlobalEventDispatcher>.Instantiated
                ? Singleton<GlobalEventDispatcher>.Instance
                : null;
            var onEvent = dispatcher?.OnEventField;
            if (onEvent == null)
            {
                // 不在包处理里临时创建/替换 dispatcher；清掉去重标记以便之后合法重试。
                HostHandled.Remove(eventId);
                added = false;
                HostLogOnce("host-receive", "skip=no-dispatcher", eventId,
                    "peer=" + peer.Id + " matching=" + matching + " activated=" + activated, error: true);
                return;
            }

            HostLogOnce("host-receive", "replay", eventId,
                "peer=" + peer.Id + " matching=" + matching + " activated=" + activated);

            // 与原生 HandlerBotsEvent.OnTrigger 的最后一步完全一致：只把 _botsEventId 交给 dispatcher。
            // 之后由主机原生 BossSpawnScenario.ActivateByTriggerId -> ActivateWave ->
            // HostGameController.OnBossWaveActivated -> ActivateBotsByWave 接管。
            onEvent.Invoke(eventId);

            CountEngineWaves(waves, eventId, out _, out var after);
            FikaGlobals.LogInfo("[BotEventRelay] stage=host-replayed side=host event='" + eventId
                + "' peer=" + peer.Id + " matching=" + matching + " activated=" + activated + "->" + after
                + " -> OnEvent dispatched", nameof(FikaBotEventRelay));
        }
        catch (Exception error)
        {
            if (added) HostHandled.Remove(eventId);
            FikaGlobals.LogError("[BotEventRelay] stage=host-exception event='" + eventId
                + "' -> " + error.GetType().Name + ": " + error.Message, nameof(FikaBotEventRelay));
        }
    }

    private static void CountEngineWaves(Il2CppReferenceArray<BossLocationSpawn> waves, string eventId,
        out int matching, out int activated)
    {
        matching = 0;
        activated = 0;
        if (waves == null) return;

        for (var i = 0; i < waves.Length; i++)
        {
            var wave = waves[i];
            if (wave == null) continue;
            if (!string.Equals(wave.TriggerId, eventId, StringComparison.Ordinal)) continue;
            if (!string.Equals(wave.TriggerName, BotTriggerName, StringComparison.Ordinal)) continue;
            if (!string.Equals(wave.BossZone, EngineZone, StringComparison.Ordinal)) continue;
            matching++;
            if (wave.Activated) activated++;
        }
    }

    private static void EnsureWorld(GameWorld world)
    {
        var pointer = world.Pointer;
        if (_worldPointer == pointer) return;

        HostHandled.Clear();
        ClientLogged.Clear();
        HostLogged.Clear();
        _worldPointer = pointer;
    }

    private static int PeerId(NetPeer peer)
    {
        try
        {
            return peer == null ? -1 : peer.Id;
        }
        catch (Exception)
        {
            return -1;
        }
    }

    private static string EmitterName()
    {
        try
        {
            var emitter = TriggersEmitter.Instance;
            return emitter == null ? "none" : emitter.GetType().Name;
        }
        catch (Exception)
        {
            return "unavailable";
        }
    }

    private static string AuthorityName()
    {
        try
        {
            return BaseTriggerHandler.HasAuthorityStatic() ? "yes" : "no";
        }
        catch (Exception)
        {
            return "unknown";
        }
    }

    private static void ClientLogOnce(string outcome, string eventId, string triggerId, string detail)
    {
        if (!ClientLogged.Add(outcome + "|" + eventId)) return;
        FikaGlobals.LogInfo("[BotEventRelay] stage=client-observed side=client event='" + eventId
            + "' trigger='" + triggerId + "' " + detail + " -> " + outcome, nameof(FikaBotEventRelay));
    }

    private static void HostLogOnce(string stage, string outcome, string eventId, string detail, bool error = false)
    {
        if (!HostLogged.Add(stage + "|" + outcome + "|" + eventId)) return;
        var line = "[BotEventRelay] stage=" + stage + " side=host event='" + eventId + "' "
            + detail + " -> " + outcome;
        if (error)
        {
            FikaGlobals.LogError(line, nameof(FikaBotEventRelay));
        }
        else
        {
            FikaGlobals.LogInfo(line, nameof(FikaBotEventRelay));
        }
    }
}
