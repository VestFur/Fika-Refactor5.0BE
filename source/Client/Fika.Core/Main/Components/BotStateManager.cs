using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using EFT;
using Fika.Core.Main.GameMode;
using Fika.Core.Main.PacketHandlers;
using Fika.Core.Main.Players;
using Fika.Core.Main.Utils;
using Fika.Core.Networking;
using Fika.Core.Networking.LiteNetLib;
using Fika.Core.Networking.LiteNetLib.Utils;
using Fika.Core.Networking.Packets.Player;
using Fika.Core.Networking.Snapshotting;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;

namespace Fika.Core.Main.Components;

public sealed class BotStateManager(nint pointer) : MonoBehaviour(pointer)
{
	private List<FikaBot> _bots;

	private HostGameController _controller;

	private BotsController _botsController;

	private FikaServer _server;

	private NetDataWriter _writer;

	private float _updateCount;

	private float _updatesPerTick;

	private uint _writtenPackets;

	private bool _headerWritten;

	private readonly byte _stateSize = PlayerStateData.PacketSize;

	public static bool SkipWhenNoPeers = true;

	public static bool ProbeEnabled = true;

	public static float PeerTimeoutSeconds = 30f;

	private readonly HashSet<int> _warnedPeers = new HashSet<int>();

	private float _probeTimer;

	private float _resyncTimer;

	private static long _zeroPeerSkips;

	public BotStateManager()
		: this(ClassInjector.DerivedConstructorPointer<BotStateManager>())
	{
		ClassInjector.DerivedConstructorBody(this);
	}

	private void Start()
	{
		FikaPlayer.OnPlayerDeath = (Action<FikaPlayer>)Delegate.Combine(FikaPlayer.OnPlayerDeath, new Action<FikaPlayer>(OnPlayerDeath));
		FikaPlayer.OnPlayerDestroyed = (Action<FikaPlayer>)Delegate.Combine(FikaPlayer.OnPlayerDestroyed, new Action<FikaPlayer>(OnPlayerDeath));
	}

	private void OnPlayerDeath(FikaPlayer player)
	{
		FikaBot fikaBot = player?.TryCast<FikaBot>();
		if ((object)fikaBot != null)
		{
			RemoveBot(fikaBot);
		}
	}

	public void AddBot(FikaBot bot)
	{
		if (!_bots.Contains(bot))
		{
			_bots.Add(bot);
		}
	}

	public bool RemoveBot(FikaBot bot)
	{
		return _bots.Remove(bot);
	}

	public static BotStateManager Create(AbstractGame game, FikaServer server, HostGameController hostGameController)
	{
		BotStateManager botStateManager = game.gameObject.AddComponent<BotStateManager>();
		botStateManager._controller = hostGameController;
		botStateManager._updateCount = 0f;
		botStateManager._updatesPerTick = 1f / (float)server.SendRate;
		botStateManager._bots = new List<FikaBot>();
		botStateManager._server = server;
		botStateManager._writer = new NetDataWriter(autoResize: true, 1024);
		return botStateManager;
	}

	private void Update()
	{
		_controller.Update?.Invoke();
		ProbeTick();
		_resyncTimer += Time.unscaledDeltaTime;
		if (_resyncTimer >= 5f)
		{
			_resyncTimer = 0f;
			try
			{
				if (_server != null && _server.NetServer != null && _server.NetServer.ConnectedPeersCount > 0 && _controller != null && _controller.CoopHandler != null)
				{
					_controller.CoopHandler.RequestCharacterResync();
				}
			}
			catch (Exception)
			{
				AiThrottle.Exceptions++;
			}
		}
		_updateCount += Time.unscaledDeltaTime;
		if (_updateCount >= _updatesPerTick)
		{
			if (SkipWhenNoPeers && _server != null && _server.NetServer != null && _server.NetServer.ConnectedPeersCount == 0)
			{
				_zeroPeerSkips++;
				_updateCount = 0f;
				return;
			}
			SendBatchStates();
			_updateCount -= _updatesPerTick;
		}
	}

