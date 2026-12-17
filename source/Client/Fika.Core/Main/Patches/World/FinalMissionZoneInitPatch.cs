using System.Reflection;
using CommonAssets.Scripts.Cutscenes;
using Fika.Core.Main.Components;
using Fika.Core.Main.Utils;
using HarmonyLib;
using SPTushonka.Reflection.Patching;

namespace Fika.Core.Main.Patches.World;

internal sealed class FinalMissionZoneInitPatch : ModulePatch
{
	protected override MethodBase GetTargetMethod()
	{
		return AccessTools.Method(typeof(FinallExitZone), "InitZoneServer");
	}

	[PatchPrefix]
	public static bool Prefix(FinallExitZone __instance)
	{
		if (!FikaFinalMissionDirector.Owns(__instance))
		{
			return true;
		}
		if (FikaFinalMissionDirector.Arm(__instance))
		{
			return false;
		}
		return FikaBackendUtils.IsServer;
	}
}
