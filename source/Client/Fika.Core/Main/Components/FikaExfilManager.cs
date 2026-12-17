using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Comfort.Common;
using CommonAssets.Scripts.Game;
using EFT;
using EFT.HealthSystem;
using EFT.Interactive;
using EFT.Interactive.SecretExfiltrations;
using EFT.InventoryLogic.Operations;
using Fika.Core.Main.GameMode;
using Fika.Core.Main.Players;
using Fika.Core.Main.Utils;
using Fika.Core.Networking;
using Fika.Core.Networking.Packets.Generic;
using Fika.Core.Networking.Packets.Generic.SubPackets;
using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppSystem;
using Il2CppSystem.Collections.Generic;
using JsonType;
using UnityEngine;

namespace Fika.Core.Main.Components;

public class FikaExfilManager(nint pointer) : MonoBehaviour(pointer)
{
	private class ExtractionPlayerHandler(Player player, ExfiltrationPoint point, float startTime)
	{
		public readonly FikaPlayer Player = player.TryCast<FikaPlayer>() ?? throw new System.InvalidOperationException("Extraction handler received a non-Fika player");

		public readonly ExfiltrationPoint ExfilPoint = point;

		public readonly float StartTime = startTime;
	}

	private CoopGame _game;

	private System.Collections.Generic.List<ExtractionPlayerHandler> _playerHandlers;

	private System.Collections.Generic.List<ExfiltrationPoint> _countdownPoints;

	private ExfiltrationPoint[] _exfiltrationPoints;

	private SecretExfiltrationPoint[] _secretExfiltrationPoints;

	private System.Action<ExfiltrationPoint, Player> _startExtraction;

	private System.Action<ExfiltrationPoint, Player> _cancelExtraction;

	private System.Action<ExfiltrationPoint, EExfiltrationStatus> _statusChanged;

	private System.Action<ExfiltrationPoint, EExfiltrationStatus> _gameStatusChanged;

	private System.Action<ExfiltrationPoint, EExfiltrationStatus> _newSecretExit;

	private System.Action<string, bool> _pointFound;

	private readonly System.Collections.Generic.Dictionary<nint, ExfiltrationPoint> _boundPoints = new System.Collections.Generic.Dictionary<nint, ExfiltrationPoint>();

	private readonly System.Collections.Generic.List<ExtractionPlayerHandler> _handlerSnapshot = new System.Collections.Generic.List<ExtractionPlayerHandler>();

	private readonly System.Collections.Generic.List<ExfiltrationPoint> _countdownSnapshot = new System.Collections.Generic.List<ExfiltrationPoint>();

	public FikaExfilManager()
		: this(ClassInjector.DerivedConstructorPointer<FikaExfilManager>())
	{
		ClassInjector.DerivedConstructorBody(this);
	}

	protected void Awake()
	{
		_game = gameObject.GetComponent<CoopGame>();
		_startExtraction = ExfiltrationPoint_OnStartExtraction;
		_cancelExtraction = ExfiltrationPoint_OnCancelExtraction;
		_statusChanged = ExfiltrationPoint_OnStatusChanged;
		_gameStatusChanged = _game.OnStatusChangedHandler;
		_newSecretExit = _game.ShowNewSecretExit;
		_pointFound = SecretExfiltrationPoint_OnPointFoundEvent;
		_playerHandlers = new System.Collections.Generic.List<ExtractionPlayerHandler>();
		_countdownPoints = new System.Collections.Generic.List<ExfiltrationPoint>();
		_exfiltrationPoints = System.Array.Empty<ExfiltrationPoint>();
		_secretExfiltrationPoints = System.Array.Empty<SecretExfiltrationPoint>();
	}

	protected void Update()
	{
		UpdateMeasured();
	}

