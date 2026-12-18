namespace PcMonitor.Core.Calibration;

/// <summary>Busy math on every logical core at BelowNormal priority until Stop().</summary>
public sealed class ThreadCpuBurner : ICpuBurner
{
    private readonly List<Thread> _threads = new();
    private volatile bool _run;

    public void Start()
    {
        _run = true;
        for (var i = 0; i < Environment.ProcessorCount; i++)
        {
            var t = new Thread(Burn) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
            _threads.Add(t);
            t.Start();
        }
    }

    public void Stop()
    {
        _run = false;
        foreach (var t in _threads) t.Join();
        _threads.Clear();
    }

    private void Burn()
    {
        var x = 1.0001;
        while (_run)
            for (var i = 0; i < 100_000; i++) x = Math.Sqrt(x * 1.0000001 + i);
        GC.KeepAlive(x);
    }
}
