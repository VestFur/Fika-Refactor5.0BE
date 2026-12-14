using System;
using System.Collections.Generic;
using System.Text;
using CommonAssets.Scripts.Game;
using EFT.Interactive;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace Fika.Core.Main.HostClasses;

public static class TransitCoLocatedExits
{
	public static bool SuppressCoLocatedExits = true;

	public static float CoLocatedRadiusMeters = 6f;

	private static readonly List<ExfiltrationPoint> Suppressed = new List<ExfiltrationPoint>();

	public static string Describe(TransitPoint point)
	{
		try
		{
			List<ExfiltrationPoint> list = CollectCoLocated(point);
			if (list.Count == 0)
			{
				return "none";
			}
			StringBuilder stringBuilder = new StringBuilder();
			foreach (ExfiltrationPoint item in list)
			{
				if (stringBuilder.Length > 0)
				{
					stringBuilder.Append(", ");
				}
				stringBuilder.Append(Name(item)).Append(" distance=").Append(Vector3.Distance(point.transform.position, item.transform.position).ToString("F1"))
					.Append("m suppressed=")
					.Append(IsSuppressed(item));
			}
			return stringBuilder.ToString();
		}
		catch (Exception ex)
		{
			return "error:" + ex.GetType().Name;
		}
	}

	public static string DescribeSuppressed()
	{
		try
		{
			if (Suppressed.Count == 0)
			{
				return "none";
			}
			StringBuilder stringBuilder = new StringBuilder();
			foreach (ExfiltrationPoint item in Suppressed)
			{
				if (stringBuilder.Length > 0)
				{
					stringBuilder.Append(", ");
				}
				stringBuilder.Append(Name(item));
			}
			return stringBuilder.ToString();
		}
		catch (Exception ex)
		{
			return "error:" + ex.GetType().Name;
		}
	}

	public static string Suppress(TransitPoint point, string reason)
	{
		PointId(point);
		if (point == null)
		{
			return "point-unavailable";
		}
		if (!SuppressCoLocatedExits)
		{
			return "the switch Coop / Transit: Suppress Co-Located Exfiltration is off; coLocatedExfil=" + Describe(point);
		}
		try
		{
			List<ExfiltrationPoint> list = CollectCoLocated(point);
			int num = 0;
			int num2 = 0;
			StringBuilder stringBuilder = new StringBuilder();
			foreach (ExfiltrationPoint item in list)
			{
				if (item == null || IsSuppressed(item))
				{
					num2++;
					continue;
				}
				try
				{
					item.DisableInteraction();
					Suppressed.Add(item);
					num++;
				}
				catch (Exception ex)
				{
					if (stringBuilder.Length > 0)
					{
						stringBuilder.Append(',');
					}
					stringBuilder.Append(Name(item)).Append(':').Append(ex.GetType().Name);
				}
			}
			return $"coLocatedExfil=[{DescribeList(list)}] suppressed={num} alreadySuppressed={num2} failed=[{stringBuilder}] reason={reason}";
		}
		catch (Exception ex2)
		{
			return $"the rule itself failed ({ex2.GetType().Name}: {ex2.Message})";
		}
	}

	public static string Release(string reason)
	{
		if (Suppressed.Count == 0)
		{
			return "nothing suppressed";
		}
		int num = 0;
		int num2 = 0;
		StringBuilder stringBuilder = new StringBuilder();
		StringBuilder stringBuilder2 = new StringBuilder();
		List<ExfiltrationPoint> list = new List<ExfiltrationPoint>();
		ExfiltrationPoint[] array = Suppressed.ToArray();
		foreach (ExfiltrationPoint exfiltrationPoint in array)
		{
			try
			{
				if (stringBuilder2.Length > 0)
				{
					stringBuilder2.Append(", ");
				}
				stringBuilder2.Append(Name(exfiltrationPoint));
				if (exfiltrationPoint == null)
				{
					num2++;
					continue;
				}
				exfiltrationPoint.EnableInteraction();
				num++;
			}
			catch (Exception ex)
			{
				list.Add(exfiltrationPoint);
				if (stringBuilder.Length > 0)
				{
					stringBuilder.Append(',');
				}
				stringBuilder.Append(Name(exfiltrationPoint)).Append(':').Append(ex.GetType().Name);
			}
		}
		Suppressed.Clear();
		foreach (ExfiltrationPoint item in list)
		{
			Suppressed.Add(item);
		}
		return $"released={num} destroyed={num2} failed=[{stringBuilder}] points=[{stringBuilder2}] reason={reason}";
	}

