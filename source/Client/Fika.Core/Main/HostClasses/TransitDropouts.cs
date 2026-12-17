using System;
using System.Collections.Generic;
using System.Text;
using EFT;
using Fika.Core.Main.Players;
using Fika.Core.Modding;
using Fika.Core.Modding.Events;

namespace Fika.Core.Main.HostClasses;

public static class TransitDropouts
{
	private static readonly Dictionary<string, int> Dropped = new Dictionary<string, int>();

	private static bool _armed;

	public static int Count => Dropped.Count;

	public static void Arm()
	{
		if (_armed)
		{
			return;
		}
		_armed = true;
		try
		{
			FikaEventDispatcher.SubscribeEvent<PeerDisconnectedEvent>(OnPeerDisconnected);
		}
		catch (Exception)
		{
		}
	}

	private static void OnPeerDisconnected(PeerDisconnectedEvent @event)
	{
		try
		{
			Mark(@event?.Peer?.Player, "peer disconnected");
		}
		catch (Exception)
		{
		}
	}

	public static void Mark(Player player, string source)
	{
		if (player == null)
		{
			return;
		}
		string profileId = player.ProfileId;
		if (!string.IsNullOrEmpty(profileId))
		{
			int value;
			try
			{
				value = player.TryCast<FikaPlayer>()?.NetId ?? (-1);
			}
			catch (Exception)
			{
				value = -1;
			}
			Dropped[profileId] = value;
		}
	}

	public static bool IsDropped(Player player)
	{
		if (player == null)
		{
			return false;
		}
		string profileId;
		try
		{
			profileId = player.ProfileId;
		}
		catch (Exception)
		{
			return false;
		}
		if (string.IsNullOrEmpty(profileId) || !Dropped.TryGetValue(profileId, out var value))
		{
			return false;
		}
		try
		{
			if (value < 0)
			{
				return true;
			}
			FikaPlayer fikaPlayer = player.TryCast<FikaPlayer>();
			return (object)fikaPlayer == null || value == fikaPlayer.NetId;
		}
		catch (Exception)
		{
			return true;
		}
	}

	public static bool Clear(string profileId, string source)
	{
		if (string.IsNullOrEmpty(profileId))
		{
			return false;
		}
		if (!Dropped.Remove(profileId))
		{
			return false;
		}
		return true;
	}

	public static string Describe()
	{
		if (Dropped.Count == 0)
		{
			return "none";
		}
		StringBuilder stringBuilder = new StringBuilder();
		foreach (KeyValuePair<string, int> item in Dropped)
		{
			if (stringBuilder.Length > 0)
			{
				stringBuilder.Append(' ');
			}
			stringBuilder.Append(item.Key).Append('/').Append(item.Value);
		}
		return stringBuilder.ToString();
	}

	public static void Forget()
	{
		Dropped.Clear();
	}

	public static int ForceResetForWorldTeardown(string reason)
	{
		int count = Dropped.Count;
		Dropped.Clear();
		return count;
	}
}
