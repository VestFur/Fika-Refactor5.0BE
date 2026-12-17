using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Comfort.Common;
using CommonAssets.Scripts.Game;
using EFT;
using EFT.Communications;
using EFT.GlobalEvents;
using EFT.HealthSystem;
using EFT.Interactive;
using EFT.InventoryLogic;
using EFT.UI;
using Fika.Core.Main.BaseClasses;
using Fika.Core.Main.Components;
using Fika.Core.Main.GameMode;
using Fika.Core.Main.Players;
using Fika.Core.Main.Utils;
using Fika.Core.Networking;
using Fika.Core.Networking.LiteNetLib;
using Fika.Core.Networking.Packets.Communication;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppSystem;
using Il2CppSystem.Collections.Generic;
using JsonType;
using UnityEngine;

namespace Fika.Core.Main.HostClasses;

public class FikaHostTransitController : FikaWorldController<LocalTransitController>
{
	private readonly LocalRaidSettings _localRaidSettings;

	private readonly FikaServer _server;

	private readonly System.Collections.Generic.Dictionary<string, int> _playersInTransitZone;

	private readonly System.Collections.Generic.HashSet<int> _transittedPlayers;

	private readonly System.Collections.Generic.HashSet<string> _zoneCheckLogged = new System.Collections.Generic.HashSet<string>();

	private readonly System.Collections.Generic.HashSet<string> _zoneExitLogged = new System.Collections.Generic.HashSet<string>();

	private bool _zoneCheckFirstCall;

	private readonly System.Collections.Generic.Dictionary<string, int> _interactedPlayers = new System.Collections.Generic.Dictionary<string, int>();

	private readonly System.Collections.Generic.HashSet<string> _interactionLogged = new System.Collections.Generic.HashSet<string>();

	private readonly System.Collections.Generic.HashSet<string> _answerLogged = new System.Collections.Generic.HashSet<string>();

	private readonly System.Collections.Generic.HashSet<int> _transferIssued = new System.Collections.Generic.HashSet<int>();

	private readonly System.Collections.Generic.List<string> _transferFailures = new System.Collections.Generic.List<string>();

	private int _countdownPointId = -1;

	private float _countdownEndsAt;

	private int _countdownSeconds;

	private int _lastBroadcastSecond = -1;

	private int _lastNativeTimerPointId = -1;

	private Il2CppSystem.Collections.Generic.Dictionary<int, ushort> _lastNativeTimers;

	private int _panelSurfacePointId = -1;

	private float _panelSurfaceSeconds = -1f;

	private float _panelSurfaceStartedAt;

	private int _panelSurfaceRestarts;

	private float _panelSurfaceReshowAt = -1f;

	private int _nativeTimerRepeatsSkipped;

	private int _nativeTimerRepeatsLogged;

	private string _recheckLoggedSignature;

	private int _recheckCount;

	private int _recheckFailures;

	private float _transferGraceEndsAt = -1f;

	private int _pendingTransferPointId = -1;

	private bool _countdownPaused;

	private int _countdownPausedRemaining;

	private float _countdownPausedAt;

	private int _countdownPauses;

	private string _countdownPausedOutside;

	private readonly System.Collections.Generic.Dictionary<string, float> _pressNudgedAt = new System.Collections.Generic.Dictionary<string, float>();

	private readonly System.Collections.Generic.Dictionary<string, int> _pressNudges = new System.Collections.Generic.Dictionary<string, int>();

	private string _lastTransitHash;

	private Il2CppSystem.Collections.Generic.Dictionary<string, ProfileKey> _lastTransitKeys;

	private int _lastTransitPlayersCount;

	private const float TransferGraceSeconds = 8f;

	public bool IsEvent { get; }

	public int AliveTransitPlayers => _transittedPlayers.Count;

	public FikaHostTransitController(TransitGlobalSettings settings, Il2CppReferenceArray<LocationSettings.Location.TransitParameters> parameters, Profile profile, LocalRaidSettings localRaidSettings)
		: base(new LocalTransitController(settings, parameters, profile, localRaidSettings))
	{
		IsEvent = localRaidSettings.transitionType.HasFlagNoBox(ELocationTransition.Event);
		_localRaidSettings = localRaidSettings;
		Il2CppStringArray maps = FikaTransitHistory.AppendLocation(localRaidSettings);
		Native.summonedTransits[profile.Id] = new Transit(localRaidSettings.transition.transitionRaidId, localRaidSettings.transition.transitionCount, maps, IsEvent);
		Native.TransferItemsController.InitItemControllerServer("656f0f98d80a697f855d34b1", "BTR");
		_server = FikaSingleton<FikaServer>.Instance;
		_playersInTransitZone = new System.Collections.Generic.Dictionary<string, int>();
		_transittedPlayers = new System.Collections.Generic.HashSet<int>();
	}

	internal void OnHostPlayerEnter(TransitPoint point, Player player)
	{
		if (!Native.TryGetAccessToLocation(player, point.parameters.id, out var _))
		{
			if (player.IsYourPlayer)
			{
				Native.AccessNotGrantedNotification();
			}
			return;
		}
		TransitZonePresence.RecordInZone(_playersInTransitZone, player.ProfileId, point.parameters.id, "host player entered the zone");
		EnsureTransferStashFor(player, point, "entered the point (native trigger)");
		if (!Native.transitPlayers.ContainsKey(player.ProfileId))
		{
			player.TryCast<FikaPlayer>()?.UpdateBtrTraderServiceData().HandleExceptions();
			if (player.IsYourPlayer)
			{
				Native.ShowInteraction(point.parameters.id, player, Native.GetSelectedTime());
				return;
			}
			TransitEventPacket packet = new TransitEventPacket
			{
				EventType = TransitEventPacket.ETransitEventType.Interaction,
				TransitEvent = new TransitInteractionEvent
				{
					PlayerRaidId = player.RaidId,
					PointId = point.parameters.id,
					Type = TransitInteractionEvent.EType.Show
				}
			};
			_server.SendData(ref packet, DeliveryMethod.ReliableOrdered);
		}
		else
		{
			Native.pointsById[point.parameters.id].GroupEnter(player);
		}
	}

	internal void OnRemotePlayerZonePresence(string profileId, int pointId, TransitZonePresencePacket.ETransitZonePresenceKind kind)
	{
		if (string.IsNullOrEmpty(profileId))
		{
			return;
		}
		TransitPoint value;
		if (kind == TransitZonePresencePacket.ETransitZonePresenceKind.Left)
		{
			OnRemotePlayerLeftZone(profileId, pointId);
		}
		else if (Native.pointsById.TryGetValue(pointId, out value))
		{
			string text = ((kind == TransitZonePresencePacket.ETransitZonePresenceKind.In) ? "client reported entering the zone" : "client interaction fallback");
			TransitDropouts.Clear(profileId, "a zone report of this peer arrived");
			if (TransitZonePresence.RecordInZone(_playersInTransitZone, profileId, pointId, text))
			{
				SendInteractionShow(profileId, pointId, text);
				EnsureTransferStashFor(FindHumanPlayer(profileId), FindPoint(pointId), text);
			}
		}
	}

	private void SendInteractionShow(string profileId, int pointId, string reason)
	{
		Player player = FindHumanPlayer(profileId);
		if (!(player == null) && !player.IsYourPlayer && !Native.transitPlayers.ContainsKey(profileId))
		{
			TransitEventPacket packet = new TransitEventPacket
			{
				EventType = TransitEventPacket.ETransitEventType.Interaction,
				TransitEvent = new TransitInteractionEvent
				{
					PlayerRaidId = player.RaidId,
					PointId = pointId,
					Type = TransitInteractionEvent.EType.Show
				}
			};
			_server.SendData(ref packet, DeliveryMethod.ReliableOrdered);
		}
	}

	private void OnRemotePlayerLeftZone(string profileId, int reportedPointId)
	{
		if (!_playersInTransitZone.TryGetValue(profileId, out var value))
		{
			return;
		}
		Player player = FindHumanPlayer(profileId);
		bool flag = player != null && (player.HealthController?.IsAlive ?? false);
		bool flag2 = player != null && _transittedPlayers.Contains(player.RaidId);
		int num;
		if (player != null)
		{
			FikaPlayer fikaPlayer = player.TryCast<FikaPlayer>();
			if ((object)fikaPlayer != null)
			{
				num = (FikaSingleton<IFikaNetworkManager>.Instance.CoopHandler.ExtractedPlayers.Contains(fikaPlayer.NetId) ? 1 : 0);
				goto IL_0088;
			}
		}
		num = 0;
		goto IL_0088;
		IL_0088:
		bool flag3 = (byte)num != 0;
		bool flag4 = flag && !flag2 && !flag3 && IsInsidePointBounds(value, player);
		if (player == null || !flag || flag2 || !flag3)
		{
		}
		if (!(player == null))
		{
			DescribePlayerPlacement(value, player);
		}
		if (flag4)
		{
			_zoneExitLogged.Add(profileId + "@" + value);
		}
		else
		{
			TransitZonePresence.RemoveFromZone(_playersInTransitZone, profileId, "client left the zone");
		}
	}

	private TransitPoint FindPoint(int pointId)
	{
		if (!(Native.pointsById != null) || !Native.pointsById.TryGetValue(pointId, out var value))
		{
			return null;
		}
		return value;
	}

	private bool IsInsidePointBounds(int pointId, Player player)
	{
		if (player == null)
		{
			return false;
		}
		TransitPoint transitPoint = FindPoint(pointId);
		if (transitPoint == null)
		{
			return false;
		}
		Vector3 position = player.Position;
		Il2CppArrayBase<Collider> componentsInChildren = transitPoint.GetComponentsInChildren<Collider>(includeInactive: true);
		if (componentsInChildren != null)
		{
			for (int i = 0; i < componentsInChildren.Count; i++)
			{
				Collider collider = componentsInChildren[i];
				if (collider != null && collider.bounds.Contains(position))
				{
					return true;
				}
			}
		}
		return false;
	}