	private void UpdateMeasured()
	{
		if (_exfiltrationPoints == null || _secretExfiltrationPoints == null)
		{
			return;
		}
		FikaFlareExfil.HostTick();
		FikaFlareExfil.FeedbackTick();
		if (FikaExtractDiag.ShouldSample())
		{
			FikaExtractDiag.Sample();
		}
		_handlerSnapshot.Clear();
		_handlerSnapshot.AddRange(_playerHandlers);
		for (int i = 0; i < _handlerSnapshot.Count; i++)
		{
			ExtractionPlayerHandler extractionPlayerHandler = _handlerSnapshot[i];
			if (!(extractionPlayerHandler.StartTime + extractionPlayerHandler.ExfilPoint.Settings.ExfiltrationTime - _game.PastTime > 0f) && FikaFlareExfil.MayExtract(extractionPlayerHandler.Player.ProfileId, extractionPlayerHandler.ExfilPoint.Settings.Name) && _playerHandlers.Remove(extractionPlayerHandler))
			{
				_game.ExitLocation = extractionPlayerHandler.ExfilPoint.Settings.Name;
				_game.Extract(extractionPlayerHandler.Player, extractionPlayerHandler.ExfilPoint);
			}
		}
		_countdownSnapshot.Clear();
		_countdownSnapshot.AddRange(_countdownPoints);
		for (int j = 0; j < _countdownSnapshot.Count; j++)
		{
			ExfiltrationPoint exfiltrationPoint = _countdownSnapshot[j];
			if (!(_game.PastTime - exfiltrationPoint.ExfiltrationStartTime > exfiltrationPoint.Settings.ExfiltrationTime) || !_countdownPoints.Remove(exfiltrationPoint))
			{
				continue;
			}
			bool flag = false;
			foreach (Player item in exfiltrationPoint.Entered)
			{
				if (!(item == null) && item.IsYourPlayer && item.HealthController.IsAlive && !exfiltrationPoint.UnmetRequirements(item).AsManaged().Any() && FikaFlareExfil.MayExtract(item.ProfileId, exfiltrationPoint.Settings.Name))
				{
					_game.ExitLocation = exfiltrationPoint.Settings.Name;
					FikaPlayer fikaPlayer = item.TryCast<FikaPlayer>();
					if ((object)fikaPlayer != null)
					{
						_game.Extract(fikaPlayer, exfiltrationPoint);
						flag = true;
						break;
					}
				}
			}
			if (!flag && FikaFlareExfil.IsGatedPoint(exfiltrationPoint.Settings.Name) && !FikaFlareExfil.LocalPlayerAllowed(exfiltrationPoint.Settings.Name))
			{
				_countdownPoints.Add(exfiltrationPoint);
			}
			else
			{
				exfiltrationPoint.ExternalSetStatus((!exfiltrationPoint.Reusable) ? EExfiltrationStatus.NotPresent : EExfiltrationStatus.UncompleteRequirements);
			}
		}
	}

	public void Run(ExfiltrationPoint[] exfilPoints, SecretExfiltrationPoint[] secretExfilPoints)
	{
		FikaFlareExfil.CaptureInitialStatus(exfilPoints, secretExfilPoints);
		System.Collections.Generic.HashSet<nint> hashSet = new System.Collections.Generic.HashSet<nint>(exfilPoints.Select((ExfiltrationPoint point) => point.Pointer));
		hashSet.UnionWith(secretExfilPoints.Select((SecretExfiltrationPoint point) => point.Pointer));
		ReleaseBindings(hashSet);
		foreach (ExfiltrationPoint exfiltrationPoint in exfilPoints)
		{
			UpdateExfilPointFromServer(exfiltrationPoint, enable: true);
			exfiltrationPoint.OnStatusChanged += _gameStatusChanged;
			_game.UpdateExfiltrationUi(exfiltrationPoint, contains: false, initial: true);
			if (FikaPlugin.Instance.Settings.DynamicVExfils && exfiltrationPoint.Settings.PlayersCount > 0 && exfiltrationPoint.Settings.PlayersCount < FikaSingleton<IFikaNetworkManager>.Instance.PlayerAmount)
			{
				exfiltrationPoint.Settings.PlayersCount = FikaSingleton<IFikaNetworkManager>.Instance.PlayerAmount;
			}
		}
		foreach (SecretExfiltrationPoint secretExfiltrationPoint in secretExfilPoints)
		{
			UpdateExfilPointFromServer(secretExfiltrationPoint, enable: true);
			secretExfiltrationPoint.OnStatusChanged += _gameStatusChanged;
			secretExfiltrationPoint.OnStatusChanged += _newSecretExit;
			_game.UpdateExfiltrationUi(secretExfiltrationPoint, contains: false, initial: true);
			secretExfiltrationPoint.OnPointFoundEvent += (Il2CppSystem.Action<string, bool>)_pointFound;
		}
		_exfiltrationPoints = exfilPoints;
		_secretExfiltrationPoints = secretExfilPoints;
		FikaExtractDiag.OnRaidBound(_game, exfilPoints.Length, secretExfilPoints.Length);
	}

