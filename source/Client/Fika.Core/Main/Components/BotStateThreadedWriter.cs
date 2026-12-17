using System;
using System.Threading;
using Fika.Core.Main.Utils;
using Fika.Core.Networking;
using Fika.Core.Networking.LiteNetLib.Utils;
using Fika.Core.Networking.Packets.Player;
using Fika.Core.Networking.Snapshotting;

namespace Fika.Core.Main.Components;

public sealed class BotStateThreadedWriter : IDisposable
{
	public static bool Enabled;

	private readonly object _gate = new object();

	private readonly FikaWorkerThread _worker;

	private readonly NetDataWriter _writer = new NetDataWriter();

	private PlayerStateData[] _fill = new PlayerStateData[64];

	private int _fillCount;

	private PlayerStateData[] _pending;

	private int _pendingCount;

	private bool _hasPending;

	private byte[] _ready = Array.Empty<byte>();

	private int _readyLength;

	private bool _hasReady;

	private byte[] _writeBuffer = new byte[65536];

	public long Frames => _worker.Runs;

	public long Errors => _worker.Errors;

	public double LastMs => _worker.LastMs;

	public double TotalMs => _worker.TotalMs;

	public long DroppedFrames { get; private set; }

	public BotStateThreadedWriter()
	{
		_worker = new FikaWorkerThread("Fika-BotStateWriter", Serialize);
	}

	public PlayerStateData[] BeginFrame(out int capacity)
	{
		if (_fill.Length < 64)
		{
			Array.Resize(ref _fill, 64);
		}
		_fillCount = 0;
		capacity = _fill.Length;
		return _fill;
	}

	public void Push(in PlayerStateData state)
	{
		if (_fillCount >= _fill.Length)
		{
			Array.Resize(ref _fill, _fill.Length * 2);
		}
		_fill[_fillCount++] = state;
	}

	public void Submit()
	{
		lock (_gate)
		{
			if (_hasPending)
			{
				DroppedFrames++;
				return;
			}
			PlayerStateData[] fill = _pending ?? new PlayerStateData[_fill.Length];
			PlayerStateData[] fill2 = _fill;
			_fill = fill;
			_pending = fill2;
			_pendingCount = _fillCount;
			_hasPending = true;
		}
		_worker.Signal();
	}

	public bool TryTake(out byte[] bytes, out int length)
	{
		lock (_gate)
		{
			if (!_hasReady)
			{
				bytes = null;
				length = 0;
				return false;
			}
			bytes = _ready;
			length = _readyLength;
			_hasReady = false;
			return true;
		}
	}

	public bool Drain(int milliseconds)
	{
		int num = Environment.TickCount + milliseconds;
		while (Environment.TickCount < num)
		{
			lock (_gate)
			{
				if (!_hasPending)
				{
					return true;
				}
			}
			Thread.Sleep(1);
		}
		return false;
	}

	public void Dispose()
	{
		_worker.Dispose();
	}

	private void Serialize()
	{
		PlayerStateData[] pending;
		int pendingCount;
		lock (_gate)
		{
			if (!_hasPending)
			{
				return;
			}
			pending = _pending;
			pendingCount = _pendingCount;
			_hasPending = false;
		}
		int num = pendingCount * PlayerStateData.PacketSize + 64;
		if (_writeBuffer.Length < num)
		{
			_writeBuffer = new byte[num];
		}
		_writer.Reset();
		_writer.PutEnum(NetworkUtils.EPacketType.PlayerState);
		_writer.Put(NetworkTimeSync.NetworkTime);
		for (int i = 0; i < pendingCount; i++)
		{
			_writer.PutUnmanaged(pending[i]);
		}
		int length = _writer.Length;
		if (_ready.Length < length)
		{
			_ready = new byte[length];
		}
		Buffer.BlockCopy(_writer.Data, 0, _ready, 0, length);
		lock (_gate)
		{
			_readyLength = length;
			_hasReady = true;
		}
	}
}
