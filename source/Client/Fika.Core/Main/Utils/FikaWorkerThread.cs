using System;
using System.Diagnostics;
using System.Threading;

namespace Fika.Core.Main.Utils;

public sealed class FikaWorkerThread : IDisposable
{
	private readonly AutoResetEvent _signal = new AutoResetEvent(initialState: false);

	private readonly Thread _thread;

	private readonly string _name;

	private volatile bool _stop;

	public Action Work { get; set; }

	public long Runs { get; private set; }

	public long Errors { get; private set; }

	public double LastMs { get; private set; }

	public double TotalMs { get; private set; }

	public FikaWorkerThread(string name, Action work)
	{
		_name = name;
		Work = work;
		_thread = new Thread(Loop)
		{
			IsBackground = true,
			Name = name,
			Priority = System.Threading.ThreadPriority.BelowNormal
		};
		_thread.Start();
	}

	public void Signal()
	{
		_signal.Set();
	}

	public void Dispose()
	{
		_stop = true;
		_signal.Set();
		_thread.Join(2000);
		_signal.Dispose();
	}

	private void Loop()
	{
		while (!_stop)
		{
			_signal.WaitOne();
			if (_stop)
			{
				break;
			}
			long timestamp = Stopwatch.GetTimestamp();
			try
			{
				Work?.Invoke();
				Runs++;
			}
			catch (Exception)
			{
				Errors++;
			}
			double num = (LastMs = (double)(Stopwatch.GetTimestamp() - timestamp) * 1000.0 / (double)Stopwatch.Frequency);
			TotalMs += num;
		}
	}
}