	private void SecretExfiltrationPoint_OnPointFoundEvent(string exitName, bool sharedExit)
	{
		FikaPlayer fikaPlayer = Singleton<GameWorld>.Instance?.MainPlayer?.TryCast<FikaPlayer>();
		if (!(fikaPlayer == null))
		{
			string teamId = (string.IsNullOrEmpty(fikaPlayer.TeamId) ? fikaPlayer.GroupId : fikaPlayer.TeamId);
			FikaSingleton<IFikaNetworkManager>.Instance.SendGenericPacket(EGenericSubPacketType.SecretExfilFound, SecretExfilFound.FromValue(fikaPlayer.GroupId, teamId, exitName), broadcast: true);
		}
	}

	public void Stop()
	{
		ReleaseBindings(null);
	}

	private void ReleaseBindings(System.Collections.Generic.HashSet<nint> retainedPoints)
	{
		_playerHandlers?.Clear();
		_countdownPoints?.Clear();
		ExfiltrationPoint[] exfiltrationPoints = _exfiltrationPoints;
		SecretExfiltrationPoint[] secretExfiltrationPoints = _secretExfiltrationPoints;
		_exfiltrationPoints = System.Array.Empty<ExfiltrationPoint>();
		_secretExfiltrationPoints = System.Array.Empty<SecretExfiltrationPoint>();
		int num = 0;
		int num2 = 0;
		string text = null;
		if (exfiltrationPoints != null)
		{
			foreach (ExfiltrationPoint exfiltrationPoint in exfiltrationPoints)
			{
				if (exfiltrationPoint == null)
				{
					num++;
					continue;
				}
				try
				{
					UpdateExfilPointFromServer(exfiltrationPoint, enable: false);
					exfiltrationPoint.OnStatusChanged -= _gameStatusChanged;
					if (retainedPoints == null || !retainedPoints.Contains(exfiltrationPoint.Pointer))
					{
						exfiltrationPoint.Disable();
					}
				}
				catch (System.Exception ex)
				{
					num2++;
					if (text == null)
					{
						text = DescribePoint(exfiltrationPoint) + ": " + ex.Message;
					}
				}
			}
		}
		if (secretExfiltrationPoints != null)
		{
			foreach (SecretExfiltrationPoint secretExfiltrationPoint in secretExfiltrationPoints)
			{
				if (secretExfiltrationPoint == null)
				{
					num++;
					continue;
				}
				try
				{
					UpdateExfilPointFromServer(secretExfiltrationPoint, enable: false);
					secretExfiltrationPoint.OnStatusChanged -= _gameStatusChanged;
					secretExfiltrationPoint.OnStatusChanged -= _newSecretExit;
					secretExfiltrationPoint.OnPointFoundEvent -= (Il2CppSystem.Action<string, bool>)_pointFound;
					if (retainedPoints == null || !retainedPoints.Contains(secretExfiltrationPoint.Pointer))
					{
						secretExfiltrationPoint.Disable();
					}
				}
				catch (System.Exception ex2)
				{
					num2++;
					if (text == null)
					{
						text = DescribePoint(secretExfiltrationPoint) + ": " + ex2.Message;
					}
				}
			}
		}
		ExfiltrationPoint[] array = _boundPoints.Values.ToArray();
		foreach (ExfiltrationPoint point in array)
		{
			try
			{
				UpdateExfilPointFromServer(point, enable: false);
			}
			catch (System.Exception ex3)
			{
				num2++;
				if (text == null)
				{
					text = DescribePoint(point) + ": " + ex3.Message;
				}
			}
		}
		_boundPoints.Clear();
		if (num2 > 0)
		{
			FikaGlobals.LogWarning($"[ExfilTeardown] released exfil bindings: {num} destroyed, {num2} failed; first: {text}", "ReleaseBindings");
		}
		else if (num > 0)
		{
			FikaGlobals.LogInfo($"[ExfilTeardown] skipped {num} already destroyed exfiltration point(s)", "ReleaseBindings");
		}
	}

	private static string DescribePoint(ExfiltrationPoint point)
	{
		try
		{
			string text = point?.Settings?.Name;
			return string.IsNullOrEmpty(text) ? "<unnamed>" : text;
		}
		catch
		{
			return "<unreadable>";
		}
	}