	private string DescribePlayerPlacement(int pointId, Player player)
	{
		Vector3 position = player.Position;
		StringBuilder stringBuilder = new StringBuilder();
		stringBuilder.Append("pos=(").Append(position.x.ToString("F1")).Append(',')
			.Append(position.y.ToString("F1"))
			.Append(',')
			.Append(position.z.ToString("F1"))
			.Append(')');
		TransitPoint transitPoint = FindPoint(pointId);
		if (transitPoint == null)
		{
			stringBuilder.Append(" point=unavailable");
			return stringBuilder.ToString();
		}
		Vector3 position2 = transitPoint.transform.position;
		stringBuilder.Append(" point=(").Append(position2.x.ToString("F1")).Append(',')
			.Append(position2.y.ToString("F1"))
			.Append(',')
			.Append(position2.z.ToString("F1"))
			.Append(')')
			.Append(" distance=")
			.Append(Vector3.Distance(position, position2).ToString("F1"))
			.Append(" colliders=")
			.Append(transitPoint.GetComponentsInChildren<Collider>(includeInactive: true)?.Count ?? 0);
		return stringBuilder.ToString();
	}

	internal void OnHostPlayerDead(Player player)
	{
		if (!(player == null))
		{
			TransitZonePresence.RemoveFromZone(_playersInTransitZone, player.ProfileId, "host player died");
			DropDeadParticipant(player, "the host player died");
		}
	}

	internal void OnHostPlayerExit(TransitPoint point, Player player)
	{
		bool flag = false;
		try
		{
			flag = Native.transitPlayers != null && Native.transitPlayers.TryGetValue(player.ProfileId, out var value) && (value == point.parameters.id || value == player.RaidId);
		}
		catch (System.Exception)
		{
		}
		if (_playersInTransitZone.TryGetValue(player.ProfileId, out var value2) && value2 == point.parameters.id)
		{
			_playersInTransitZone.Remove(player.ProfileId);
		}
		if (flag && _countdownPointId == point.parameters.id && TransitCountdownGuard.AbortWhenSomeoneLeaves)
		{
			CancelCountdown("the host player left the point", " player=" + player.ProfileId + " " + DescribePlayerPlacement(point.parameters.id, player));
			return;
		}
		if (Native.transitPlayers.ContainsKey(player.ProfileId))
		{
			point.GroupExit(player);
		}
		if (player.IsYourPlayer)
		{
			Native.Cancel(player);
			if (!_transittedPlayers.Contains(player.RaidId))
			{
				bool value3 = Native.transitPlayers.Remove(player.ProfileId);
				ReleaseTransitBanFor(player.RaidId, player.ProfileId, $"host player left the point, interaction cancelled (transitRegistrationRemoved={value3})");
			}
		}
		else
		{
			TransitEventPacket packet = new TransitEventPacket
			{
				EventType = TransitEventPacket.ETransitEventType.Interaction,
				TransitEvent = new TransitInteractionEvent
				{
					PlayerRaidId = player.RaidId,
					PointId = point.parameters.id,
					Type = TransitInteractionEvent.EType.Hide
				}
			};
			_server.SendData(ref packet, DeliveryMethod.ReliableOrdered);
		}
	}

	public void Sizes(int pointId, Il2CppSystem.Collections.Generic.Dictionary<int, byte> sizes)
	{
		Native._currentTransitPointId = pointId;
		Il2CppSystem.Collections.Generic.Dictionary<int, byte> dictionary = BuildZoneSizes(pointId, sizes);
		foreach (Il2CppSystem.Collections.Generic.KeyValuePair<int, byte> item in dictionary)
		{
			if (!FikaBackendUtils.IsHeadless && GamePlayerOwner.MyPlayer?.RaidId == item.Key && MonoBehaviourSingleton<GameUI>.Instance != null)
			{
				LocationTransitGroupSize locationTransitGroupSize = MonoBehaviourSingleton<GameUI>.Instance.LocationTransitGroupSize;
				locationTransitGroupSize.Display();
				if (FikaUiPanels.CanDrive((Component)(object)locationTransitGroupSize, "FikaHostTransitController.GroupSize.Show"))
				{
					locationTransitGroupSize.Show(item.Value, Native.GetCurrentPointMaxGroupSize());
				}
			}
		}
		TransitEventPacket packet = new TransitEventPacket
		{
			EventType = TransitEventPacket.ETransitEventType.GroupSize,
			TransitEvent = new TransitGroupSizeEvent
			{
				PointId = pointId,
				Sizes = dictionary
			}
		};
		_server.SendData(ref packet, DeliveryMethod.ReliableOrdered);
	}

	public void Timers(int pointId, Il2CppSystem.Collections.Generic.Dictionary<int, ushort> timers)
	{
		try
		{
			Native._currentTransitPointId = pointId;
			if (_countdownPointId == pointId)
			{
				HostCountdownTick();
				return;
			}
			if (_lastNativeTimers != null && _lastNativeTimerPointId == pointId && TransitStartGate.SameTimers(_lastNativeTimers, timers))
			{
				_nativeTimerRepeatsSkipped++;
				if (_nativeTimerRepeatsLogged < 3)
				{
					_nativeTimerRepeatsLogged++;
				}
				HostCountdownTick();
				return;
			}
			_lastNativeTimerPointId = pointId;
			_lastNativeTimers = timers;
			Il2CppSystem.Collections.Generic.Dictionary<int, ushort> dictionary = TransitStartGate.BuildTimers(CountdownParticipants(pointId), 0, timers);
			foreach (Il2CppSystem.Collections.Generic.KeyValuePair<int, ushort> item in dictionary)
			{
				if (!FikaBackendUtils.IsHeadless && GamePlayerOwner.MyPlayer?.RaidId == item.Key && MonoBehaviourSingleton<GameUI>.Instance != null)
				{
					DriveLocalTimerPanel(pointId, item.Value);
				}
			}
			TransitEventPacket packet = new TransitEventPacket
			{
				EventType = TransitEventPacket.ETransitEventType.GroupTimer,
				TransitEvent = new TransitGroupTimerEvent
				{
					PointId = pointId,
					Timers = dictionary
				}
			};
			_server.SendData(ref packet, DeliveryMethod.ReliableOrdered);
		}
		catch (System.Exception)
		{
		}
		HostCountdownTick();
	}

	public void InactivePointNotification(int playerId, int pointId)
	{
		if (!FikaBackendUtils.IsHeadless)
		{
			Player myPlayer = GamePlayerOwner.MyPlayer;
			if ((object)myPlayer != null && myPlayer.RaidId == playerId)
			{
				NotificationManager.DisplayWarningNotification("Transit/InactivePoint".Localized());
				Native.ShowPanel(pointId);
				return;
			}
		}
		TransitEventPacket packet = new TransitEventPacket
		{
			EventType = TransitEventPacket.ETransitEventType.Interaction,
			TransitEvent = new TransitInteractionEvent
			{
				PlayerRaidId = playerId,
				PointId = pointId,
				Type = TransitInteractionEvent.EType.InactivePoint
			}
		};
		_server.SendData(ref packet, DeliveryMethod.ReliableOrdered);
	}

	private System.Collections.Generic.List<Player> EligibleMembers()
	{
		System.Collections.Generic.List<Player> list = new System.Collections.Generic.List<Player>();
		CoopHandler coopHandler = FikaSingleton<IFikaNetworkManager>.Instance?.CoopHandler;
		System.Collections.Generic.List<FikaPlayer> list2 = coopHandler?.HumanPlayers;
		if (list2 == null)
		{
			return list;
		}
		foreach (FikaPlayer item in list2)
		{
			if (!(item == null))
			{
				IHealthController healthController = item.HealthController;
				if (healthController != null && healthController.IsAlive && !TransitDropouts.IsDropped(item) && !_transittedPlayers.Contains(item.RaidId) && !coopHandler.ExtractedPlayers.Contains(item.NetId) && (!item.IsYourPlayer || !FikaBackendUtils.IsHeadless))
				{
					list.Add(item);
				}
			}
		}
		return list;
	}

	private void RecordInteraction(Player player, int pointId)
	{
		_interactedPlayers[player.ProfileId] = pointId;
		_interactionLogged.Add(player.ProfileId + "@" + pointId);
	}

	private void ExpandTransitScopeForHost(Player player, int pointId)
	{
		if (!TransitStartGate.HostStartsForEveryone || player == null || !player.IsYourPlayer || FikaBackendUtils.IsHeadless)
		{
			return;
		}
		System.Collections.Generic.List<Player> list = EligibleMembers();
		int num = 0;
		foreach (Player item in list)
		{
			if (!(item == null))
			{
				TransitZonePresence.RecordInZone(_playersInTransitZone, item.ProfileId, pointId, "host started the transit for the whole map");
				RecordInteraction(item, pointId);
				num++;
			}
		}
		FikaGlobals.LogInfo($"[TransitDiag] host-expands-scope point={pointId} players={num} " + "=> every alive teammate now counts as standing in the point and having pressed it", "FikaHostTransitController");
	}

