using System.Linq;
using System.Reflection;
using Comfort.Common;
using EFT;
using EFT.Utilities;
using JsonType;
using SPTushonka.Reflection.Patching;

namespace Fika.Core.Main.Patches.Overrides;

internal class ScavProfileLoad_Override : ModulePatch
{
    /// <summary>
    /// EFT 1.3.5.1-48982 的 <see cref="TarkovApplication"/> 上有两个 OnGameEnd（iltool dump 实证）：
    /// <para>
    /// A) Void OnGameEnd(Result`3 result, ProfileStatus profileStatus, ClientGameWorld gameWorld,
    /// Profile savageProfile, ClientMetricsEvents metricsEvents, Location location)   IL=70
    /// </para>
    /// <para>
    /// B) Void OnGameEnd(String profileId, Profile savageProfile, Location location,
    /// Result`3 result, Boolean left)   IL=60
    /// </para>
    /// 旧代码的 <c>GetMethod(nameof(TarkovApplication.OnGameEnd))</c> 是"只给名字"的查询：1.2.0(47888)
    /// 上只有一个 OnGameEnd，所以一直能取到；1.3.5 多了第二个重载后，两个候选让 DefaultBinder 抛
    /// <see cref="System.Reflection.AmbiguousMatchException"/>（运行时那条报错打出来的正是 A 的签名）。
    /// <para>
    /// 本补丁的目标一直是 B，不是 A：Prefix 形参是 <c>(ref string profileId, Profile savageProfile)</c>，
    /// A 里没有任何 string 形参 —— <c>profileId</c> 在 A 上按名找不到、按位置是 Result`3，ref 根本绑不上；
    /// 而 B 的形状恰好是 (档案 id, 档案, 地图, 结算结果, left)，Fika 自己的调用点
    /// TarkovApplication_LocalGameCreator_Patch.cs:625 传的正是
    /// <c>(_pmcProfile.Id, _scavProfile, _location, result)</c> 四个实参（第 5 个 bool left 是可选参数），
    /// "把 profileId 换成 savage 档案的 id" 这个语义也只有在 B 上成立。
    /// </para>
    /// 因此这里只修绑定，Prefix 逻辑一字未改。
    /// </summary>
    protected override MethodBase GetTargetMethod()
    {
        // 精确到参数表（而不是只给名字），顺带用 DeclaredOnly 把查找限定在
        // TarkovApplication 自己声明的方法上，异常里报出来的两个重载都声明在这里。
        var target = typeof(TarkovApplication).GetMethod(
            nameof(TarkovApplication.OnGameEnd),
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly,
            null,
            new[]
            {
                typeof(string),                                             // profileId
                typeof(Profile),                                            // savageProfile
                typeof(LocationSettings.Location),                          // location
                typeof(Result<ExitStatus, Il2CppSystem.TimeSpan, ClientMetrics>), // result
                typeof(bool)                                                // left
            },
            null);

        if (target == null)
        {
            throw new System.MissingMethodException(
                "EFT.TarkovApplication.OnGameEnd(string profileId, Profile savageProfile, " +
                "JsonType.LocationSettings.Location location, " +
                "Comfort.Common.Result<EFT.ExitStatus, Il2CppSystem.TimeSpan, EFT.Utilities.ClientMetrics> result, " +
                "bool left) 取不到。当前 OnGameEnd 重载： " + string.Join(" | ",
                    typeof(TarkovApplication)
                        .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic |
                                    BindingFlags.DeclaredOnly)
                        .Where(m => m.Name == nameof(TarkovApplication.OnGameEnd))
                        .Select(m => m.ToString())));
        }

        return target;
    }

    [PatchPrefix]
    private static void PatchPrefix(ref string profileId, Profile savageProfile, EFT.TarkovApplication __instance)
    {
        // SPT 可能在次要 Scav 档案创建之前，就从被取消/失败的战局
        // 进入 OnGameEnd。在该路径上保留原生 PMC id，
        // 而不是去解引用一个缺失的档案并中止
        // 结果/存档协程。GameWorld.Dispose 也可能在该回调之前
        // 重置 ClientType，因此把这个重写限定在
        // 本次 Fika 战局捕获的档案上，而不是网络状态上。
        var descriptor = RaidEndProfile.ProfileDescriptor;
        if (__instance?._raidSettings != null &&
            !__instance._raidSettings.IsPmc &&
            savageProfile != null &&
            !string.IsNullOrEmpty(savageProfile.Id) &&
            descriptor != null &&
            string.Equals(descriptor.Id.ToString(), savageProfile.Id, System.StringComparison.Ordinal))
        {
            profileId = savageProfile.Id;
        }
    }
}
