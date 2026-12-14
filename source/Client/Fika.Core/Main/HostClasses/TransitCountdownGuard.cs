using System.Collections.Generic;

namespace Fika.Core.Main.HostClasses;

public static class TransitCountdownGuard
{
	public static bool AbortWhenSomeoneLeaves = true;

	public static bool PauseWhenSomeoneLeaves = true;

	public static bool AbortWhenSomeoneDies = false;

	public static ETransitMemberState Classify(bool inRaid, bool alive, bool gone, bool insidePoint, bool zoneEntryMatches)
	{
		if (!inRaid | gone)
		{
			return ETransitMemberState.Gone;
		}
		if (!alive)
		{
			return ETransitMemberState.Dead;
		}
		if (insidePoint)
		{
			if (!zoneEntryMatches)
			{
				return ETransitMemberState.Missing;
			}
			return ETransitMemberState.Inside;
		}
		return ETransitMemberState.Left;
	}

	public static string DescribeRecheck(int pointId, int members, List<string> inside, List<string> missing, List<string> left, List<string> dead, List<string> dropped, List<string> gone, string verdict)
	{
		return $"[TransitDiag] gate recheck point={pointId} members={members} inside={inside.Count} missing=[{Join(missing)}] left=[{Join(left)}] dead=[{Join(dead)}] dropped(disconnected)=[{Join(dropped)}] gone=[{Join(gone)}] -> {verdict}";
	}

	public static string DescribeSwitches()
	{
		return $"abortWhenSomeoneLeaves={AbortWhenSomeoneLeaves} abortWhenSomeoneDies={AbortWhenSomeoneDies} pauseWhenSomeoneLeaves={PauseWhenSomeoneLeaves}";
	}

	public static string Join(List<string> bucket)
	{
		if (bucket == null || bucket.Count == 0)
		{
			return string.Empty;
		}
		return string.Join(",", bucket);
	}
}