	private string DescribeTransitRoster(int pointId)
	{
		try
		{
			CoopHandler coopHandler = FikaSingleton<IFikaNetworkManager>.Instance?.CoopHandler;
			if (coopHandler?.HumanPlayers == null)
			{
				return "roster=absent";
			}
			StringBuilder stringBuilder = new StringBuilder();
			int num = 0;
			int num2 = 0;
			foreach (FikaPlayer humanPlayer in coopHandler.HumanPlayers)
			{
				if (!(humanPlayer == null))
				{
					num++;
					string profileId = humanPlayer.ProfileId;
					bool flag = false;
					try
					{
						flag = humanPlayer.HealthController?.IsAlive ?? false;
					}
					catch (System.Exception)
					{
					}
					bool flag2 = coopHandler.ExtractedPlayers != null && coopHandler.ExtractedPlayers.Contains(humanPlayer.NetId);
					bool flag3 = TransitDropouts.IsDropped(humanPlayer);
					bool value = _playersInTransitZone.TryGetValue(profileId, out var value2) && value2 == pointId;
					bool value3 = Native.transitPlayers != null && Native.transitPlayers.ContainsKey(profileId);
					bool flag4 = flag && !flag3 && !flag2 && !_transittedPlayers.Contains(humanPlayer.RaidId) && (!humanPlayer.IsYourPlayer || !FikaBackendUtils.IsHeadless);
					if (flag4)
					{
						num2++;
					}
					if (stringBuilder.Length > 0)
					{
						stringBuilder.Append(" | ");
					}
					StringBuilder stringBuilder2 = stringBuilder;
					StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(58, 8, stringBuilder2);
					handler.AppendFormatted(humanPlayer.NetId);
					handler.AppendLiteral(":");
					handler.AppendFormatted(profileId.Substring(0, System.Math.Min(6, profileId.Length)));
					handler.AppendLiteral("(alive=");
					handler.AppendFormatted(flag);
					handler.AppendLiteral(",extracted=");
					handler.AppendFormatted(flag2);
					handler.AppendLiteral(",dropped=");
					handler.AppendFormatted(flag3);
					handler.AppendLiteral(",inZone=");
					handler.AppendFormatted(value);
					handler.AppendLiteral(",");
					handler.AppendLiteral("registered=");
					handler.AppendFormatted(value3);
					handler.AppendLiteral(",counted=");
					handler.AppendFormatted(flag4);
					handler.AppendLiteral(")");
					stringBuilder2.Append(ref handler);
				}
			}
			return $"point={pointId} total={num} eligible={num2} [{stringBuilder}]";
		}
		catch (System.Exception ex2)
		{
			return "roster=unreadable (" + ex2.GetType().Name + ")";
		}
	}

	private bool EveryoneInteracted(Player player, int pointId)
	{
		if (!TransitStartGate.RequireAllTeammatesInteracted)
		{
			return true;
		}
		TransitPoint transitPoint = FindPoint(pointId);
		if (transitPoint?.parameters != null && !transitPoint.parameters.waitForAllParty)
		{
			FikaGlobals.LogInfo($"[TransitDiag] start-gate-skip point={pointId} pressedBy={player.ProfileId} " + "reason=waitForAllParty-false (the point itself allows a single press)", "FikaHostTransitController");
			return true;
		}
		string text = TransitStartGate.DescribeNotReady(EligibleMembers(), _playersInTransitZone, _interactedPlayers, pointId, out var ready);
		if (text == null)
		{
			return true;
		}
		NotifyTeammatesNotReady(player);
		FikaGlobals.LogInfo($"[TransitDiag] start-gate point={pointId} pressedBy={player.ProfileId} ready={ready} missing={text}", "FikaHostTransitController");
		return false;
	}

	internal void EnsureTransferStashFor(Player member, TransitPoint point, string source)
	{
		if (member == null)
		{
			return;
		}
		string profileId = member.ProfileId;
		if (string.IsNullOrEmpty(profileId))
		{
			return;
		}
		if (!(point == null))
		{
			TransitDestination.Resolve(point, out var _);
		}
		else
		{
			_ = string.Empty;
		}
		try
		{
			TransferItemsController transferItemsController = Native.TransferItemsController;
			if (transferItemsController == null)
			{
				return;
			}
			bool flag = false;
			int num = 0;
			int num2 = 0;
			try
			{
				Il2CppSystem.Collections.Generic.List<Stash> transferContainers = transferItemsController._transferContainers;
				if (transferContainers != null)
				{
					_ = transferContainers.Count;
					for (int i = 0; i < transferContainers.Count; i++)
					{
						Stash stash = transferContainers[i];
						if (!(stash == null) && !(stash.Id != profileId))
						{
							flag = true;
							EFT.InventoryLogic.Grid grid = stash.Grid;
							if (grid != null)
							{
								num = grid.GridWidth;
								num2 = grid.GridHeight;
							}
							break;
						}
					}
				}
			}
			catch (System.Exception)
			{
			}
			if (flag && num > 0 && num2 > 0)
			{
				return;
			}
			Player player = Singleton<GameWorld>.Instance?.GetAlivePlayerByProfileID(profileId);
			if (player == null)
			{
				return;
			}
			transferItemsController.InitPlayerStash(player);
			try
			{
				Il2CppSystem.Collections.Generic.List<Stash> transferContainers2 = transferItemsController._transferContainers;
				if (transferContainers2 != null)
				{
					for (int j = 0; j < transferContainers2.Count; j++)
					{
						Stash stash2 = transferContainers2[j];
						if (!(stash2 == null) && !(stash2.Id != profileId))
						{
							EFT.InventoryLogic.Grid grid2 = stash2.Grid;
							if (grid2 != null)
							{
								_ = grid2.GridWidth;
								_ = grid2.GridHeight;
							}
							break;
						}
					}
				}
			}
			catch (System.Exception)
			{
			}
			try
			{
				FikaSingleton<FikaServer>.Instance.SendStashes();
			}
			catch (System.Exception)
			{
			}
		}
		catch (System.Exception)
		{
		}
	}

	private void NotifyTeammatesNotReady(Player player)
	{
		try
		{
			if (player.IsYourPlayer)
			{
				NotificationManager.DisplayWarningNotification(TransitMessagesEvent.EType.NonAllTeammates.ToString());
				return;
			}
			Il2CppSystem.Collections.Generic.Dictionary<int, TransitMessagesEvent.EType> dictionary = new Il2CppSystem.Collections.Generic.Dictionary<int, TransitMessagesEvent.EType>();
			dictionary.Add(player.RaidId, TransitMessagesEvent.EType.NonAllTeammates);
			TransitEventPacket packet = new TransitEventPacket
			{
				EventType = TransitEventPacket.ETransitEventType.Messages,
				TransitEvent = new TransitMessagesEvent
				{
					Messages = dictionary
				}
			};
			_server.SendData(ref packet, DeliveryMethod.ReliableOrdered);
		}
		catch (System.Exception)
		{
		}
	}

	private string DescribeParticipants(int pointId)
	{
		StringBuilder stringBuilder = new StringBuilder();
		foreach (Player item in CollectZonePlayers(pointId))
		{
			if (!(item == null))
			{
				if (stringBuilder.Length > 0)
				{
					stringBuilder.Append(' ');
				}
				stringBuilder.Append(item.ProfileId).Append('/').Append(item.RaidId);
			}
		}
		if (stringBuilder.Length != 0)
		{
			return stringBuilder.ToString();
		}
		return "none";
	}

	private string DescribeNativeRegistry()
	{
		try
		{
			StringBuilder stringBuilder = new StringBuilder();
			foreach (Il2CppSystem.Collections.Generic.KeyValuePair<string, int> transitPlayer in Native.transitPlayers)
			{
				if (stringBuilder.Length > 0)
				{
					stringBuilder.Append(' ');
				}
				stringBuilder.Append(transitPlayer.Key).Append('=').Append(transitPlayer.Value);
			}
			return (stringBuilder.Length == 0) ? "empty" : stringBuilder.ToString();
		}
		catch (System.Exception ex)
		{
			return "error:" + ex.GetType().Name;
		}
	}

	private bool AllParticipantsRegistered(int pointId, out int expected, out int actual)
	{
		expected = 0;
		actual = 0;
		try
		{
			foreach (Player item in EligibleMembers())
			{
				if (!(item == null) && _playersInTransitZone.TryGetValue(item.ProfileId, out var value) && value == pointId)
				{
					expected++;
					if (Native.transitPlayers != null && Native.transitPlayers.ContainsKey(item.ProfileId))
					{
						actual++;
					}
				}
			}
		}
		catch (System.Exception ex)
		{
			FikaGlobals.LogWarning("[TransitDiag] transit-abort-check failed: " + ex.GetType().Name + ": " + ex.Message, "FikaHostTransitController");
			return false;
		}
		if (expected > 0)
		{
			return actual >= expected;
		}
		return false;
	}

	private int RetryMissingParticipants(TransitPoint point, int pointId, EDateTime time)
	{
		int num = 0;
		try
		{
			foreach (Player item in EligibleMembers())
			{
				if (!(item == null) && _playersInTransitZone.TryGetValue(item.ProfileId, out var value) && value == pointId && (!(Native.transitPlayers != null) || !Native.transitPlayers.ContainsKey(item.ProfileId)))
				{
					num++;
					RegisterTransitParticipant(item, point, null, time);
				}
			}
		}
		catch (System.Exception ex)
		{
			FikaGlobals.LogWarning("[TransitDiag] transit-retry failed: " + ex.GetType().Name + ": " + ex.Message, "FikaHostTransitController");
		}
		return num;
	}

	private bool RegisterTransitParticipants(TransitPoint point, Player interacting, string keyId, EDateTime time)
	{
		int id = point.parameters.id;
		System.Collections.Generic.List<Player> list = EligibleMembers();
		int num = 0;
		int num2 = 0;
		foreach (Player item in list)
		{
			if (!(item == null) && (!item.IsYourPlayer || !FikaBackendUtils.IsHeadless) && _playersInTransitZone.TryGetValue(item.ProfileId, out var value) && value == id)
			{
				num++;
				string preferredKeyId = ((item.ProfileId == interacting.ProfileId) ? keyId : null);
				if (RegisterTransitParticipant(item, point, preferredKeyId, time))
				{
					num2++;
				}
			}
		}
		if (num2 == 0)
		{
			return false;
		}
		TransitCoLocatedExits.Suppress(point, $"the point registered {num2} player(s)");
		return true;
	}

