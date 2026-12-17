using System.Reflection;
using CommonAssets.Scripts.Cutscenes;
using EFT.GameTriggers;
using EFT.GlobalEvents;
using Fika.Core.Main.Components;
using Fika.Core.Main.Utils;
using HarmonyLib;
using SPTushonka.Reflection.Patching;

namespace Fika.Core.Main.Patches.World;

// ICEBREAKER-RALLY-GATE (analysis/rally-gate-deadlock).
//
// 本文件中的每个补丁都属于 FikaRallyGate：原生
// EFT.GameTriggers.TriggerRallyZone 的两个 rally 计数器（门等待的是哪个数字，以及区域在
// 等待期间报告什么）、把该数字传给客户端的广播，以及观看者发出的三个跳过信号。
// 这里的任何东西都不改变原生调用、其参数或其顺序：一个计数会被替换为
// 本次 raid 真实拥有的玩家数，而其他一切都只是写一行 [RallyDiag]。当
// FikaRallyGate.UseFikaPlayerCount 关闭时补丁仍然装载——此时它们透传原生值并保留
// 诊断，这就是报告中描述的单开关回滚。

/// <summary>
/// rally 门等待的数字。在主机和每个对等端上写入，因此两台机器等待
/// 相同的玩家：原生答案正是 "waiting for players N/M" 文本所计数到的数，而在 Fika
/// raid 上它并不是本次 raid 的玩家数（该行会同时给出这两个值）。
/// </summary>
internal sealed class RallyZonePlayerCountPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(TriggerRallyZone), "GetAliveHumanPlayerCount");

    [PatchPostfix]
    public static void Postfix(TriggerRallyZone __instance, ref int __result)
    {
        // AP (analysis/nonfika-raid-inertness)：证明本移植仍在一次不属于我们的 raid 内部行动的
        // 那行日志正是来自这里（[RallyDiag] phase=gate:count ... side=single）。
        // 在 Fika raid 之外，原生计数就是事实，会原样交回。
        if (FikaRaidGate.Skip("TriggerRallyZone.GetAliveHumanPlayerCount postfix"))
        {
            return;
        }

        __result = FikaRallyGate.ExpectedParticipants();
    }
}

/// <summary>
/// 门在本机打开的那一刻（原生 <c>EmitTrigger(Int32)</c>）。主机就是
/// 掌握该发送的机器，而该行给出发送时使用的计数以及发生在多久之前——这就是
/// 紧随其后创建的进程如何被归因到这个触发器。
/// </summary>
internal sealed class RallyZoneEmitPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod() => AccessTools.Method(typeof(TriggerRallyZone), "EmitTrigger");

    [PatchPostfix]
    public static void Postfix(TriggerRallyZone __instance, int __0)
    {
        if (FikaRaidGate.Skip("TriggerRallyZone.EmitTrigger postfix"))
        {
            return;
        }

        string id = null;
        try { id = __instance?._triggerId; } catch (System.Exception) { }
        FikaRallyGate.NoteEmit(id ?? "-", __0);
    }
}

/// <summary>
/// 客户端从中读取 "waiting for players" 面板的那次广播
/// （原生 <c>RallyZoneUpdateEvent.Invoke(Int32 zoneId, Byte playersInZone, Byte totalAlive)</c>）。前缀
/// 把 <c>TotalAlive</c> 替换为门所使用的同一计数，而该行记录它所替换的
/// 原生值——即证明类似报告中 8 这样的数字是哪一侧产生的。
/// </summary>
internal sealed class RallyZoneEventCountPatch : ModulePatch
{
    // (2026-12-10, 48982) 48982 的 interop 里 EFT.GlobalEvents.BaseEvent::Invoke() 是**零参**方法，
    // 所以原来挂在它上面的 Prefix(BaseEvent __instance, int __0, int __1, ref byte __2) 里
    // __0/__1/__2 一个都绑不上 —— Harmony 抛 "No parameter found at index 0"：
    //   [Error :HarmonyX] Failed to patch virtual void EFT.GlobalEvents.BaseEvent::Invoke(): ...
    //   at HarmonyLib.Public.Patching.HarmonyManipulator.EmitCallParameter(...)
    // 同一条异常随后被 SPTushonka 的 PatchManager 记成 RallyZoneEventCountPatch 的 PatchException。
    //
    // 唯一带这三个参数、而且被真正实现的方法，是 RallyZoneUpdateEvent 自己声明的 Invoke：
    //   GlobalEvents.dll            : public virtual Void Invoke()                                  (无参，声明处)
    //   Assembly-CSharp.dll         : public Void Invoke(Int32 zoneId, Byte playersInZone, Byte totalAlive)
    // 后者非 virtual、有自己的 NativeMethodInfoPtr_Invoke_Public_Void_Int32_Byte_Byte_0，
    // 不是前者的 override —— 也就是作者原本要打的那个目标。形参按真实参数名对齐，Harmony 收工。
    protected override MethodBase GetTargetMethod() =>
        AccessTools.Method(typeof(RallyZoneUpdateEvent), nameof(RallyZoneUpdateEvent.Invoke),
            new[] { typeof(int), typeof(byte), typeof(byte) });

    [PatchPrefix]
    public static void Prefix(int zoneId, byte playersInZone, ref byte totalAlive)
    {
        // 这是本文件中唯一的行为性补丁：它替换客户端读取其
        // "waiting for players" 面板所用的 TotalAlive。在 Fika raid 之外，该广播保持完全不变。
        if (FikaRaidGate.Skip("RallyZoneUpdateEvent.Invoke prefix"))
        {
            return;
        }

        totalAlive = FikaRallyGate.CorrectTotalAlive(zoneId, playersInZone, totalAlive);
    }
}
