using System.Reflection;
using EFT;
using Fika.Core.Main.Utils;
using Il2CppSystem.Threading.Tasks;
using SPTushonka.Reflection.Patching;

namespace Fika.Core.Main.Patches.Transit;

public sealed class TarkovApplication_StartOnlineTransitMatching_Patch : ModulePatch
{
	protected override MethodBase GetTargetMethod()
	{
		return typeof(TarkovApplication).GetMethod("StartOnlineTransitMatching");
	}

	[PatchPrefix]
	public static bool Prefix(TarkovApplication __instance, ref Task __result)
	{
		if (!FikaBackendUtils.IsTransit || FikaBackendUtils.IsServer || FikaBackendUtils.ClientType == EClientType.None)
		{
			return true;
		}
		FikaPlugin instance = FikaPlugin.Instance;
		if (instance != null && instance.Settings?.TransitClientLocalMatching?.Value == false)
		{
			FikaGlobals.LogWarning("[TransitMatch] the client transit redirect is switched off; falling back to the native online transit matching (which fails on SPT)", "Prefix");
			return true;
		}
		__result = TransitClientMatching.Intercept(__instance);
		return false;
	}
}