	public void UpdateExfilPointFromServer(ExfiltrationPoint point, bool enable)
	{
		if (enable)
		{
			if (_countdownPoints != null && point.Status == EExfiltrationStatus.Countdown && !_countdownPoints.Contains(point))
			{
				_countdownPoints.Add(point);
			}
			if (_boundPoints.TryAdd(point.Pointer, point))
			{
				point.OnStartExtraction += (Il2CppSystem.Action<ExfiltrationPoint, Player>)_startExtraction;
				point.OnCancelExtraction += (Il2CppSystem.Action<ExfiltrationPoint, Player>)_cancelExtraction;
				point.OnStatusChanged += _statusChanged;
			}
		}
		else if (_boundPoints.Remove(point.Pointer))
		{
			point.OnStartExtraction -= (Il2CppSystem.Action<ExfiltrationPoint, Player>)_startExtraction;
			point.OnCancelExtraction -= (Il2CppSystem.Action<ExfiltrationPoint, Player>)_cancelExtraction;
			point.OnStatusChanged -= _statusChanged;
		}
	}

	private void OnDestroy()
	{
		Stop();
	}

	internal System.Collections.Generic.List<string> DescribeExtractionHandlers()
	{
		System.Collections.Generic.List<string> list = new System.Collections.Generic.List<string>();
		for (int i = 0; i < _playerHandlers.Count; i++)
		{
			try
			{
				string text = _playerHandlers[i].ExfilPoint?.Settings?.Name;
				if (!string.IsNullOrEmpty(text))
				{
					list.Add(text);
				}
			}
			catch (System.Exception)
			{
			}
		}
		return list;
	}

	private void ExfiltrationPoint_OnCancelExtraction(ExfiltrationPoint point, Player player)
	{
		if (player.IsYourPlayer)
		{
			ExtractionPlayerHandler extractionPlayerHandler = _playerHandlers.FirstOrDefault((ExtractionPlayerHandler x) => x.Player == player);
			if (extractionPlayerHandler != null)
			{
				_playerHandlers.Remove(extractionPlayerHandler);
			}
		}
	}

	private void ExfiltrationPoint_OnStartExtraction(ExfiltrationPoint point, Player player)
	{
		if (player.IsYourPlayer && _playerHandlers.All((ExtractionPlayerHandler x) => x.Player != player))
		{
			_playerHandlers.Add(new ExtractionPlayerHandler(player, point, _game.PastTime));
		}
	}

	private void ExfiltrationPoint_OnStatusChanged(ExfiltrationPoint point, EExfiltrationStatus prevStatus)
	{
		bool flag = _countdownPoints.Contains(point);
		if (flag && point.Status != EExfiltrationStatus.Countdown)
		{
			float num = _game.PastTime - point.ExfiltrationStartTime;
			float num2 = point.Settings.ExfiltrationTime - num;
			bool flag2 = false;
			foreach (Player item in point.Entered)
			{
				if (item != null && item.IsYourPlayer && item.HealthController != null && item.HealthController.IsAlive)
				{
					flag2 = true;
					break;
				}
			}
			if (((point.ExfiltrationStartTime > 0f && num2 > 0f) & flag2) && point.Status != EExfiltrationStatus.NotPresent && point.Status != EExfiltrationStatus.Hidden)
			{
				FikaGlobals.LogInfo($"[CarExtract] kept the local countdown of '{point.Settings.Name}' (host status {point.Status}, remaining {num2:F1}s of {point.Settings.ExfiltrationTime:F0}s) " + "- this machine still finishes it itself", "FikaExfilManager");
			}
			else
			{
				point.ExfiltrationStartTime = -100f;
				_countdownPoints.Remove(point);
				if (IsPaidExfiltrationPoint(point))
				{
					FikaGlobals.LogInfo($"[CarExtract] point '{point.Settings.Name}' left the countdown (status {point.Status}, queued {point.QueuedPlayers?.Count ?? 0}, remaining {num2:F1}s)", "ExfiltrationPoint_OnStatusChanged");
				}
			}
		}
		if (flag || point.Status != EExfiltrationStatus.Countdown)
		{
			return;
		}
		float exfiltrationStartTime = point.ExfiltrationStartTime;
		if (exfiltrationStartTime <= 0f && exfiltrationStartTime > -90f)
		{
			point.ExfiltrationStartTime = _game.PastTime;
			if (IsPaidExfiltrationPoint(point))
			{
				FikaGlobals.LogInfo($"[CarExtract] activation broadcast: point '{point.Settings.Name}' started its countdown at {point.ExfiltrationStartTime}, queued {point.QueuedPlayers?.Count ?? 0}", "ExfiltrationPoint_OnStatusChanged");
			}
			if (FikaFlareExfil.IsGatedPoint(point.Settings.Name))
			{
				FikaFlareExfil.LogCountdownSuppressed(point.Settings.Name);
			}
			else
			{
				System.Collections.Generic.List<string> sharedPaidProfileIds = null;
				if (IsPaidExfiltrationPoint(point))
				{
					sharedPaidProfileIds = SharePaidExfiltrationWithTheSquad(point);
				}
				string[] sharedPaidArray = sharedPaidProfileIds != null && sharedPaidProfileIds.Count > 0 ? sharedPaidProfileIds.ToArray() : null;
				FikaSingleton<IFikaNetworkManager>.Instance.SendGenericPacket(EGenericSubPacketType.ExfilCountdown, ExfilCountdown.FromValue(point.Settings.Name, point.ExfiltrationStartTime, sharedPaidArray), broadcast: true);
			}
		}
		_countdownPoints.Add(point);
	}

