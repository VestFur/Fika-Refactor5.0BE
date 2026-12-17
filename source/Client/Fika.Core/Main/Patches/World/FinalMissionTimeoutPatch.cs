using System.Reflection;
using Fika.Core.Main.Components;
using HarmonyLib;
using SPTushonka.Reflection.Patching;

namespace Fika.Core.Main.Patches.World;

internal sealed class FinalMissionTimeoutPatch : ModulePatch
{
	protected override MethodBase GetTargetMethod()
	{
		return AccessTools.Method(typeof(FinalCutsceneTimer), "ImmediateExitFromRaid");
	}

	[PatchPrefix]
	public static bool Prefix()
	{
		if (FikaFinalMissionDirector.Bound)
		{
			return !FikaFinalMissionDirector.EndLocalOnTimeout();
		}
		return true;
	}
}
