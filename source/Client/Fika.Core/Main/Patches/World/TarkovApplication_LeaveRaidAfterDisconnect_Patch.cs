using System;
using System.Reflection;
using EFT;
using Fika.Core.Main.GameMode;
using Fika.Core.Main.Utils;
using SPTushonka.Reflection.Patching;

namespace Fika.Core.Main.Patches.World;

internal sealed class TarkovApplication_LeaveRaidAfterDisconnect_Patch : ModulePatch
{
	protected override MethodBase GetTargetMethod()
	{
		MethodInfo[] methods = typeof(TarkovApplication).GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
		MethodBase methodBase = null;
		MethodInfo[] array = methods;
		foreach (MethodInfo methodInfo in array)
		{
			if (!(methodInfo.Name != "LeaveRaidAfterDisconnect"))
			{
				ParameterInfo[] parameters = methodInfo.GetParameters();
				FikaGlobals.LogInfo("[Disconnect] candidate: " + methodInfo.Name + "(" + string.Join(",", Array.ConvertAll(parameters, (ParameterInfo p) => p.ParameterType.Name)) + ")", "GetTargetMethod");
				if (methodBase == null && parameters.Length == 2)
				{
					methodBase = methodInfo;
				}
			}
		}
		if (methodBase == null)
		{
			FikaGlobals.LogError("[Disconnect] LeaveRaidAfterDisconnect not found among " + methods.Length + " methods of TarkovApplication; the disconnect fix stays inactive", "GetTargetMethod");
		}
		return methodBase;
	}

	[PatchPrefix]
	private static void Prefix()
	{
		try
		{
			IFikaGame instance = FikaSingleton<IFikaGame>.Instance;
			if (instance != null && instance is CoopGame { Status: GameStatus.Running } coopGame)
			{
				coopGame.TeardownForDisconnect();
			}
		}
		catch (Exception ex)
		{
			FikaGlobals.LogError("[Disconnect] the Fika teardown before LeaveRaidAfterDisconnect failed: " + ex.GetType().Name + ": " + ex.Message, "Prefix");
		}
	}
}