	private bool RegisterTransitParticipant(Player member, TransitPoint point, string preferredKeyId, EDateTime time)
	{
		int id = point.parameters.id;
		string profileId = member.ProfileId;
		if (Native.transitPlayers.ContainsKey(profileId))
		{
			return false;
		}
		string keyId = preferredKeyId;
		try
		{
			if (string.IsNullOrEmpty(keyId))
			{
				Native.TryGetAccessToLocation(member, id, out keyId);
			}
		}
		catch (System.Exception)
		{
			keyId = null;
		}
		try
		{
			Native.profileTime[profileId] = time;
			Native.transitPlayers[profileId] = member.RaidId;
			Native.profileKeys[profileId] = keyId;
			point.GroupEnter(member);
			ExfiltrationController.Instance.BannedPlayers.Add(member.RaidId);
			ExfiltrationController.Instance.CancelExtractionForPlayer(member);
			if (member.IsYourPlayer)
			{
				Native.HideTransitInteractionNotification();
				ExfiltrationController.Instance.DisableExitsInteraction();
			}
			else
			{
				SendTransitInteraction(member.RaidId, id, TransitInteractionEvent.EType.Confirm);
			}
		}
		catch (System.Exception)
		{
			ReleaseTransitBanFor(member.RaidId, profileId, "the registration threw; this player does not take part");
			return false;
		}
		return true;
	}

	private void SendTransitInteraction(int playerRaidId, int pointId, TransitInteractionEvent.EType type)
	{
		TransitEventPacket packet = new TransitEventPacket
		{
			EventType = TransitEventPacket.ETransitEventType.Interaction,
			TransitEvent = new TransitInteractionEvent
			{
				PlayerRaidId = playerRaidId,
				PointId = pointId,
				Type = type
			}
		};
		_server.SendData(ref packet, DeliveryMethod.ReliableOrdered);
	}

	private void BeginCountdown(TransitPoint point)
	{
		int num = TransitStartGate.CountdownSeconds(point);
		FikaGlobals.LogWarning($"[TransitDiag] host countdown start point={point.parameters.id} seconds={num}", "BeginCountdown");
		_countdownPointId = point.parameters.id;
		_countdownSeconds = num;
		_countdownEndsAt = Time.unscaledTime + (float)num;
		_countdownPaused = false;
		_countdownPausedRemaining = 0;
		_lastBroadcastSecond = -1;
		_recheckLoggedSignature = null;
		_recheckCount = 0;
		_panelSurfacePointId = -1;
		_panelSurfaceSeconds = -1f;
		_transferGraceEndsAt = -1f;
		BroadcastCountdown(force: true);
	}

	internal void HostCountdownTick()
	{
		try
		{
			if (_countdownPointId >= 0)
			{
				if (!_countdownPaused)
				{
					int num = System.Math.Max(0, (int)System.Math.Ceiling(_countdownEndsAt - Time.unscaledTime));
					if (num != _lastBroadcastSecond)
					{
						_lastBroadcastSecond = num;
						BroadcastCountdown(force: false);
					}
					if (num <= 0)
					{
						FinishCountdown();
					}
				}
			}
			else
			{
				CheckTransferGrace();
			}
		}
		catch (System.Exception)
		{
			AbortCountdown("the countdown tick threw");
		}
	}

	private System.Collections.Generic.List<Player> CountdownParticipants(int pointId)
	{
		System.Collections.Generic.List<Player> list = new System.Collections.Generic.List<Player>();
		try
		{
			foreach (Il2CppSystem.Collections.Generic.KeyValuePair<string, int> transitPlayer in Native.transitPlayers)
			{
				Player player = FindHumanPlayer(transitPlayer.Key);
				if (!(player == null) && (transitPlayer.Value == player.RaidId || transitPlayer.Value == pointId))
				{
					list.Add(player);
				}
			}
		}
		catch (System.Exception)
		{
		}
		return list;
	}

	private void BroadcastCountdownPaused(int pointId, int remaining)
	{
		try
		{
			TransitEventPacket packet = new TransitEventPacket
			{
				EventType = TransitEventPacket.ETransitEventType.GroupTimer,
				TransitEvent = new TransitGroupTimerEvent
				{
					PointId = pointId,
					Timers = new Il2CppSystem.Collections.Generic.Dictionary<int, ushort>()
				}
			};
			_server.SendData(ref packet, DeliveryMethod.ReliableOrdered);
		}
		catch (System.Exception)
		{
		}
	}

	private void SendAnswerEvent(Player player, int pointId, TransitInteractionEvent.EType type, string reason)
	{
		if (player == null || player.IsYourPlayer)
		{
			return;
		}
		if (type == TransitInteractionEvent.EType.CheckAccess)
		{
			string key = "answer:" + player.ProfileId + "@" + pointId;
			int num = (_pressNudges.TryGetValue(key, out var value) ? value : 0);
			if (num >= 4)
			{
				return;
			}
			float num2 = (_pressNudgedAt.TryGetValue(key, out var value2) ? value2 : float.MinValue);
			if (Time.unscaledTime - num2 < 5f)
			{
				return;
			}
			_pressNudgedAt[key] = Time.unscaledTime;
			_pressNudges[key] = num + 1;
		}
		string value3 = "no";
		try
		{
			SendTransitInteraction(player.RaidId, pointId, type);
			value3 = "yes";
		}
		catch (System.Exception)
		{
		}
		try
		{
			string item = player.ProfileId + "@" + pointId + "#" + type.ToString() + ":" + reason;
			if (_answerLogged.Add(item))
			{
				FikaGlobals.LogInfo($"[TransitDiag] host answer={type} point={pointId} profile={player.ProfileId} raidId={player.RaidId} reason={reason} sent={value3} pointState={SafePointEnabled(pointId)} zone={SafeZoneOf(player.ProfileId)} registered={SafeRegistered(player.ProfileId)}", "FikaHostTransitController");
			}
		}
		catch (System.Exception)
		{
		}
	}

	private static string DescribeEntryRequirements(TransitPoint point, Player player)
	{
		try
		{
			if (point == null)
			{
				return "reqs=no-point";
			}
			StringBuilder stringBuilder = new StringBuilder("reqs=");
			Il2CppSystem.Collections.Generic.List<TransitRequirement> requirements = point.Requirements;
			int num = ((!(requirements == null)) ? requirements.Count : 0);
			stringBuilder.Append(num);
			for (int i = 0; i < num && i < 8; i++)
			{
				TransitRequirement transitRequirement = requirements[i];
				if (transitRequirement == null)
				{
					stringBuilder.Append(",[null]");
					continue;
				}
				string value = "?";
				try
				{
					Il2CppSystem.Type il2CppType = transitRequirement.GetIl2CppType();
					if (il2CppType != null && !string.IsNullOrEmpty(il2CppType.Name))
					{
						value = il2CppType.Name;
					}
				}
				catch (System.Exception)
				{
				}
				string value2 = "?";
				try
				{
					value2 = (transitRequirement.Met(player) ? "y" : "n");
				}
				catch (System.Exception)
				{
				}
				string text = string.Empty;
				try
				{
					string localizedTip = transitRequirement.GetLocalizedTip();
					if (!string.IsNullOrEmpty(localizedTip))
					{
						text = ((localizedTip.Length > 40) ? localizedTip.Substring(0, 40) : localizedTip);
					}
				}
				catch (System.Exception)
				{
				}
				stringBuilder.Append(",[").Append(value).Append(" met=")
					.Append(value2);
				if (text.Length > 0)
				{
					stringBuilder.Append(" tip=").Append(text);
				}
				stringBuilder.Append(']');
			}
			if (num > 8)
			{
				stringBuilder.Append(",+").Append(num - 8);
			}
			try
			{
				LocationSettings.Location.TransitParameters parameters = point.parameters;
				if (parameters != null)
				{
					stringBuilder.Append(" time=").Append(parameters.time);
					stringBuilder.Append(" hideIfNoKey=").Append(parameters.hideIfNoKey ? "y" : "n");
					stringBuilder.Append(" waitAll=").Append(parameters.waitForAllParty ? "y" : "n");
					stringBuilder.Append(" maxGroup=").Append(parameters.maxGroupSize);
				}
			}
			catch (System.Exception)
			{
			}
			return stringBuilder.ToString();
		}
		catch (System.Exception ex5)
		{
			return "reqs=describe-failed:" + ex5.GetType().Name;
		}
	}

	private string SafePointEnabled(int pointId)
	{
		try
		{
			if (!Native.pointsById.TryGetValue(pointId, out var value) || value == null)
			{
				return "missing";
			}
			string value2 = (value.Enabled ? "yes" : "no");
			string value3 = (value.IsActive ? "yes" : "no");
			string value4;
			try
			{
				value4 = (value.parameters.active ? "yes" : "no");
			}
			catch (System.Exception)
			{
				value4 = "?";
			}
			return $"enabled={value2},isActive={value3},configured={value4}";
		}
		catch (System.Exception)
		{
			return "?";
		}
	}

	private string SafeZoneOf(string profileId)
	{
		try
		{
			int value;
			return _playersInTransitZone.TryGetValue(profileId, out value) ? value.ToString() : "-";
		}
		catch (System.Exception)
		{
			return "?";
		}
	}

	private string SafeRegistered(string profileId)
	{
		try
		{
			return Native.transitPlayers.ContainsKey(profileId) ? "yes" : "no";
		}
		catch (System.Exception)
		{
			return "?";
		}
	}

	private void BroadcastCountdown(bool force)
	{
		int countdownPointId = _countdownPointId;
		if (countdownPointId < 0)
		{
			return;
		}
		int num = System.Math.Max(0, (int)System.Math.Ceiling(_countdownEndsAt - Time.unscaledTime));
		if (force)
		{
			_lastBroadcastSecond = num;
		}
		try
		{
			Il2CppSystem.Collections.Generic.Dictionary<int, ushort> timers = TransitStartGate.BuildTimers(CountdownParticipants(countdownPointId), num, null);
			DriveLocalTimerPanel(countdownPointId, num);
			TransitEventPacket packet = new TransitEventPacket
			{
				EventType = TransitEventPacket.ETransitEventType.GroupTimer,
				TransitEvent = new TransitGroupTimerEvent
				{
					PointId = countdownPointId,
					Timers = timers
				}
			};
			_server.SendData(ref packet, DeliveryMethod.ReliableOrdered);
		}
		catch (System.Exception)
		{
		}
	}