	private System.Collections.Generic.List<string> SharePaidExfiltrationWithTheSquad(ExfiltrationPoint point)
	{
		System.Collections.Generic.List<string> sharedTo = new System.Collections.Generic.List<string>();
		try
		{
			if (!FikaBackendUtils.IsServer)
			{
				return sharedTo;
			}
			FikaPlugin instance = FikaPlugin.Instance;
			if (instance == null || instance.Settings?.PaidExfilHostSharesSquad?.Value != true)
			{
				return sharedTo;
			}
			bool flag = false;
			foreach (Player item in point.Entered)
			{
				if (item != null && item.IsYourPlayer && HasPlayerPaid(point, item))
				{
					flag = true;
					break;
				}
			}
			if (!flag)
			{
				return sharedTo;
			}
			int num = 0;
			foreach (Player item2 in point.Entered)
			{
				if (item2 == null || item2.IsYourPlayer)
				{
					continue;
				}
				IHealthController healthController = item2.HealthController;
				if (healthController != null && healthController.IsAlive && !HasPlayerPaid(point, item2))
				{
					try
					{
						point.OnItemTransferred(item2);
						num++;
						sharedTo.Add(item2.ProfileId);
						FikaGlobals.LogInfo($"[CarExtract] the host paid, so '{point.Settings.Name}' now counts a teammate as paid too (they were inside the point): {item2.ProfileId}", "SharePaidExfiltrationWithTheSquad");
					}
					catch (System.Exception ex)
					{
						FikaGlobals.LogWarning($"[CarExtract] could not share the host's payment with {item2.ProfileId} at '{point.Settings.Name}': {ex.Message}", "SharePaidExfiltrationWithTheSquad");
					}
				}
			}
			if (num > 0)
			{
				FikaGlobals.LogWarning($"[CarExtract] the host's payment at '{point.Settings.Name}' was shared with {num} teammate(s) inside the point; queued now {((!(point.QueuedPlayers == null)) ? point.QueuedPlayers.Count : 0)}", "SharePaidExfiltrationWithTheSquad");
			}
		}
		catch (System.Exception ex2)
		{
			FikaGlobals.LogWarning($"[CarExtract] sharing the host's payment failed at '{point.Settings?.Name}': {ex2.Message}", "SharePaidExfiltrationWithTheSquad");
		}
		return sharedTo;
	}

	internal static void ExpandExitCapacity(bool isServer)
	{
		try
		{
			if (!isServer)
			{
				return;
			}
			int valueOrDefault = (FikaPlugin.Instance?.Settings?.ExpandedExitPlayers?.Value).GetValueOrDefault();
			if (valueOrDefault <= 0)
			{
				return;
			}
			ExfiltrationController instance = ExfiltrationController.Instance;
			if (instance == null || instance.ExfiltrationPoints == null)
			{
				return;
			}
			int num = 0;
			foreach (ExfiltrationPoint exfiltrationPoint in instance.ExfiltrationPoints)
			{
				if (exfiltrationPoint?.Settings == null)
				{
					continue;
				}
				int playersCount = exfiltrationPoint.Settings.PlayersCount;
				if (playersCount < valueOrDefault)
				{
					exfiltrationPoint.Settings.PlayersCount = valueOrDefault;
					num++;
					if (IsPaidExfiltrationPoint(exfiltrationPoint))
					{
						FikaGlobals.LogInfo($"[CarExtract] '{exfiltrationPoint.Settings.Name}' now takes up to {valueOrDefault} players (was {playersCount})", "ExpandExitCapacity");
					}
				}
			}
			if (num > 0)
			{
				FikaGlobals.LogWarning($"[CarExtract] raised the player limit of {num} exit(s) to {valueOrDefault} " + "so a full squad can leave together", "ExpandExitCapacity");
			}
			ExpandTransitCapacity(valueOrDefault);
		}
		catch (System.Exception ex)
		{
			FikaGlobals.LogWarning("[CarExtract] expanding the exit capacity failed: " + ex.Message, "ExpandExitCapacity");
		}
	}