	public static void Forget()
	{
		Suppressed.Clear();
	}

	public static int ForceResetForWorldTeardown(string reason)
	{
		int count = Suppressed.Count;
		Suppressed.Clear();
		return count;
	}

	private static List<ExfiltrationPoint> CollectCoLocated(TransitPoint point)
	{
		List<ExfiltrationPoint> result = new List<ExfiltrationPoint>();
		if (point == null)
		{
			return result;
		}
		ExfiltrationController instance = ExfiltrationController.Instance;
		if (instance == null)
		{
			return result;
		}
		bool transitOverlap = TryGetVolume(point.gameObject, out var bounds);
		Vector3 position = point.transform.position;
		Collect(instance.ExfiltrationPoints, point, position, transitOverlap, bounds, result);
		Collect(instance.ScavExfiltrationPoints, point, position, transitOverlap, bounds, result);
		return result;
	}

	private static void Collect<T>(Il2CppReferenceArray<T> points, TransitPoint point, Vector3 anchor, bool transitOverlap, Bounds transitBounds, List<ExfiltrationPoint> result) where T : ExfiltrationPoint
	{
		if (points == null)
		{
			return;
		}
		for (int i = 0; i < points.Count; i++)
		{
			T val = points[i];
			if (!(val == null) && IsCoLocated(point, val, anchor, transitOverlap, transitBounds))
			{
				result.Add(val);
			}
		}
	}

	private static bool IsCoLocated(TransitPoint point, ExfiltrationPoint candidate, Vector3 anchor, bool transitOverlap, Bounds transitBounds)
	{
		try
		{
			float num = Vector3.Distance(anchor, candidate.transform.position);
			if (num <= CoLocatedRadiusMeters)
			{
				return true;
			}
			if (!transitOverlap || num > CoLocatedRadiusMeters * 2f)
			{
				return false;
			}
			Bounds bounds;
			return TryGetVolume(candidate.gameObject, out bounds) && transitBounds.Intersects(bounds);
		}
		catch (Exception)
		{
			return false;
		}
	}

	private static bool TryGetVolume(GameObject gameObject, out Bounds bounds)
	{
		bounds = default;
		try
		{
			if (gameObject == null)
			{
				return false;
			}
			Il2CppArrayBase<Collider> componentsInChildren = gameObject.GetComponentsInChildren<Collider>(includeInactive: true);
			if (componentsInChildren == null || componentsInChildren.Count == 0)
			{
				return false;
			}
			bounds = componentsInChildren[0].bounds;
			for (int i = 1; i < componentsInChildren.Count; i++)
			{
				if (componentsInChildren[i] != null)
				{
					bounds.Encapsulate(componentsInChildren[i].bounds);
				}
			}
			return true;
		}
		catch (Exception)
		{
			return false;
		}
	}

	private static bool IsSuppressed(ExfiltrationPoint point)
	{
		if (point == null)
		{
			return false;
		}
		try
		{
			nint pointer = point.Pointer;
			foreach (ExfiltrationPoint item in Suppressed)
			{
				if (item != null && item.Pointer == pointer)
				{
					return true;
				}
			}
		}
		catch (Exception)
		{
			return false;
		}
		return false;
	}

	private static string DescribeList(List<ExfiltrationPoint> points)
	{
		StringBuilder stringBuilder = new StringBuilder();
		foreach (ExfiltrationPoint point in points)
		{
			if (stringBuilder.Length > 0)
			{
				stringBuilder.Append(", ");
			}
			stringBuilder.Append(Name(point));
		}
		if (stringBuilder.Length != 0)
		{
			return stringBuilder.ToString();
		}
		return "none";
	}

	private static string Name(ExfiltrationPoint point)
	{
		try
		{
			if (point == null)
			{
				return "<destroyed>";
			}
			string text = point.Settings?.Name;
			return string.IsNullOrEmpty(text) ? "<unnamed>" : ("'" + text + "'");
		}
		catch
		{
			return "<unreadable>";
		}
	}

	private static string PointId(TransitPoint point)
	{
		try
		{
			return (point?.parameters == null) ? "?" : point.parameters.id.ToString();
		}
		catch (Exception)
		{
			return "?";
		}
	}
}