	private string DriveLocalTimerPanel(int pointId, int seconds)
	{
		try
		{
			if (FikaBackendUtils.IsHeadless)
			{
				return "headless";
			}
			if (GamePlayerOwner.MyPlayer == null || MonoBehaviourSingleton<GameUI>.Instance == null)
			{
				return "no GameUI";
			}
			LocationTransitTimerPanel locationTransitTimerPanel = MonoBehaviourSingleton<GameUI>.Instance.LocationTransitTimerPanel;
			if ((UnityEngine.Object)(object)locationTransitTimerPanel == null)
			{
				return "no timer panel";
			}
			bool flag = ((Component)(object)locationTransitTimerPanel).gameObject != null && ((Component)(object)locationTransitTimerPanel).gameObject.activeInHierarchy;
			float num = TransitStartGate.SurfacedSecondsLeft(pointId, _panelSurfacePointId, _panelSurfaceSeconds, _panelSurfaceStartedAt);
			if (((num >= 0f) & flag) && (float)seconds <= _panelSurfaceSeconds + 0.5f && System.Math.Abs((float)seconds - num) <= 2f)
			{
				return $"self-walking (at {num:0.0}s, not started again)";
			}
			if (num >= 0f)
			{
				_panelSurfaceRestarts++;
			}
			if (!flag && Time.unscaledTime - _panelSurfaceReshowAt >= 1f)
			{
				_panelSurfaceReshowAt = Time.unscaledTime;
				Native.ShowPanel(pointId);
				flag = ((Component)(object)locationTransitTimerPanel).gameObject != null && ((Component)(object)locationTransitTimerPanel).gameObject.activeInHierarchy;
			}
			locationTransitTimerPanel.Display();
			if (!FikaUiPanels.CanDrive((Component)(object)locationTransitTimerPanel, "FikaHostTransitController.CountdownTick.Show"))
			{
				return flag ? "on screen but not drivable" : "the panel is off and was not drivable";
			}
			locationTransitTimerPanel.Show(seconds);
			_panelSurfacePointId = pointId;
			_panelSurfaceSeconds = seconds;
			_panelSurfaceStartedAt = Time.unscaledTime;
			_panelSurfaceReshowAt = Time.unscaledTime;
			return $"started once with {seconds}s (the panel walks it down itself)";
		}
		catch (System.Exception ex)
		{
			return "error:" + ex.GetType().Name;
		}
	}

	private void FinishCountdown()
	{
		int countdownPointId = _countdownPointId;
		_countdownPointId = -1;
		_countdownPaused = false;
		_countdownPausedRemaining = 0;
		_lastBroadcastSecond = -1;
		_panelSurfacePointId = -1;
		_panelSurfaceSeconds = -1f;
		_pendingTransferPointId = countdownPointId;
		_transferGraceEndsAt = Time.unscaledTime + 8f;
		_transferFailures.Clear();
	}

	private void AbortCountdown(string reason)
	{
		int countdownPointId = _countdownPointId;
		_countdownPointId = -1;
		_countdownPaused = false;
		_countdownPausedRemaining = 0;
		_lastBroadcastSecond = -1;
		_panelSurfacePointId = -1;
		_panelSurfaceSeconds = -1f;
		_transferGraceEndsAt = -1f;
		_pendingTransferPointId = -1;
		_recheckLoggedSignature = null;
		ReleaseParticipantsOfCancelledCountdown(countdownPointId, "countdown aborted: " + reason);
		CloseLocalTimerPanel("the countdown of point " + countdownPointId + " was aborted: " + reason);
		TransitCoLocatedExits.Release("the countdown of point " + countdownPointId + " was aborted: " + reason);
		if (!(ExfiltrationController.Instance == null))
		{
			_ = ExfiltrationController.Instance.BannedPlayers.Count;
		}
	}

	private System.Collections.Generic.List<(string ProfileId, int RaidId)> RegisteredParticipants(int pointId)
	{
		System.Collections.Generic.List<(string, int)> list = new System.Collections.Generic.List<(string, int)>();
		try
		{
			if (Native.transitPlayers == null)
			{
				return list;
			}
			foreach (Il2CppSystem.Collections.Generic.KeyValuePair<string, int> transitPlayer in Native.transitPlayers)
			{
				Player player = FindHumanPlayer(transitPlayer.Key);
				if (transitPlayer.Value == pointId || !(player != null) || transitPlayer.Value == player.RaidId)
				{
					list.Add((transitPlayer.Key, (player == null) ? (-1) : player.RaidId));
				}
			}
		}
		catch (System.Exception)
		{
		}
		return list;
	}

	private bool IsExtractedFromThisRaid(Player member)
	{
		try
		{
			CoopHandler coopHandler = FikaSingleton<IFikaNetworkManager>.Instance?.CoopHandler;
			int result;
			if (member != null && coopHandler != null)
			{
				FikaPlayer fikaPlayer = member.TryCast<FikaPlayer>();
				if ((object)fikaPlayer != null)
				{
					result = (coopHandler.ExtractedPlayers.Contains(fikaPlayer.NetId) ? 1 : 0);
					goto IL_0042;
				}
			}
			result = 0;
			goto IL_0042;
			IL_0042:
			return (byte)result != 0;
		}
		catch (System.Exception)
		{
			return false;
		}
	}

	private bool DropCountdownParticipant(int pointId, string profileId, bool releaseBan, string reason)
	{
		TransitPoint transitPoint = FindPoint(pointId);
		Player player = FindHumanPlayer(profileId);
		int num = ((player == null) ? (-1) : player.RaidId);
		bool flag = false;
		try
		{
			if (Native.transitPlayers != null)
			{
				if (Native.transitPlayers.TryGetValue(profileId, out var value))
				{
					num = value;
				}
				flag = Native.transitPlayers.Remove(profileId);
			}
		}
		catch (System.Exception)
		{
		}
		_interactedPlayers.Remove(profileId);
		bool flag2 = false;
		if (player != null && transitPoint != null)
		{
			try
			{
				transitPoint.GroupExit(player);
				transitPoint._confirmedPlayers.Remove(profileId);
				flag2 = true;
			}
			catch (System.Exception)
			{
			}
		}
		if (releaseBan && num >= 0 && !_transittedPlayers.Contains(num))
		{
			ReleaseTransitBanFor(num, profileId, reason);
		}
		return flag | flag2;
	}

	private void DropDeadParticipant(Player player, string reason)
	{
		int countdownPointId = _countdownPointId;
		if (countdownPointId < 0 || player == null)
		{
			return;
		}
		bool flag = false;
		try
		{
			flag = Native.transitPlayers != null && Native.transitPlayers.TryGetValue(player.ProfileId, out var value) && (value == countdownPointId || value == player.RaidId);
		}
		catch (System.Exception)
		{
		}
		if (flag)
		{
			if (TransitCountdownGuard.AbortWhenSomeoneDies)
			{
				CancelCountdown("a registered teammate died", " player=" + player.ProfileId + " (" + reason + ") " + DescribePlayerPlacement(countdownPointId, player));
			}
			else
			{
				DropCountdownParticipant(countdownPointId, player.ProfileId, releaseBan: true, reason + "; the countdown continues for the others");
			}
		}
	}

	private void CancelCountdown(string reason, string detail)
	{
		int countdownPointId = _countdownPointId;
		if (countdownPointId >= 0)
		{
			_countdownPointId = -1;
			_countdownPaused = false;
			_countdownPausedRemaining = 0;
			_lastBroadcastSecond = -1;
			_panelSurfacePointId = -1;
			_panelSurfaceSeconds = -1f;
			_transferGraceEndsAt = -1f;
			_pendingTransferPointId = -1;
			_recheckLoggedSignature = null;
			ReleaseParticipantsOfCancelledCountdown(countdownPointId, "countdown cancelled: " + reason);
			CloseLocalTimerPanel("the countdown of point " + countdownPointId + " was cancelled: " + reason);
			TransitCoLocatedExits.Release("the countdown of point " + countdownPointId + " was cancelled: " + reason);
			if (!(ExfiltrationController.Instance == null))
			{
				_ = ExfiltrationController.Instance.BannedPlayers.Count;
			}
		}
	}

	private string ReleaseParticipantsOfCancelledCountdown(int pointId, string reason)
	{
		TransitPoint transitPoint = FindPoint(pointId);
		int num = 0;
		int num2 = 0;
		int num3 = 0;
		int num4 = 0;
		StringBuilder stringBuilder = new StringBuilder();
		foreach (var item3 in RegisteredParticipants(pointId))
		{
			string item = item3.ProfileId;
			int item2 = item3.RaidId;
			Player player = FindHumanPlayer(item);
			if (player != null && transitPoint != null)
			{
				try
				{
					transitPoint.GroupExit(player);
					transitPoint._confirmedPlayers.Remove(item);
					num2++;
				}
				catch (System.Exception ex)
				{
					if (stringBuilder.Length > 0)
					{
						stringBuilder.Append(';');
					}
					stringBuilder.Append(item).Append(":GroupExit=").Append(ex.GetType().Name);
				}
			}
			try
			{
				Native.transitPlayers.Remove(item);
			}
			catch (System.Exception)
			{
			}
			_interactedPlayers.Remove(item);
			if (player != null && player.IsYourPlayer)
			{
				try
				{
					Native.Cancel(player);
					Native.HideTransitInteractionNotification();
					num4++;
				}
				catch (System.Exception ex3)
				{
					if (stringBuilder.Length > 0)
					{
						stringBuilder.Append(';');
					}
					stringBuilder.Append(item).Append(":Cancel=").Append(ex3.GetType().Name);
				}
			}
			else if (player != null)
			{
				SendTransitInteraction(player.RaidId, pointId, TransitInteractionEvent.EType.Hide);
				NotifyTransitCancelled(player);
				num3++;
			}
			if (!_transittedPlayers.Contains(item2))
			{
				ReleaseTransitBanFor(item2, item, reason);
			}
			num++;
		}
		return $"participants={num} nativeGroupsExited={num2} remoteClientsTold={num3} localInteractionsCancelled={num4} failed=[{stringBuilder}]";
	}