	private static void ExpandTransitCapacity(int target)
	{
		int num = 0;
		foreach (TransitPoint allObject in LocationScene.GetAllObjects<TransitPoint>())
		{
			try
			{
				if (!(allObject == null))
				{
					LocationSettings.Location.TransitParameters parameters = allObject.parameters;
					if (!(parameters == null) && parameters.maxGroupSize < target)
					{
						byte maxGroupSize = parameters.maxGroupSize;
						parameters.maxGroupSize = (byte)System.Math.Min(target, 255);
						allObject.parameters = parameters;
						num++;
						FikaGlobals.LogInfo($"[Transit] '{parameters.name}' now takes a group of up to {target} (was {maxGroupSize})", "ExpandTransitCapacity");
					}
				}
			}
			catch (System.Exception ex)
			{
				FikaGlobals.LogWarning("[Transit] could not raise the group size of a transit point: " + ex.Message, "ExpandTransitCapacity");
			}
		}
		if (num > 0)
		{
			FikaGlobals.LogWarning($"[Transit] raised the group size of {num} transit point(s) to {target}", "ExpandTransitCapacity");
		}
	}

	internal static bool IsPaidExfiltrationPoint(ExfiltrationPoint point)
	{
		try
		{
			return point != null && point.TransferItemRequirement != null;
		}
		catch
		{
			return false;
		}
	}

	internal static bool HasPlayerPaid(ExfiltrationPoint point, Player player)
	{
		try
		{
			if (point == null || player == null)
			{
				return false;
			}
			if (point.HasMetRequirements(player.ProfileId))
			{
				return true;
			}
			Il2CppSystem.Collections.Generic.List<int> queuedPlayers = point.QueuedPlayers;
			if (queuedPlayers == null)
			{
				return false;
			}
			return queuedPlayers.Contains(player.Id) || queuedPlayers.Contains(player.RaidId);
		}
		catch (System.Exception ex)
		{
			FikaGlobals.LogWarning($"[CarExtract] failed to read the paid state of '{point?.Settings?.Name}': {ex.Message}", "HasPlayerPaid");
			return false;
		}
	}

	internal static ExfiltrationPoint FindExfiltrationPoint(string pointName)
	{
		if (string.IsNullOrEmpty(pointName))
		{
			return null;
		}
		ExfiltrationController instance = ExfiltrationController.Instance;
		if (instance == null)
		{
			return null;
		}
		Il2CppReferenceArray<ExfiltrationPoint> exfiltrationPoints = instance.ExfiltrationPoints;
		if (exfiltrationPoints != null)
		{
			for (int i = 0; i < exfiltrationPoints.Length; i++)
			{
				if (exfiltrationPoints[i] != null && exfiltrationPoints[i].Settings?.Name == pointName)
				{
					return exfiltrationPoints[i];
				}
			}
		}
		Il2CppReferenceArray<SecretExfiltrationPoint> secretExfiltrationPoints = instance.SecretExfiltrationPoints;
		if (secretExfiltrationPoints != null)
		{
			for (int j = 0; j < secretExfiltrationPoints.Length; j++)
			{
				if (secretExfiltrationPoints[j] != null && secretExfiltrationPoints[j].Settings?.Name == pointName)
				{
					return secretExfiltrationPoints[j];
				}
			}
		}
		return null;
	}

	internal static string DescribePaymentItems(TransferExfiltrationPaymentOperationDescriptor descriptor)
	{
		try
		{
			Il2CppReferenceArray<DestroyedItem> il2CppReferenceArray = descriptor?.Items;
			if (il2CppReferenceArray == null || il2CppReferenceArray.Length == 0)
			{
				return "no items";
			}
			StringBuilder stringBuilder = new StringBuilder();
			for (int i = 0; i < il2CppReferenceArray.Length; i++)
			{
				DestroyedItem destroyedItem = il2CppReferenceArray[i];
				if (i > 0)
				{
					stringBuilder.Append(", ");
				}
				stringBuilder.Append(destroyedItem.ItemId).Append(" x").Append(destroyedItem.NumberToDestroy);
			}
			return stringBuilder.ToString();
		}
		catch (System.Exception ex)
		{
			return "items unavailable (" + ex.Message + ")";
		}
	}
}
