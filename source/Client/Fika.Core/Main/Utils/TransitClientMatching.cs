using System;
using System.Threading.Tasks;
using Comfort.Common;
using EFT;
using EFT.UI;
using Fika.Core.Main.GameMode;
using Il2CppSystem;
using Il2CppSystem.Threading.Tasks;
using UnityEngine;

namespace Fika.Core.Main.Utils;

internal static class TransitClientMatching
{
	private const int RaidGoneTimeoutSeconds = 120;

	private const int PollMilliseconds = 100;

	private static int _redirects;

	private static bool _running;

	internal static Il2CppSystem.Threading.Tasks.Task Intercept(TarkovApplication application)
	{
		_redirects++;
		if (_running)
		{
			FikaGlobals.LogWarning("[TransitMatch] a second client transit redirect was requested while the first one is still running (redirect #" + _redirects + "); the caller keeps waiting and nothing is started twice", "Intercept");
			return NeverCompletes();
		}
		FikaGlobals.LogWarning("[TransitMatch] the client would ask the backend for an online transit match; redirecting this hop to the local raid start instead (redirect #" + _redirects + ", " + Describe(application) + ")", "Intercept");
		_running = true;
		return NativeTask.FromManaged(MainThreadDispatcher.RunAsync(() => RedirectAsync(application)));
	}

	private static async System.Threading.Tasks.Task RedirectAsync(TarkovApplication application)
	{
		_ = 1;
		try
		{
			await WaitForRaidToDisappearAsync();
			RaidSettings raidSettings = application._raidSettings;
			if (raidSettings == null)
			{
				FikaGlobals.LogWarning("[TransitMatch] the raid settings were null when the next map was about to start, so the transit stops at a black loading screen instead of asking the backend; " + Describe(application), "RedirectAsync");
				return;
			}
			FikaGlobals.LogWarning("[TransitMatch] starting the next map locally: LocalGameMatching(inTransition: true) (location=" + (application.TransitionStatus?.Location ?? raidSettings.LocationId) + ", timeVariant=" + raidSettings.SelectedDateTime.ToString() + ", tws=" + raidSettings.TimeAndWeatherSettings.ToString() + ")", "RedirectAsync");
			await application.LocalGameMatching(raidSettings.TimeAndWeatherSettings, inTransition: true).AsManaged();
			FikaGlobals.LogWarning("[TransitMatch] LocalGameMatching(inTransition: true) returned; the opening-side sync (character announce -> host ack -> version compare -> wait for everyone -> load sync) takes over from here", "RedirectAsync");
		}
		catch (System.Exception ex)
		{
			FikaGlobals.LogWarning("[TransitMatch] starting the next map locally failed: " + ex?.ToString() + "; the transit ends on an error screen instead (same as before this patch)", "RedirectAsync");
			try
			{
				Singleton<PreloaderUI>.Instance.ShowErrorScreen("FIKA TRANSIT FAILED", "The next map could not be started locally: " + ex.Message + "\n\nSee BepInEx/LogOutput.log for the full stack trace.", (Il2CppSystem.Action)null);
			}
			catch (System.Exception ex2)
			{
				FikaGlobals.LogWarning("[TransitMatch] showing the transit error screen also failed: " + ex2.Message, "RedirectAsync");
			}
		}
		finally
		{
			_running = false;
		}
	}

	private static async System.Threading.Tasks.Task WaitForRaidToDisappearAsync()
	{
		float startedAt = Time.realtimeSinceStartup;
		float reportedAt = 0f;
		bool instantiated;
		bool instantiated2;
		while (true)
		{
			instantiated = Singleton<AbstractGame>.Instantiated;
			instantiated2 = FikaSingleton<IFikaGame>.Instantiated;
			if (!instantiated && !instantiated2)
			{
				float num = Time.realtimeSinceStartup - startedAt;
				if (num >= 0.5f)
				{
					FikaGlobals.LogWarning("[TransitMatch] the old raid was gone after " + num.ToString("0.0") + "s; the next map can start", "WaitForRaidToDisappearAsync");
				}
				return;
			}
			float num2 = Time.realtimeSinceStartup - startedAt;
			if (num2 >= 120f)
			{
				break;
			}
			if (num2 >= reportedAt)
			{
				reportedAt = num2 + 5f;
				FikaGlobals.LogWarning("[TransitMatch] waiting for the old raid to disappear: " + num2.ToString("0") + "s (abstractGame=" + instantiated + ", fikaGame=" + instantiated2 + ")", "WaitForRaidToDisappearAsync");
			}
			await System.Threading.Tasks.Task.Delay(100);
		}
		FikaGlobals.LogWarning("[TransitMatch] the old raid was still alive after " + 120 + "s (abstractGame=" + instantiated + ", fikaGame=" + instantiated2 + "); starting the next map anyway rather than leaving the client stuck", "WaitForRaidToDisappearAsync");
	}

	private static string Describe(TarkovApplication application)
	{
		try
		{
			TransitionStatus transitionStatus = application.TransitionStatus;
			return "transit=" + FikaBackendUtils.IsTransit + " status=(" + ((transitionStatus == null) ? "null" : ("inTransition=" + transitionStatus.InTransition + " location=" + transitionStatus.Location + " mode=" + transitionStatus.Mode.ToString() + " side=" + transitionStatus.Side.ToString() + " time=" + transitionStatus.Time)) + ") raidAlive=" + Singleton<AbstractGame>.Instantiated + " fikaGame=" + FikaSingleton<IFikaGame>.Instantiated + " clientType=" + FikaBackendUtils.ClientType;
		}
		catch (System.Exception ex)
		{
			return "status unavailable (" + ex.Message + ")";
		}
	}

	internal static Il2CppSystem.Threading.Tasks.Task NeverCompletes()
	{
		return new Il2CppSystem.Threading.Tasks.TaskCompletionSource<Il2CppSystem.Object>().Task;
	}
}
