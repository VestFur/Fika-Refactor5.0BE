using System.Reflection;
using CommonAssets.Scripts.Cutscenes;
using Fika.Core.Main.Components;
using HarmonyLib;
using SPTushonka.Reflection.Patching;

namespace Fika.Core.Main.Patches.World;

internal sealed class FinalMissionZoneUpdatePatch : ModulePatch
{
	protected override MethodBase GetTargetMethod()
	{
		return AccessTools.Method(typeof(FinallExitZone), "Update");
	}

	[PatchPrefix]
	public static bool Prefix(FinallExitZone __instance)
	{
		return !FikaFinalMissionDirector.DrivesZone(__instance);
	}
}
