using System;
using System.Linq;
using System.Reflection;
using EFT;
using EFT.UI;
using Fika.Core.Main.Components;
using Fika.Core.Main.Utils;
using Il2CppSystem.Collections.Generic;
using SPTushonka.Reflection.Patching;

namespace Fika.Core.Main.Patches.Revival;

internal sealed class InteractionContextHelper_GetAvailableActions_Patch : ModulePatch
{
	private static bool _guardLogged;

	protected override MethodBase GetTargetMethod()
	{
		return typeof(InteractionContextHelper).GetMethods().First((MethodInfo x) => x.Name == "GetAvailableActions" && x.GetParameters()[0].ParameterType.Equals(typeof(GamePlayerOwner)));
	}

	[PatchPrefix]
	public static bool Prefix(GamePlayerOwner owner, IInteractive interactive, ref AvailableInteractionState __result)
	{
		if (FikaRaidGate.Skip("InteractionContextHelper.GetAvailableActions prefix"))
		{
			return true;
		}
		if (!(interactive is ReviveInteractable reviveInteractable))
		{
			return true;
		}
		__result = reviveInteractable.GetActions(owner);
		return false;
	}

	[PatchFinalizer]
	public static Exception Finalizer(Exception __exception, ref AvailableInteractionState __result)
	{
		if (__exception == null)
		{
			return null;
		}
		try
		{
			AvailableInteractionState availableInteractionState = new AvailableInteractionState
			{
				Actions = new List<InteractionAction>(),
				Error = "Fika: this interaction could not be evaluated"
			};
			__result = availableInteractionState;
			if (!_guardLogged)
			{
				_guardLogged = true;
				FikaGlobals.LogWarning("[Interact] an interaction could not be evaluated (" + __exception.GetType().Name + ": " + __exception.Message + "); returning an empty action list so the other interactions keep working", "InteractionContextHelper_GetAvailableActions_Patch");
			}
			return null;
		}
		catch
		{
			return __exception;
		}
	}
}
