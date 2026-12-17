using System;
using EFT.Interactive;

namespace Fika.Core.Main.HostClasses;

public static class TransitDestination
{
	public static string Resolve(TransitPoint point, out string source)
	{
		source = "none";
		try
		{
			string text = ((point?.parameters == null) ? null : point.parameters.location);
			if (!string.IsNullOrWhiteSpace(text))
			{
				source = "parameters.location";
				return text;
			}
			string text2 = ((point?.parameters == null) ? null : point.parameters.target);
			if (!string.IsNullOrWhiteSpace(text2))
			{
				source = "parameters.target (parameters.location was empty for this point)";
				return text2;
			}
		}
		catch (Exception ex)
		{
			source = "error:" + ex.GetType().Name;
		}
		return string.Empty;
	}
}
