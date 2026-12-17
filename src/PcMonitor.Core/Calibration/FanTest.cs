using PcMonitor.Core.Hardware;

namespace PcMonitor.Core.Calibration;

public sealed class FanTest
{
    public static readonly double[] Steps = { 100, 80, 60, 50, 40, 30, 25, 20, 15, 10 };
    private const double SpinningRpm = 150;
    private const double MarginPct = 5;
    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(4);

    private readonly Func<TimeSpan, CancellationToken, Task> _delay;

    public FanTest(Func<TimeSpan, CancellationToken, Task>? delay = null) => _delay = delay ?? Task.Delay;

    public async Task<FanTestResult> RunAsync(IHardwareBackend hw, FanChannel fan, IProgress<string>? progress, CancellationToken ct)
    {
        var results = new List<RpmStep>();
        try
        {
            foreach (var other in hw.Fans.Where(f => f.Controllable && f.Id != fan.Id))
                hw.SetDuty(other.Id, 100);

            foreach (var duty in Steps)
            {
                progress?.Report($"{fan.Name}: {duty}%");
                hw.SetDuty(fan.Id, duty);
                await _delay(Settle, ct);
                hw.Read().FanRpm.TryGetValue(fan.Id, out var rpm);
                results.Add(new RpmStep(duty, rpm ?? 0));
            }
        }
        catch (OperationCanceledException)
        {
            foreach (var f in hw.Fans.Where(f => f.Controllable)) hw.SetDuty(f.Id, 100);
            throw;
        }
        finally
        {
            hw.SetDuty(fan.Id, 100);
        }

        var max = results.Max(s => s.Rpm);
        var min = results.Min(s => s.Rpm);
        var lowest = results.Where(s => s.Rpm > SpinningRpm).Select(s => s.DutyPct).DefaultIfEmpty(double.NaN).Min();
        var stall = double.IsNaN(lowest) ? 100 : Steps.Where(s => s >= lowest + MarginPct).DefaultIfEmpty(100).Min();
        return new FanTestResult(fan.Id, stall, max, max > 0 && (max - min) / max < 0.10, results);
    }
}
