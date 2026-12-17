using System;
using System.Reflection;
using EFT.GameTriggers;
using Fika.Core.Main.Components;
using Fika.Core.Main.Utils;
using HarmonyLib;
using SPTushonka.Reflection.Patching;

namespace Fika.Core.Main.Patches.World;

/// <summary>
/// BK (analysis/icebreaker-blackdivision)：<c>EFT.GameTriggers.HandlerBotsEvent.OnTrigger</c> 的
/// 观测点。客机本机的轮机房 botEvent（<c>hides0..hides3</c>）到不了主机的
/// <c>GlobalEventDispatcher</c>，因此这里在原生方法执行完毕后只把“本机抬升了哪个
/// _botsEventId”这一事实交给 <see cref="FikaBotEventRelay"/>，由它发给主机重放。
///
/// <para>只做 postfix：不拦截原生方法、不改变 HasAuthority、不改客机本机的原生派发，
/// 也不在客机上创建任何 bot。主机本地触发时 <see cref="FikaBackendUtils.IsClient"/> 为 false，
/// 不发包。</para>
/// </summary>
internal sealed class HandlerBotsEventOnTriggerPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(HandlerBotsEvent), nameof(HandlerBotsEvent.OnTrigger));

    [PatchPostfix]
    public static void Postfix(HandlerBotsEvent __instance)
    {
        try
        {
            // 只在 Fika 战局内；原生单人 raid 一律不动。
            if (FikaRaidGate.Skip("HandlerBotsEvent.OnTrigger")) return;
            // 主机不发送：主机自己的 HandlerBotsEvent 原生链路照常派发。
            if (!FikaBackendUtils.IsClient) return;
            FikaBotEventRelay.ClientObserve(__instance);
        }
        catch (Exception error)
        {
            FikaGlobals.LogError("[BotEventRelay] stage=postfix-error -> " + error.GetType().Name
                + ": " + error.Message, nameof(HandlerBotsEventOnTriggerPatch));
        }
    }
}
