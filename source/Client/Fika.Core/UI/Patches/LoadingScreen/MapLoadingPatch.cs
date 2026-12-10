using System.Reflection;
using EFT;
using Fika.Core.Main.Utils;
using HarmonyLib;
using SPTushonka.Reflection.Patching;

namespace Fika.Core.UI.Patches.LoadingScreen;

public class MapLoadingPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        // 显示类的序号随构建版本变化：216（移植构建）→ 237（EFT 1.2.0.47888）→ 250（EFT 1.3.5.48982）。
        // 1.3.5 里 <c>_LoadMapAndData_b__1</c> 已不存在：编译器生成成员的序号 1、2 被两个 async 本地函数
        // <c>g__InitializeCulling|1</c>、<c>g__InitializeSpatialAudio|2</c> 占用（见
        // __c__DisplayClass250_0 下那两个状态机的 ObfuscatedName）。
        // 作者原本要挂的是「载图进度」回调——夹在 InitLevelProgress 回调之后、缓存回调 <c>b__0</c>
        // 之前被创建、并被包成 IProgress&lt;float&gt; 交给 LoadScenesFromPresetOperation.Execute 的那一个。
        // 该位置在 1.3.5 上是 <c>b__5</c>（216 上是 <c>b__4</c>，即上游 Fika 的写法；47888 上是 <c>b__1</c>）。
        return LoadMapAndDataTargets.Resolve("_LoadMapAndData_b__5");
    }

    [PatchPrefix]
    public static void Postfix(float pr)
    {
        if (FikaBackendUtils.ClientType == EClientType.None) return;
        var progress = 0f + (pr * (FikaBackendUtils.IsHeadless ? 50f : 25f)); // 无头端不缓存剔除
        LoadingScreenUI.Instance.UpdateAndBroadcast(progress);
    }
}