	private void NotifyTransitCancelled(Player player)
	{
		try
		{
			Il2CppSystem.Collections.Generic.Dictionary<int, TransitMessagesEvent.EType> dictionary = new Il2CppSystem.Collections.Generic.Dictionary<int, TransitMessagesEvent.EType>();
			dictionary.Add(player.RaidId, TransitMessagesEvent.EType.NonAllTeammates);
			TransitEventPacket packet = new TransitEventPacket
			{
				EventType = TransitEventPacket.ETransitEventType.Messages,
				TransitEvent = new TransitMessagesEvent
				{
					Messages = dictionary
				}
			};
			_server.SendData(ref packet, DeliveryMethod.ReliableOrdered);
		}
		catch (System.Exception)
		{
		}
	}

	private string CloseLocalTimerPanel(string reason)
	{
		try
		{
			if (FikaBackendUtils.IsHeadless)
			{
				return "headless";
			}
			GameUI instance = MonoBehaviourSingleton<GameUI>.Instance;
			LocationTransitTimerPanel locationTransitTimerPanel = ((instance == null) ? null : instance.LocationTransitTimerPanel);
			if ((UnityEngine.Object)(object)locationTransitTimerPanel == null)
			{
				return "no timer panel";
			}
			if (((Component)(object)locationTransitTimerPanel).gameObject == null || !((Component)(object)locationTransitTimerPanel).gameObject.activeInHierarchy)
			{
				return "already off";
			}
			locationTransitTimerPanel.Close();
			return "closed (" + reason + ")";
		}
		catch (System.Exception ex)
		{
			return "error:" + ex.GetType().Name;
		}
	}

	private void CheckTransferGrace()
	{
		if (_transferGraceEndsAt < 0f || Time.unscaledTime < _transferGraceEndsAt)
		{
			return;
		}
		_transferGraceEndsAt = -1f;
		int pendingTransferPointId = _pendingTransferPointId;
		_pendingTransferPointId = -1;
		Player myPlayer = GamePlayerOwner.MyPlayer;
		if (myPlayer != null && _transittedPlayers.Contains(myPlayer.RaidId))
		{
			_transferFailures.Clear();
			return;
		}
		int value = ((pendingTransferPointId >= 0) ? IssueTransferForClients(pendingTransferPointId, "no native transfer after the countdown ended") : 0);
		FikaGlobals.LogWarning($"[TransitDiag] host grace point={pendingTransferPointId} issued={value} keys={((_lastTransitKeys == null) ? "null" : _lastTransitKeys.Count.ToString())} hashEmpty={string.IsNullOrEmpty(_lastTransitHash)}", "CheckTransferGrace");
		if (_transferFailures.Count != 0)
		{
			string.Join(";", _transferFailures);
		}
		if (!(myPlayer == null))
		{
			Native.transitPlayers.Remove(myPlayer.ProfileId);
			ReleaseTransitBanFor(myPlayer.RaidId, myPlayer.ProfileId, "no native transfer after the countdown ended");
		}
	}

	private int IssueTransferForClients(int pointId, string source)
	{
		TransitPoint transitPoint = FindPoint(pointId);
		if (transitPoint == null)
		{
			return 0;
		}
		_transferFailures.Clear();
		int num = 0;
		int num2 = 0;
		foreach (Player item in EligibleMembers())
		{
			if (item == null || item.IsYourPlayer)
			{
				continue;
			}
			num2++;
			if (!Native.transitPlayers.TryGetValue(item.ProfileId, out var value) || (value != pointId && value != item.RaidId))
			{
				if (!_interactedPlayers.TryGetValue(item.ProfileId, out var value2) || value2 != pointId || !RegisterTransitParticipant(item, transitPoint, null, EDateTime.CURR))
				{
					_transferFailures.Add($"{item.ProfileId}=not registered for point {pointId} (registry={DescribeNativeRegistry()})");
					continue;
				}
				FikaGlobals.LogInfo($"[TransitDiag] grace re-registered profile={item.ProfileId} point={pointId} (press on record, native entry was gone)", "FikaHostTransitController");
			}
			if (IssueClientTransfer(item, transitPoint, source))
			{
				num++;
			}
			else
			{
				_transferFailures.Add(item.ProfileId + "=not sent, see the line above");
			}
		}
		if (num < num2)
		{
			string value3 = ((_transferFailures.Count == 0) ? "none" : string.Join(";", _transferFailures));
			FikaGlobals.LogWarning($"[TransitDiag] transfer-skip point={pointId} issued={num} eligible={num2} reasons={value3}", "FikaHostTransitController");
		}
		return num;
	}

	private bool IssueClientTransfer(Player member, TransitPoint point, string source)
	{
		if (!_transferIssued.Add(member.RaidId))
		{
			return false;
		}
		try
		{
			if (!EnsureSummonedTransit(member.ProfileId))
			{
				_transferFailures.Add(member.ProfileId + "=no transit history for this profile");
				_transferIssued.Remove(member.RaidId);
				return false;
			}
			LocationTransit locationTransit = BuildDestination(member, point, _lastTransitHash, _lastTransitKeys, (_lastTransitPlayersCount > 0) ? _lastTransitPlayersCount : CountRegisteredParticipants(point.parameters.id));
			Native.alreadyTransits[member.ProfileId] = locationTransit;
			_transittedPlayers.Add(member.RaidId);
			TransitEventPacket packet = new TransitEventPacket
			{
				EventType = TransitEventPacket.ETransitEventType.Extract,
				PlayerId = member.RaidId,
				TransitId = point.parameters.id,
				Destination = locationTransit
			};
			_server.SendData(ref packet, DeliveryMethod.ReliableOrdered);
			return true;
		}
		catch (System.Exception ex)
		{
			_transferIssued.Remove(member.RaidId);
			_transferFailures.Add($"{member.ProfileId}={ex.GetType().Name}: {ex.Message}");
			return false;
		}
	}

	private int CountRegisteredParticipants(int pointId)
	{
		int num = 0;
		try
		{
			foreach (Il2CppSystem.Collections.Generic.KeyValuePair<string, int> transitPlayer in Native.transitPlayers)
			{
				Player player = FindHumanPlayer(transitPlayer.Key);
				if (transitPlayer.Value == pointId || (player != null && transitPlayer.Value == player.RaidId))
				{
					num++;
				}
			}
		}
		catch (System.Exception)
		{
			return 1;
		}
		if (num <= 0)
		{
			return 1;
		}
		return num;
	}

	private bool EnsureSummonedTransit(string profileId)
	{
		try
		{
			if (Native.summonedTransits.ContainsKey(profileId))
			{
				return true;
			}
			if (_localRaidSettings == null)
			{
				return false;
			}
			Native.summonedTransits[profileId] = new Transit(_localRaidSettings.transition.transitionRaidId, _localRaidSettings.transition.transitionCount, FikaTransitHistory.AppendLocation(_localRaidSettings), IsEvent);
			return true;
		}
		catch (System.Exception)
		{
			return false;
		}
	}

	private LocationTransit BuildDestination(Player player, TransitPoint point, string hash, Il2CppSystem.Collections.Generic.Dictionary<string, ProfileKey> keys, int playersCount)
	{
		Il2CppSystem.Collections.Generic.Dictionary<string, ProfileKey> dictionary = new Il2CppSystem.Collections.Generic.Dictionary<string, ProfileKey>();
		if (keys != null)
		{
			foreach (Il2CppSystem.Collections.Generic.KeyValuePair<string, ProfileKey> key in keys)
			{
				if (!dictionary.ContainsKey(key.Key))
				{
					dictionary.Add(key.Key, key.Value);
				}
			}
		}
		dictionary.ContainsKey(player.ProfileId);
		string location = TransitDestination.Resolve(point, out var source);
		_ = source != "parameters.location";
		Transit value;
		EDateTime value2;
		return new LocationTransit
		{
			hash = (hash ?? string.Empty),
			playersCount = playersCount,
			ip = string.Empty,
			location = location,
			profiles = dictionary,
			transitionRaidId = (Native.summonedTransits.TryGetValue(player.ProfileId, out value) ? value.raidId : (_localRaidSettings?.transition.transitionRaidId ?? string.Empty)),
			raidMode = ERaidMode.Local,
			side = ((player.Side == EPlayerSide.Savage) ? ESideType.Savage : ESideType.Pmc),
			dayTime = (Native.profileTime.TryGetValue(player.ProfileId, out value2) ? value2 : Native._localRaidSettings.timeVariant)
		};
	}

