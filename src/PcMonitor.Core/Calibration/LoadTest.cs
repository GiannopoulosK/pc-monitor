using PcMonitor.Core.Hardware;

namespace PcMonitor.Core.Calibration;

public sealed class LoadTest
{
    public const double CpuAbortC = 90, GpuAbortC = 83;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;

    public LoadTest(Func<TimeSpan, CancellationToken, Task>? delay = null) => _delay = delay ?? Task.Delay;

    public async Task<LoadTestResult> RunAsync(IHardwareBackend hw, ICpuBurner burner, TimeSpan duration, IProgress<string>? progress, CancellationToken ct)
    {
        var samples = new List<SensorSnapshot>();
        string? abort = null;
        foreach (var f in hw.Fans.Where(f => f.Controllable)) hw.SetDuty(f.Id, 100);
        var cpuMissing = 0;
        try
        {
            burner.Start();
            for (var t = TimeSpan.FromSeconds(1); t <= duration; t += TimeSpan.FromSeconds(1))
            {
                await _delay(TimeSpan.FromSeconds(1), ct);
                var s = hw.Read();
                samples.Add(s);
                progress?.Report($"Load test {t.TotalSeconds:0}s: CPU {s.CpuTempC:0}C GPU {s.GpuTempC:0}C");
                cpuMissing = s.CpuTempC is { } c && !double.IsNaN(c) ? 0 : cpuMissing + 1;
                if (cpuMissing > 3) abort = "CPU sensor lost";
                else if (s.CpuTempC >= CpuAbortC) abort = $"CPU reached {s.CpuTempC:0} C";
                else if (s.GpuTempC >= GpuAbortC) abort = $"GPU reached {s.GpuTempC:0} C";
                if (abort is not null) break;
            }
        }
        finally
        {
            burner.Stop();
        }
        return new LoadTestResult(TimeSpan.FromSeconds(samples.Count), abort is not null, abort, samples);
    }
}
