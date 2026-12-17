using System.Reflection;
using EFT.InventoryLogic;
using Fika.Core.Main.GameMode;
using SPTushonka.Reflection.Patching;

namespace Fika.Core.Main.Patches;

public class GrenadeFactory_Init_Patch : ModulePatch
{
	protected override MethodBase GetTargetMethod()
	{
		return typeof(GrenadeFactory).GetMethod("Create");
	}

	[PatchPostfix]
	public static void Postfix(ThrowWeap item)
	{
		FikaSingleton<IFikaGame>.Instance?.GameController.ThrownGrenades.Add(item);
	}
}
