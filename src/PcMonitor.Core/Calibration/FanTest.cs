using PcMonitor.Core.Hardware;

namespace PcMonitor.Core.Calibration;

/// <summary>The CPU or GPU reached the trigger temperature (or the CPU sensor vanished) during a fan test.</summary>
public sealed class FanTestAbortedException : Exception
{
    public FanTestAbortedException(string message, bool hot = false) : base(message) => Hot = hot;
    /// <summary>A temperature hit the trigger (worth a cool-down and retry), not a lost sensor.</summary>
    public bool Hot { get; }
}

public sealed class FanTest
{
    public static readonly double[] Steps = { 100, 80, 60, 50, 40, 30, 25, 20, 15, 10 };
    private const double SpinningRpm = 150;
    private const double MarginPct = 5;
    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(4);

    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly double _triggerC;

    public FanTest(Func<TimeSpan, CancellationToken, Task>? delay = null, double triggerC = 60)
        => (_delay, _triggerC) = (delay ?? Task.Delay, triggerC);

    // The ControlLoop is suspended during a test, so this is the only 60 C rule in force.
    private SensorSnapshot ReadSafe(IHardwareBackend hw)
    {
        var snap = hw.Read();
        bool lost = !snap.CpuTempC.HasValue || double.IsNaN(snap.CpuTempC.Value);
        if (lost || snap.CpuTempC >= _triggerC || snap.GpuTempC >= _triggerC)
        {
            foreach (var f in hw.Fans.Where(f => f.Controllable)) hw.SetDuty(f.Id, 100);
            throw new FanTestAbortedException(lost
                ? "Stopped: the CPU temperature could not be read during the fan test."
                : $"Stopped: {(snap.CpuTempC >= _triggerC ? "CPU" : "GPU")} reached {_triggerC:0} \u00b0C during the fan test. Let the PC cool and try again.", hot: !lost);
        }
        return snap;
    }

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
                ReadSafe(hw);
                hw.SetDuty(fan.Id, duty);
                await _delay(Settle, ct);
                ReadSafe(hw).FanRpm.TryGetValue(fan.Id, out var rpm);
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
