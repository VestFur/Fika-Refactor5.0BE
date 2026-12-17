using Fika.Core.Main.Utils;

namespace Fika.Core.Main.ClientClasses;

internal static class FikaClientPhysical
{
	internal static void ApplySettings(Physical physical)
	{
		FikaCustomRaidSettings customRaidSettings = FikaBackendUtils.CustomRaidSettings;
		if (customRaidSettings.DisableArmStamina)
		{
			physical.HandsStamina.ForceMode = true;
		}
		if (customRaidSettings.DisableLegStamina)
		{
			physical.Stamina.ForceMode = true;
		}
		if (customRaidSettings.DisableOverload)
		{
			physical.EncumberDisabled = true;
		}
	}
}
