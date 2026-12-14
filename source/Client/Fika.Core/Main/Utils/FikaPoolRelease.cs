using System;
using EFT.AssetsManager;
using UnityEngine;

namespace Fika.Core.Main.Utils;

internal static class FikaPoolRelease
{
	internal static bool ReturnToPool(GameObject gameObject, string reason)
	{
		if (gameObject == null)
		{
			return false;
		}
		try
		{
			AssetPoolObject.ReturnToPool(gameObject);
			return true;
		}
		catch (Exception ex)
		{
			FikaGlobals.LogWarning($"[PoolRelease] skipped a game object ({reason}): {ex.GetType().Name}: {ex.Message}", "ReturnToPool");
			return false;
		}
	}
}
