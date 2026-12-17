using System.Reflection;
using EFT;
using Fika.Core.Main.Components;
using SPTushonka.Reflection.Patching;

namespace Fika.Core.Main.Patches.AI;

internal sealed class BotOwner_UpdateManual_Throttle_Patch : ModulePatch
{
	protected override MethodBase GetTargetMethod()
	{
		return typeof(BotOwner).GetMethod("UpdateManual");
	}

	[PatchPrefix]
	private static bool Prefix(BotOwner __instance)
	{
		if (!AiThrottle.Enabled || __instance == null || !AiThrottle.HostSide)
		{
			return true;
		}
		if (!AiThrottle.ShouldRun(__instance, out float num))
		{
			return false;
		}
		if (num > 0f && __instance.BotState == EBotState.Active && __instance.Memory != null)
		{
			AiThrottle.OwedApplied++;
			__instance.Memory.ManualUpdate(num);
		}
		return true;
	}
}
