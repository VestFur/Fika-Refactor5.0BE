using System.Reflection;
using CommonAssets.Scripts.Cutscenes;
using Fika.Core.Main.Components;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using SPTushonka.SinglePlayer.Patches.Cutscenes;

namespace Fika.Core.Main.Patches.World;

internal sealed class FinalMissionClientExitPatch : ModulePatch
{
	protected override MethodBase GetTargetMethod()
	{
		return AccessTools.Method(typeof(SPTushonka.SinglePlayer.Patches.Cutscenes.ServerActionPatches.ClientInitActionPatch), "Postfix");
	}

	[PatchPrefix]
	public static bool Prefix(CutscenesClientController __0, string __1)
	{
		if (!FikaFinalMissionDirector.Bound)
		{
			return true;
		}
		if (FikaFinalMissionDirector.IsLocalFinalExitAction(__0, __1))
		{
			FikaFinalMissionDirector.LocalExitAction(__0, __1);
			return false;
		}
		_ = FikaFinalMissionDirector.HasLocalEnding;
		return true;
	}
}