	public void InteractWithTransit(Player player, InteractWithTransitPacket packet)
	{
		if (player == null || packet == null || !packet.hasInteraction)
		{
			return;
		}
		IHealthController healthController = player.HealthController;
		if (healthController == null || !healthController.IsAlive || !Native.pointsById.TryGetValue(packet.pointId, out var value))
		{
			return;
		}
		if (!value.Enabled)
		{
			if (!(value.parameters != null) || !value.parameters.active)
			{
				SendAnswerEvent(player, packet.pointId, TransitInteractionEvent.EType.InactivePoint, "point-disabled-by-config");
				return;
			}
			FikaGlobals.LogInfo($"[TransitDiag] point-disabled-but-session-driven point={packet.pointId} profile={player.ProfileId} nativeEnabled=false configured=true action=accept", "FikaHostTransitController");
		}
		if (!_playersInTransitZone.TryGetValue(player.ProfileId, out var value2) || value2 != packet.pointId)
		{
			TransitZonePresence.RecordInZone(_playersInTransitZone, player.ProfileId, packet.pointId, "interact request at the point");
		}
		ExpandTransitScopeForHost(player, packet.pointId);
		FikaGlobals.LogInfo("[TransitDiag] transit-roster " + DescribeTransitRoster(packet.pointId), "FikaHostTransitController");
		if (Native.transitPlayers.ContainsKey(player.ProfileId))
		{
			RecordInteraction(player, packet.pointId);
			if (CheckForPlayers(player, packet.pointId) && EveryoneInteracted(player, packet.pointId) && (player.IsYourPlayer || FikaBackendUtils.IsHeadless))
			{
				BeginCountdown(value);
			}
			return;
		}
		if (!Native.TryGetAccessToLocation(player, packet.pointId, out var keyId))
		{
			SendAnswerEvent(player, packet.pointId, TransitInteractionEvent.EType.CheckAccess, "access-not-granted");
			return;
		}
		if (!ClientTransitController.HasMetEntryRequirements(value, player))
		{
			try
			{
				FikaGlobals.LogInfo($"[TransitDiag] entry-requirements point={packet.pointId} profile={player.ProfileId} raidId={player.RaidId} {DescribeEntryRequirements(value, player)}", "FikaHostTransitController");
			}
			catch (System.Exception)
			{
			}
			SendAnswerEvent(player, packet.pointId, TransitInteractionEvent.EType.InactivePoint, "entry-requirements-not-met");
			return;
		}
		Native.HasMetCompletedQuestRequirement(value, player);
		if (_countdownPointId == packet.pointId)
		{
			return;
		}
		RecordInteraction(player, packet.pointId);
		if (!CheckForPlayers(player, packet.pointId) || !EveryoneInteracted(player, packet.pointId) || !RegisterTransitParticipants(value, player, keyId, packet.time))
		{
			return;
		}
		if (!AllParticipantsRegistered(packet.pointId, out var expected, out var actual))
		{
			int value3 = RetryMissingParticipants(value, packet.pointId, packet.time);
			if (!AllParticipantsRegistered(packet.pointId, out expected, out actual))
			{
				string value4 = ReleaseParticipantsOfCancelledCountdown(packet.pointId, "not every teammate could be registered");
				FikaGlobals.LogWarning($"[TransitDiag] transit-abort point={packet.pointId} registered={actual}/{expected} retried={value3} released={value4} => the transit is cancelled and everybody stays in this raid", "FikaHostTransitController");
				return;
			}
			FikaGlobals.LogInfo($"[TransitDiag] transit-retry-ok point={packet.pointId} registered={actual}/{expected} retried={value3} => the missing teammate(s) were registered on the second pass", "FikaHostTransitController");
		}
		if (player.IsYourPlayer || FikaBackendUtils.IsHeadless)
		{
			BeginCountdown(value);
		}
	}

	private bool CheckForPlayers(Player player, int pointId)
	{
		if (!_zoneCheckFirstCall)
		{
			_zoneCheckFirstCall = true;
			_zoneCheckLogged.Clear();
			_answerLogged.Clear();
			TransitZonePresence.ResetLog();
		}
		PruneStaleZoneRegistrations();
		int num = 0;
		foreach (FikaPlayer humanPlayer in FikaSingleton<IFikaNetworkManager>.Instance.CoopHandler.HumanPlayers)
		{
			if (humanPlayer.HealthController.IsAlive && !TransitDropouts.IsDropped(humanPlayer) && !_transittedPlayers.Contains(humanPlayer.RaidId) && !FikaSingleton<IFikaNetworkManager>.Instance.CoopHandler.ExtractedPlayers.Contains(humanPlayer.NetId) && (!humanPlayer.IsYourPlayer || !FikaBackendUtils.IsHeadless))
			{
				num++;
			}
		}
		int num2 = 0;
		foreach (FikaPlayer humanPlayer2 in FikaSingleton<IFikaNetworkManager>.Instance.CoopHandler.HumanPlayers)
		{
			IHealthController healthController = humanPlayer2.HealthController;
			if (healthController != null && healthController.IsAlive && !TransitDropouts.IsDropped(humanPlayer2) && !_transittedPlayers.Contains(humanPlayer2.RaidId) && !FikaSingleton<IFikaNetworkManager>.Instance.CoopHandler.ExtractedPlayers.Contains(humanPlayer2.NetId) && (!humanPlayer2.IsYourPlayer || !FikaBackendUtils.IsHeadless) && _playersInTransitZone.TryGetValue(humanPlayer2.ProfileId, out var value) && value == pointId)
			{
				num2++;
			}
		}
		if (num2 < num)
		{
			_zoneCheckLogged.Add(pointId + ":" + player.ProfileId);
			if (player.IsYourPlayer)
			{
				NotificationManager.DisplayWarningNotification(TransitMessagesEvent.EType.NonAllTeammates.ToString());
				return false;
			}
			Il2CppSystem.Collections.Generic.Dictionary<int, TransitMessagesEvent.EType> dictionary = new Il2CppSystem.Collections.Generic.Dictionary<int, TransitMessagesEvent.EType>();
			dictionary.Add(player.RaidId, TransitMessagesEvent.EType.NonAllTeammates);
			TransitEventPacket packet = new TransitEventPacket
			{
				EventType = TransitEventPacket.ETransitEventType.Messages,
				TransitEvent = new TransitMessagesEvent
				{
					Messages = dictionary
				}
			};
			_server.SendData(ref packet, DeliveryMethod.ReliableOrdered);
			return false;
		}
		return true;
	}

	private System.Collections.Generic.List<Player> CollectZonePlayers(int pointId)
	{
		System.Collections.Generic.List<Player> list = new System.Collections.Generic.List<Player>();
		CoopHandler coopHandler = FikaSingleton<IFikaNetworkManager>.Instance?.CoopHandler;
		System.Collections.Generic.List<FikaPlayer> list2 = coopHandler?.HumanPlayers;
		if (list2 == null)
		{
			return list;
		}
		for (int i = 0; i < list2.Count; i++)
		{
			FikaPlayer fikaPlayer = list2[i];
			if (!(fikaPlayer == null))
			{
				IHealthController healthController = fikaPlayer.HealthController;
				if (healthController != null && healthController.IsAlive && !TransitDropouts.IsDropped(fikaPlayer) && !_transittedPlayers.Contains(fikaPlayer.RaidId) && !coopHandler.ExtractedPlayers.Contains(fikaPlayer.NetId) && (!fikaPlayer.IsYourPlayer || !FikaBackendUtils.IsHeadless) && _playersInTransitZone.TryGetValue(fikaPlayer.ProfileId, out var value) && value == pointId)
				{
					list.Add(fikaPlayer);
				}
			}
		}
		return list;
	}

	private Il2CppSystem.Collections.Generic.Dictionary<int, byte> BuildZoneSizes(int pointId, Il2CppSystem.Collections.Generic.Dictionary<int, byte> nativeSizes)
	{
		System.Collections.Generic.List<Player> list = CollectZonePlayers(pointId);
		if (list.Count == 0)
		{
			return nativeSizes;
		}
		byte value = (byte)System.Math.Clamp(list.Count, 0, 255);
		Il2CppSystem.Collections.Generic.Dictionary<int, byte> dictionary = new Il2CppSystem.Collections.Generic.Dictionary<int, byte>();
		foreach (Player item in list)
		{
			if (!dictionary.ContainsKey(item.RaidId))
			{
				dictionary.Add(item.RaidId, value);
			}
		}
		if (nativeSizes != null)
		{
			foreach (Il2CppSystem.Collections.Generic.KeyValuePair<int, byte> nativeSize in nativeSizes)
			{
				if (!dictionary.ContainsKey(nativeSize.Key))
				{
					dictionary.Add(nativeSize.Key, value);
				}
			}
		}
		return dictionary;
	}

	private string DescribePointGroups(int pointId)
	{
		if (Native.pointsById == null || !Native.pointsById.TryGetValue(pointId, out var value) || value == null)
		{
			return "point-unknown";
		}
		StringBuilder stringBuilder = new StringBuilder();
		foreach (Il2CppSystem.Collections.Generic.KeyValuePair<string, string> playerGroup in value._playerGroups)
		{
			if (stringBuilder.Length > 0)
			{
				stringBuilder.Append(' ');
			}
			stringBuilder.Append(playerGroup.Key).Append("->").Append(playerGroup.Value);
		}
		stringBuilder.Append(" size[");
		if (value._groupSize != null)
		{
			foreach (Il2CppSystem.Collections.Generic.KeyValuePair<string, int> item in value._groupSize)
			{
				stringBuilder.Append(item.Key).Append('=').Append(item.Value)
					.Append(';');
			}
		}
		stringBuilder.Append("] timers[");
		if (value._groupTimers != null)
		{
			foreach (Il2CppSystem.Collections.Generic.KeyValuePair<string, int> groupTimer in value._groupTimers)
			{
				stringBuilder.Append(groupTimer.Key).Append('=').Append(groupTimer.Value)
					.Append(';');
			}
		}
		stringBuilder.Append("] confirmed[");
		if (value._confirmedPlayers != null)
		{
			foreach (string confirmedPlayer in value._confirmedPlayers)
			{
				stringBuilder.Append(confirmedPlayer).Append(';');
			}
		}
		stringBuilder.Append("] enabled=").Append(value.Enabled).Append(" active=")
			.Append(value.IsActive);
		return stringBuilder.ToString();
	}

	private void PruneStaleZoneRegistrations()
	{
		PruneInteractionLedger();
		if (_playersInTransitZone.Count == 0)
		{
			return;
		}
		CoopHandler coopHandler = FikaSingleton<IFikaNetworkManager>.Instance?.CoopHandler;
		if (coopHandler == null)
		{
			return;
		}
		System.Collections.Generic.List<string> list = null;
		foreach (System.Collections.Generic.KeyValuePair<string, int> item in _playersInTransitZone)
		{
			Player player = FindHumanPlayer(item.Key);
			if (player == null)
			{
				continue;
			}
			IHealthController healthController = player.HealthController;
			if (healthController != null && healthController.IsAlive && !_transittedPlayers.Contains(player.RaidId))
			{
				FikaPlayer fikaPlayer = player.TryCast<FikaPlayer>();
				if ((object)fikaPlayer == null || !coopHandler.ExtractedPlayers.Contains(fikaPlayer.NetId))
				{
					continue;
				}
			}
			if (list == null)
			{
				list = new System.Collections.Generic.List<string>();
			}
			list.Add(item.Key);
		}
		if (list == null)
		{
			return;
		}
		foreach (string item2 in list)
		{
			TransitZonePresence.RemoveFromZone(_playersInTransitZone, item2, "dead, extracted or already transferred");
		}
	}

