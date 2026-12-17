using System;
using System.Reflection;
using Comfort.Common;
using EFT;
using Fika.Core.Main.GameMode;
using Fika.Core.Main.Utils;
using Il2CppSystem.Threading;
using Il2CppSystem.Threading.Tasks;
using SPTushonka.Reflection.Patching;

namespace Fika.Core.Main.Patches.Transit;

public sealed class TarkovApplication_NetworkGameMatching_TransitRedirect_Patch : ModulePatch
{
	protected override MethodBase GetTargetMethod()
	{
		return typeof(TarkovApplication).GetMethod("NetworkGameMatching", new Type[3]
		{
			typeof(string),
			typeof(EMatchingType),
			typeof(CancellationToken)
		});
	}

	[PatchPrefix]
	public static bool Prefix(ref Task __result)
	{
		if (!FikaBackendUtils.IsTransit || !FikaBackendUtils.IsClient)
		{
			return true;
		}
		if (Singleton<AbstractGame>.Instantiated || FikaSingleton<IFikaGame>.Instantiated)
		{
			return true;
		}
		FikaPlugin instance = FikaPlugin.Instance;
		if (instance != null && instance.Settings?.TransitClientLocalMatching?.Value == false)
		{
			return true;
		}
		if (!TarkovApplication.Exist(out var tarkovApplication) || tarkovApplication == null)
		{
			return true;
		}
		FikaGlobals.LogWarning("[TransitMatch] the client's transit reached the online matching step; this build never asks the backend for it - the caller is parked (the returned task never completes) and the next map is started locally instead", "Prefix");
		TransitClientMatching.Intercept(tarkovApplication);
		__result = TransitClientMatching.NeverCompletes();
		return false;
	}
}
