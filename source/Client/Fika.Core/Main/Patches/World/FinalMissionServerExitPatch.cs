using System.Reflection;
using CommonAssets.Scripts.Cutscenes;
using Fika.Core.Main.Components;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using SPTushonka.SinglePlayer.Patches.Cutscenes;

namespace Fika.Core.Main.Patches.World;

internal sealed class FinalMissionServerExitPatch : ModulePatch
{
	protected override MethodBase GetTargetMethod()
	{
		return AccessTools.Method(typeof(SPTushonka.SinglePlayer.Patches.Cutscenes.ServerActionPatches.InitActionPatch), "Prefix");
	}

	[PatchPrefix]
	public static bool Prefix(CutscenesServerController __0, string __1, string __3, ref bool __result)
	{
		if (!FikaFinalMissionDirector.Bound || __0?._actions == null || !__0._actions.TryGetValue(__1, out var value) || value.TryCast<CutsceneActionExitAfterCutscene>() == null || !FikaFinalMissionDirector.SuppressExitAction(__3))
		{
			return true;
		}
		__result = false;
		return false;
	}
}
