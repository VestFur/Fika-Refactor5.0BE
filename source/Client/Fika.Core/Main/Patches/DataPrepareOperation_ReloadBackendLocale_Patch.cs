using System.Reflection;
using EFT;
using Il2CppSystem.Threading.Tasks;
using SPTushonka.Reflection.Patching;

namespace Fika.Core.Main.Patches;

internal class DataPrepareOperation_ReloadBackendLocale_Patch : ModulePatch
{
	private static bool _hasBeenSet;

	protected override MethodBase GetTargetMethod()
	{
		return typeof(LocalizationLoader).GetMethod("LoadLocale");
	}

	[PatchPostfix]
	public static void Postfix(Task __result)
	{
		if (!_hasBeenSet)
		{
			FikaPlugin.Instance.WaitForLocales(__result);
			_hasBeenSet = true;
		}
	}
}
