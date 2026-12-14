using System;
using System.Collections.Generic;
using System.Text;
using EFT;
using EFT.Interactive;
using Il2CppSystem.Collections.Generic;
using UnityEngine;

namespace Fika.Core.Main.HostClasses;

public static class TransitStartGate
{
	public static bool RequireAllTeammatesInteracted = true;

	public static bool HostStartsForEveryone = true;

	public static int CountdownFallbackSeconds = 30;

	public const float PanelToleranceSeconds = 2f;

	public static string DescribeNotReady(System.Collections.Generic.List<Player> members, System.Collections.Generic.Dictionary<string, int> zoneByProfile, System.Collections.Generic.Dictionary<string, int> interactedByProfile, int pointId, out int ready)
	{
		ready = 0;
		if (members == null || members.Count == 0)
		{
			return "no eligible teammate";
		}
		StringBuilder stringBuilder = new StringBuilder();
		StringBuilder stringBuilder2 = new StringBuilder();
		foreach (Player member in members)
		{
			if (member == null)
			{
				continue;
			}
			string profileId = member.ProfileId;
			bool flag = zoneByProfile != null && zoneByProfile.TryGetValue(profileId, out var value) && value == pointId;
			bool flag2 = interactedByProfile != null && interactedByProfile.TryGetValue(profileId, out var value2) && value2 == pointId;
			if (flag & flag2)
			{
				ready++;
				continue;
			}
			if (!flag2)
			{
				if (stringBuilder.Length > 0)
				{
					stringBuilder.Append(',');
				}
				stringBuilder.Append(profileId);
			}
			if (!flag)
			{
				if (stringBuilder2.Length > 0)
				{
					stringBuilder2.Append(',');
				}
				stringBuilder2.Append(profileId);
			}
		}
		if (stringBuilder.Length == 0 && stringBuilder2.Length == 0)
		{
			return null;
		}
		return "notInteracted=[" + stringBuilder?.ToString() + "] notInZone=[" + stringBuilder2?.ToString() + "]";
	}

	public static int CountdownSeconds(TransitPoint point)
	{
		try
		{
			ushort valueOrDefault = (point?.parameters?.time).GetValueOrDefault();
			return (valueOrDefault > 0) ? valueOrDefault : CountdownFallbackSeconds;
		}
		catch (Exception)
		{
			return CountdownFallbackSeconds;
		}
	}

	public static Il2CppSystem.Collections.Generic.Dictionary<int, ushort> BuildTimers(System.Collections.Generic.List<Player> members, int fikaSeconds, Il2CppSystem.Collections.Generic.Dictionary<int, ushort> nativeTimers)
	{
		Il2CppSystem.Collections.Generic.Dictionary<int, ushort> dictionary = new Il2CppSystem.Collections.Generic.Dictionary<int, ushort>();
		int num = 0;
		if (nativeTimers != null)
		{
			foreach (Il2CppSystem.Collections.Generic.KeyValuePair<int, ushort> nativeTimer in nativeTimers)
			{
				if (!dictionary.ContainsKey(nativeTimer.Key))
				{
					dictionary.Add(nativeTimer.Key, nativeTimer.Value);
					num++;
				}
			}
		}
		if (members == null || members.Count == 0)
		{
			return dictionary;
		}
		int num2 = fikaSeconds;
		if (num2 <= 0 && num > 0)
		{
			num2 = 65535;
			foreach (Il2CppSystem.Collections.Generic.KeyValuePair<int, ushort> item in dictionary)
			{
				if (item.Value < num2)
				{
					num2 = item.Value;
				}
			}
		}
		if (num2 < 0)
		{
			num2 = 0;
		}
		ushort value = (ushort)Math.Clamp(num2, 0, 65535);
		foreach (Player member in members)
		{
			if (!(member == null) && !dictionary.ContainsKey(member.RaidId))
			{
				dictionary.Add(member.RaidId, value);
			}
		}
		return dictionary;
	}

	public static string DescribeTimers(Il2CppSystem.Collections.Generic.Dictionary<int, ushort> timers)
	{
		if (timers == null)
		{
			return "null";
		}
		StringBuilder stringBuilder = new StringBuilder();
		foreach (Il2CppSystem.Collections.Generic.KeyValuePair<int, ushort> timer in timers)
		{
			if (stringBuilder.Length > 0)
			{
				stringBuilder.Append(' ');
			}
			stringBuilder.Append(timer.Key).Append('=').Append(timer.Value);
		}
		if (stringBuilder.Length != 0)
		{
			return stringBuilder.ToString();
		}
		return "empty";
	}

	public static float SurfacedSecondsLeft(int pointId, int surfacePointId, float surfaceSeconds, float startedAt)
	{
		if (surfacePointId != pointId || surfaceSeconds < 0f)
		{
			return -1f;
		}
		return surfaceSeconds - (Time.unscaledTime - startedAt);
	}

	public static bool SameTimers(Il2CppSystem.Collections.Generic.Dictionary<int, ushort> left, Il2CppSystem.Collections.Generic.Dictionary<int, ushort> right)
	{
		if (left == null || right == null)
		{
			return false;
		}
		if (left.Count != right.Count)
		{
			return false;
		}
		foreach (Il2CppSystem.Collections.Generic.KeyValuePair<int, ushort> item in left)
		{
			if (!right.TryGetValue(item.Key, out var value) || value != item.Value)
			{
				return false;
			}
		}
		return true;
	}

	public static bool SelfCheckSameTimers(out string detail)
	{
		try
		{
			Il2CppSystem.Collections.Generic.Dictionary<int, ushort> left = new Il2CppSystem.Collections.Generic.Dictionary<int, ushort>
			{
				[1] = 20,
				[2] = 20
			};
			Il2CppSystem.Collections.Generic.Dictionary<int, ushort> right = new Il2CppSystem.Collections.Generic.Dictionary<int, ushort>
			{
				[2] = 20,
				[1] = 20
			};
			Il2CppSystem.Collections.Generic.Dictionary<int, ushort> right2 = new Il2CppSystem.Collections.Generic.Dictionary<int, ushort>
			{
				[1] = 20,
				[2] = 19
			};
			Il2CppSystem.Collections.Generic.Dictionary<int, ushort> right3 = new Il2CppSystem.Collections.Generic.Dictionary<int, ushort>
			{
				[1] = 20,
				[3] = 20
			};
			bool flag = SameTimers(left, right);
			bool flag2 = !SameTimers(left, right2);
			bool flag3 = !SameTimers(left, right3);
			detail = $"keyOrder(free)={flag} valueChange(detected)={flag2} keyChange(detected)={flag3}";
			return flag & flag2 & flag3;
		}
		catch (Exception ex)
		{
			detail = "the self-check itself failed (" + ex.GetType().Name + ": " + ex.Message + ")";
			return false;
		}
	}
}
