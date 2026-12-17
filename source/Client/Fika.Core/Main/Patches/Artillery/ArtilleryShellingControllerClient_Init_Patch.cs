using System;
using System.Reflection;
using CommonAssets.Scripts.ArtilleryShelling.Client;
using Fika.Core.Main.Utils;
using SPTushonka.Reflection.Patching;

namespace Fika.Core.Main.Patches.Artillery;

public class ArtilleryShellingControllerClient_Init_Patch : ModulePatch
{
	private static bool _logged;

	protected override MethodBase GetTargetMethod()
	{
		return typeof(ArtilleryShellingControllerClient).GetMethod("Init");
	}

	[PatchPrefix]
	public static bool Prefix()
	{
		return true;
	}

	[PatchFinalizer]
	public static Exception Finalizer(Exception __exception)
	{
		if (__exception != null)
		{
			if (!_logged)
			{
				_logged = true;
				FikaGlobals.LogWarning("[Artillery] the client shelling controller failed to initialise (" + __exception.GetType().Name + ": " + __exception.Message + "); the raid start continues without client-side shelling on this machine", "ArtilleryShellingControllerClient_Init_Patch");
			}
			return null;
		}
		return null;
	}
}
