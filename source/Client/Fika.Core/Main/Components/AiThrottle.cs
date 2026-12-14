using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT;
using Fika.Core.Networking;
using Il2CppSystem.Collections.Generic;
using UnityEngine;

namespace Fika.Core.Main.Components;

public static class AiThrottle
{
	private sealed class State
	{
		public int Frame = -1;

		public bool Run = true;

		public float Accumulated;

		public float Owed;

		public float OwedOut;
	}

	public static bool Enabled;

	public static float NearDistance = 80f;

	public static float FarDistance = 250f;

	public static float MidHz = 30f;

	public static float FarHz = 15f;

	public static long BotRuns;

	public static long BotSkips;

	public static long OwedApplied;

	public static long Exceptions;

	private static readonly System.Collections.Generic.Dictionary<BotOwner, State> States = new System.Collections.Generic.Dictionary<BotOwner, State>(64);

	private static readonly System.Collections.Generic.List<Vector3> Humans = new System.Collections.Generic.List<Vector3>(8);

	private static int _humansFrame = -1;

	public static bool HostSide => FikaSingleton<FikaServer>.Instantiated;

	public static void Reset()
	{
		States.Clear();
		Humans.Clear();
		_humansFrame = -1;
	}

	public static void ResetProbe()
	{
		BotRuns = 0L;
		BotSkips = 0L;
		OwedApplied = 0L;
		Exceptions = 0L;
	}

	public static bool ShouldRun(BotOwner bot)
	{
		return ShouldRun(bot, out _);
	}

	public static bool ShouldRun(BotOwner bot, out float owed)
	{
		owed = 0f;
		if (!Enabled || bot == null || !HostSide)
		{
			return true;
		}
		try
		{
			return Evaluate(bot, out owed);
		}
		catch (Exception)
		{
			Exceptions++;
			return true;
		}
	}

	private static bool Evaluate(BotOwner bot, out float owed)
	{
		owed = 0f;
		int frameCount = Time.frameCount;
		if (!States.TryGetValue(bot, out var value))
		{
			if (States.Count > 1024)
			{
				States.Clear();
			}
			value = new State
			{
				Accumulated = UnityEngine.Random.value * 0.07f
			};
			States[bot] = value;
		}
		if (value.Frame == frameCount)
		{
			owed = value.OwedOut;
			return value.Run;
		}
		value.Frame = frameCount;
		float num = TargetHz(bot);
		float deltaTime = Time.deltaTime;
		if (num <= 0f)
		{
			value.Run = true;
		}
		else
		{
			float num2 = 1f / num;
			value.Accumulated += deltaTime;
			if (value.Accumulated >= num2)
			{
				value.Accumulated = Mathf.Min(value.Accumulated - num2, num2);
				value.Run = true;
			}
			else
			{
				value.Run = false;
			}
		}
		if (value.Run)
		{
			value.OwedOut = value.Owed;
			value.Owed = 0f;
		}
		else
		{
			value.OwedOut = 0f;
			value.Owed += deltaTime;
		}
		if (value.Run)
		{
			BotRuns++;
		}
		else
		{
			BotSkips++;
		}
		owed = value.OwedOut;
		return value.Run;
	}

	private static float TargetHz(BotOwner bot)
	{
		Player getPlayer = bot.GetPlayer;
		if (getPlayer == null || bot.BotState != EBotState.Active)
		{
			return 0f;
		}
		if (bot.IsDead)
		{
			return 0f;
		}
		IPlayer player = (bot.Memory?.GoalEnemy)?.Person;
		if (player != null && !player.IsAI)
		{
			return 0f;
		}
		float num = SqrDistanceToHumans(getPlayer.Position);
		if (num < NearDistance * NearDistance)
		{
			return 0f;
		}
		float num2 = ((num < FarDistance * FarDistance) ? MidHz : FarHz);
		if (num2 <= 0f)
		{
			return 0f;
		}
		return num2;
	}

	public static float SqrDistanceToHumans(Vector3 position)
	{
		int frameCount = Time.frameCount;
		if (_humansFrame != frameCount)
		{
			_humansFrame = frameCount;
			Humans.Clear();
			GameWorld gameWorld = (Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null);
			if (gameWorld != null && gameWorld.AllAlivePlayersList != null)
			{
				Il2CppSystem.Collections.Generic.List<Player> allAlivePlayersList = gameWorld.AllAlivePlayersList;
				for (int i = 0; i < allAlivePlayersList.Count; i++)
				{
					Player player = allAlivePlayersList[i];
					if (player != null && !player.IsAI)
					{
						Humans.Add(player.Position);
					}
				}
			}
		}
		if (Humans.Count == 0)
		{
			return 0f;
		}
		float num = float.MaxValue;
		for (int j = 0; j < Humans.Count; j++)
		{
			float sqrMagnitude = (Humans[j] - position).sqrMagnitude;
			if (sqrMagnitude < num)
			{
				num = sqrMagnitude;
			}
		}
		return num;
	}
}
