using System.Reflection;
using EFT;
using EFT.Interactive;
using Fika.Core.Main.Utils;
using SPTushonka.Reflection.Patching;

namespace Fika.Core.Main.Patches.AbstractGamePatches;

/// <summary>
/// 隐藏撤离点底部的人数上限图标（<c>EFT.UI.BattleUIPmcCount</c>）。
/// <para>
/// 原生 <c>AbstractGame.UpdateExfiltrationUi</c> 在撤离点人数上限大于 0 时会调用
/// <c>GameUi.BattleUiPmcCount.Show(PlayersCount, queuedCount)</c>。这里在该方法返回后
/// 停用面板的 GameObject，所以图标不会出现在画面上；不反复走 Close 的清理路径。
/// 补丁只碰 <c>GameUi.BattleUiPmcCount</c>：转移用的 <c>LocationTransitGroupSize</c>、
/// 撤离计时面板与人数上限/结算逻辑都不受影响。主机与客机走同一个原生更新方法。
/// </para>
/// </summary>
internal class AbstractGame_UpdateExfiltrationUi_Patch : ModulePatch
{
    private static bool _reported;

    protected override MethodBase GetTargetMethod()
    {
        return typeof(AbstractGame).GetMethod(
            nameof(AbstractGame.UpdateExfiltrationUi),
            new[] { typeof(ExfiltrationPoint), typeof(bool), typeof(bool) });
    }

    [PatchPostfix]
    public static void Postfix(AbstractGame __instance)
    {
        try
        {
            var gameUi = __instance?.GameUi;
            if (gameUi == null)
            {
                return;
            }

            var pmcCount = gameUi.BattleUiPmcCount;
            if (pmcCount == null || pmcCount.gameObject == null || !pmcCount.gameObject.activeSelf)
            {
                return;
            }

            // 只停用这个面板的 GameObject 即可让图标消失；不调用 Close，避免在玩家仍在
            // 撤离区内时反复触发 UI.Dispose/Clear 的原生清理路径。下一次原生 Show 会重新
            // 激活它，本补丁随后会再次隐藏。
            pmcCount.gameObject.SetActive(false);
            if (!_reported)
            {
                _reported = true;
                FikaGlobals.LogInfo("[ExfilUi] hid the exfiltration player-count icons (BattleUIPmcCount)", "UpdateExfiltrationUi");
            }
        }
        catch (System.Exception ex)
        {
            if (!_reported)
            {
                _reported = true;
                FikaGlobals.LogWarning("[ExfilUi] could not hide the exfiltration player-count icons: " + ex.Message, "UpdateExfiltrationUi");
            }
        }
    }
}
