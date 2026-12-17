using System.Reflection;
using CommonAssets.Scripts.Cutscenes;
using Fika.Core.Main.Components;
using HarmonyLib;
using SPTushonka.Reflection.Patching;

namespace Fika.Core.Main.Patches.World;

internal sealed class FinalMissionTimerPatch : ModulePatch
{
	protected override MethodBase GetTargetMethod()
	{
		return AccessTools.Method(typeof(StartCutsceneByTimer), "Update");
	}

	[PatchPrefix]
	public static bool Prefix(StartCutsceneByTimer __instance)
	{
		if (!FikaFinalMissionDirector.Bound)
		{
			return true;
		}
		FikaFinalMissionDirector.TickTimer(__instance);
		return false;
	}
}