	private void PruneInteractionLedger()
	{
		if (_interactedPlayers.Count == 0)
		{
			return;
		}
		System.Collections.Generic.List<string> list = null;
		foreach (System.Collections.Generic.KeyValuePair<string, int> interactedPlayer in _interactedPlayers)
		{
			Player player = FindHumanPlayer(interactedPlayer.Key);
			if (player == null)
			{
				continue;
			}
			bool flag = _transittedPlayers.Contains(player.RaidId);
			FikaPlayer fikaPlayer = player.TryCast<FikaPlayer>();
			bool flag2 = (object)fikaPlayer != null && FikaSingleton<IFikaNetworkManager>.Instance.CoopHandler.ExtractedPlayers.Contains(fikaPlayer.NetId);
			IHealthController healthController = player.HealthController;
			if ((healthController == null || !healthController.IsAlive) | flag | flag2)
			{
				if (list == null)
				{
					list = new System.Collections.Generic.List<string>();
				}
				list.Add(interactedPlayer.Key);
			}
		}
		if (list == null)
		{
			return;
		}
		foreach (string item in list)
		{
			_interactedPlayers.Remove(item);
		}
	}

	private static Player FindHumanPlayer(string profileId)
	{
		System.Collections.Generic.List<FikaPlayer> list = FikaSingleton<IFikaNetworkManager>.Instance?.CoopHandler?.HumanPlayers;
		if (list == null)
		{
			return null;
		}
		for (int i = 0; i < list.Count; i++)
		{
			if (list[i] != null && string.Equals(list[i].ProfileId, profileId, System.StringComparison.Ordinal))
			{
				return list[i];
			}
		}
		return null;
	}

	private void ReleaseTransitBanFor(int raidId, string profileId, string reason)
	{
		ExfiltrationController instance = ExfiltrationController.Instance;
		if (!(instance?.BannedPlayers == null))
		{
			instance.BannedPlayers.Remove(raidId);
			if (instance.BannedPlayers.Count == 0)
			{
				instance.EnableExitsInteraction();
				TransitCoLocatedExits.Release("no player waits for a transit any more");
			}
		}
	}

	public TransitEventPacket CreateInitialization(Player player)
	{
		if (player == null || !Native.summonedTransits.TryGetValue(player.ProfileId, out var value))
		{
			return null;
		}
		Il2CppSystem.Collections.Generic.Dictionary<int, LocationSettings.Location.TransitParameters> dictionary = new Il2CppSystem.Collections.Generic.Dictionary<int, LocationSettings.Location.TransitParameters>();
		Il2CppSystem.Collections.Generic.Dictionary<int, bool> dictionary2 = new Il2CppSystem.Collections.Generic.Dictionary<int, bool>();
		System.Collections.Generic.List<int> list = new System.Collections.Generic.List<int>();
		int registeredPointId = -1;
		foreach (Il2CppSystem.Collections.Generic.KeyValuePair<int, TransitPoint> item in Native.pointsById)
		{
			if (item.Value.parameters.active)
			{
				dictionary.Add(item.Key, item.Value.parameters);
			}
			dictionary2.Add(item.Key, value: true);
			if (item.Value.Enabled)
			{
				list.Add(item.Key);
			}
			if (Native.transitPlayers.ContainsKey(player.ProfileId) && item.Value._playerGroups.ContainsKey(player.ProfileId))
			{
				registeredPointId = item.Key;
			}
		}
		Native.profileKeys.TryGetValue(player.ProfileId, out var value2);
		EDateTime selectedTime = (Native.profileTime.TryGetValue(player.ProfileId, out var value3) ? value3 : Native._localRaidSettings.timeVariant);
		return new TransitEventPacket
		{
			EventType = TransitEventPacket.ETransitEventType.Init,
			TransitEvent = new TransitInitEvent
			{
				PlayerRaidId = player.RaidId,
				Points = dictionary,
				CompletedQuestRequirementMetByPointId = dictionary2,
				TransitionCount = (ushort)value.count,
				EventPlayer = value.events
			},
			EnabledPointIds = list.ToArray(),
			RegisteredPointId = registeredPointId,
			KeyId = value2,
			SelectedTime = selectedTime
		};
	}

	public void Transit(TransitPoint point, int playersCount, string hash, Il2CppSystem.Collections.Generic.Dictionary<string, ProfileKey> keys, Player player)
	{
		string location = TransitDestination.Resolve(point, out var _);
		if (player == null || point == null || _transferIssued.Contains(player.RaidId))
		{
			return;
		}
		_lastTransitHash = hash;
		_lastTransitKeys = keys;
		_lastTransitPlayersCount = playersCount;
		if (_transittedPlayers.Contains(player.RaidId) || !EnsureSummonedTransit(player.ProfileId))
		{
			ReleaseTransitBanFor(player.RaidId, player.ProfileId, "transit did not start (already transferred or no transit history for this profile)");
			return;
		}
		Transit transit = Native.summonedTransits[player.ProfileId];
		LocationTransit locationTransit = new LocationTransit
		{
			hash = hash,
			playersCount = playersCount,
			ip = "",
			location = location,
			profiles = keys,
			transitionRaidId = transit.raidId,
			raidMode = ERaidMode.Local,
			side = ((player.Side == EPlayerSide.Savage) ? ESideType.Savage : ESideType.Pmc),
			dayTime = (Native.profileTime.TryGetValue(player.ProfileId, out var value) ? value : Native._localRaidSettings.timeVariant)
		};
		if (player.IsYourPlayer)
		{
			FikaPlayer fikaPlayer = player.TryCast<FikaPlayer>();
			if (fikaPlayer == null || !(FikaSingleton<IFikaGame>.Instance is CoopGame coopGame))
			{
				ReleaseTransitBanFor(player.RaidId, player.ProfileId, "transit did not start (no host game for the transferring player)");
				return;
			}
			if (TarkovApplication.Exist(out var tarkovApplication))
			{
				tarkovApplication.TransitionStatus = new TransitionStatus(locationTransit.location, training: false, locationTransit.side, locationTransit.raidMode, locationTransit.dayTime);
			}
			Native.alreadyTransits[player.ProfileId] = locationTransit;
			_transittedPlayers.Add(player.RaidId);
			_transferIssued.Add(player.RaidId);
			try
			{
				coopGame.Extract(fikaPlayer, null, point);
			}
			catch (System.Exception)
			{
				throw;
			}
			IssueTransferForClients(point.parameters.id, "host transit started");
			_ = 0;
			CoopGame stopGame = coopGame;
			string stopProfile = fikaPlayer.ProfileId;
			int stopRaidId = fikaPlayer.RaidId;
			string stopPointName = point.parameters.name;
			MainThreadDispatcher.RunAsync(async () =>
			{
				await Task.Delay(4000);
				MainThreadDispatcher.Post(() =>
				{
					if (FikaSingleton<IFikaGame>.Instance == stopGame)
					{
						stopGame.Stop(stopProfile, ExitStatus.Transit, stopPointName);
					}
					else
					{
						ReleaseTransitBanFor(stopRaidId, stopProfile, "host raid was replaced before its own transit stop");
					}
				});
			}).Forget();
		}
		else
		{
			Native.alreadyTransits[player.ProfileId] = locationTransit;
			IssueClientTransfer(player, point, "native Transit");
		}
	}

	protected override void DisposeNative()
	{
		Native.Dispose();
	}

	protected override void DisposeManaged()
	{
		_playersInTransitZone.Clear();
		_zoneCheckLogged.Clear();
		_zoneExitLogged.Clear();
		_interactedPlayers.Clear();
		_interactionLogged.Clear();
		_answerLogged.Clear();
		_transferIssued.Clear();
		_countdownPointId = -1;
		_countdownEndsAt = 0f;
		_countdownSeconds = 0;
		_countdownPaused = false;
		_countdownPausedRemaining = 0;
		_pressNudgedAt.Clear();
		_pressNudges.Clear();
		_panelSurfacePointId = -1;
		_panelSurfaceSeconds = -1f;
		_lastBroadcastSecond = -1;
		_transferGraceEndsAt = -1f;
		_pendingTransferPointId = -1;
		_recheckLoggedSignature = null;
		_recheckCount = 0;
		TransitDropouts.Forget();
		_lastTransitHash = null;
		_lastTransitKeys = null;
		_lastTransitPlayersCount = 0;
		TransitZonePresence.ResetLog();
		TransitCoLocatedExits.Release("the raid ended");
		TransitCoLocatedExits.Forget();
		_transferFailures.Clear();
	}

	public void Init()
	{
		TransitCoLocatedExits.ForceResetForWorldTeardown("a new raid starts");
		TransitDropouts.ForceResetForWorldTeardown("a new raid starts");
		TransitDropouts.Arm();
		string text = string.Empty;
		foreach (Il2CppSystem.Collections.Generic.KeyValuePair<int, TransitPoint> item in Native.pointsById)
		{
			text = text + item.Key + ":" + item.Value.Enabled + " ";
		}
		Native.EnablePoints();
		if (!FikaBackendUtils.IsHeadless)
		{
			Player myPlayer = GamePlayerOwner.MyPlayer;
			if ((object)myPlayer != null)
			{
				Native.SetTimers(Native.pointsById.Values, myPlayer);
				Native.HandleExits(Native.pointsById.Values, myPlayer);
			}
		}
	}
}