	private void ProbeTick()
	{
		if (!ProbeEnabled)
		{
			return;
		}
		_probeTimer += Time.unscaledDeltaTime;
		if (_probeTimer < 5f)
		{
			return;
		}
		_probeTimer = 0f;
		int value = ((_bots != null) ? _bots.Count : 0);
		int value2 = ((_server != null && _server.NetServer != null) ? _server.NetServer.ConnectedPeersCount : (-1));
		float value3 = ((_updatesPerTick > 0f) ? (1f / _updatesPerTick) : 0f);
		long botSkips = AiThrottle.BotSkips;
		long botRuns = AiThrottle.BotRuns;
		string value6 = "-";
		try
		{
			if (_server != null && _server.NetServer != null)
			{
				StringBuilder stringBuilder = new StringBuilder();
				foreach (NetPeer item in _server.NetServer)
				{
					if (item != null)
					{
						NetPeer netPeer = item;
						if (stringBuilder.Length > 0)
						{
							stringBuilder.Append(',');
						}
						stringBuilder.Append((netPeer.TimeSinceLastPacket / 1000f).ToString("0.0"));
					}
				}
				if (stringBuilder.Length > 0)
				{
					value6 = stringBuilder.ToString();
				}
				float num = PeerTimeoutSeconds * 1000f * 0.5f;
				foreach (NetPeer item2 in _server.NetServer)
				{
					if (item2 != null)
					{
						NetPeer netPeer2 = item2;
						float num2 = netPeer2.TimeSinceLastPacket / 1000f;
						if (netPeer2.TimeSinceLastPacket >= num && _warnedPeers.Add(netPeer2.Id))
						{
							FikaGlobals.LogWarning($"[PeerDiag] peer {netPeer2.Id} has been silent for {num2:0.0}s of {PeerTimeoutSeconds:0}s ({num2 / Math.Max(1f, PeerTimeoutSeconds) * 100f:0}%); the timeout kick is the last resort, " + "check the client side first", "ProbeTick");
						}
					}
				}
			}
		}
		catch (Exception)
		{
			value6 = "err";
		}
		bool flag = _server == null || _server.AllPeersOnCurrentCharacterTable();
		FikaGlobals.LogInfo($"[Perf] host bots={value} peers={value2} charSync={(flag ? "ok" : "wait")} silence=[{value6}] bot(run={botRuns},skip={botSkips}) brain=off owed={AiThrottle.OwedApplied} err={AiThrottle.Exceptions} zeroPeerSkip={_zeroPeerSkips} sendHz={value3:0.##}", "ProbeTick");
		AiThrottle.ResetProbe();
		_zeroPeerSkips = 0L;
	}

	private void SendBatchStates()
	{
		CheckAndWriteHeader();
		int maxMtu = _server.MaxMTU;
		for (int num = _bots.Count - 1; num >= 0; num--)
		{
			if (_writer.Length + _stateSize > maxMtu)
			{
				SendAndReset();
				CheckAndWriteHeader();
			}
			if (_bots[num].BotPacketSender.WriteState(_writer))
			{
				_writtenPackets++;
			}
		}
		SendAndReset();
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private void CheckAndWriteHeader()
	{
		if (!_headerWritten)
		{
			_writer.PutEnum(NetworkUtils.EPacketType.PlayerState);
			_writer.Put(NetworkTimeSync.NetworkTime);
			_headerWritten = true;
		}
	}

	private void SendAndReset()
	{
		if (_writtenPackets != 0)
		{
			_server.BatchSendStates(_writer);
			_writtenPackets = 0u;
			_headerWritten = false;
			_writer.Reset();
		}
	}

	private void OnDestroy()
	{
		FikaPlayer.OnPlayerDeath = (Action<FikaPlayer>)Delegate.Remove(FikaPlayer.OnPlayerDeath, new Action<FikaPlayer>(OnPlayerDeath));
		FikaPlayer.OnPlayerDestroyed = (Action<FikaPlayer>)Delegate.Remove(FikaPlayer.OnPlayerDestroyed, new Action<FikaPlayer>(OnPlayerDeath));
		_bots.Clear();
	}

	public void AssignBotsController(BotsController botsController)
	{
		_botsController = botsController;
	}

	public void UnassignBotsController()
	{
		_botsController = null;
	}
}
