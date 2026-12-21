using PcMonitor.Core.Curves;
using PcMonitor.Core.Hardware;
using PcMonitor.Core.Profiles;

namespace PcMonitor.Core.Control;

public static class DutyPlanner
{
    private const double UnknownStallDutyPct = 30;

    public static FanSource DefaultSource(FanChannel f) =>
        f.Name.Contains("CPU", StringComparison.OrdinalIgnoreCase) ? FanSource.Cpu : FanSource.MaxCpuGpu;

    /// <summary>Temperatures are expected already smoothed by the caller.</summary>
    public static IReadOnlyDictionary<string, double> Compute(Profile p, IReadOnlyList<FanChannel> fans,
        double cpuSmoothedC, double gpuSmoothedC, SafetyState s, out IReadOnlyList<string> warnings)
    {
        var warn = new List<string>();
        var duties = new Dictionary<string, double>();
        foreach (var fan in fans.Where(f => f.Controllable))
        {
            var entry = p.Fans.FirstOrDefault(e => e.FanId == fan.Id);
            FanCurve curve;
            FanSource source;
            if (entry is null)
            {
                curve = FanCurve.SafeDefault(UnknownStallDutyPct);
                source = DefaultSource(fan);
                // An on/off fan is never in a profile: below 100 its own automatic curve runs it.
                if (!fan.OnOff) warn.Add($"Fan '{fan.Name}' ({fan.Id}) is not in the saved profile; using safe default curve.");
            }
            else (curve, source) = (entry.Curve, entry.Source);

            // Hard rule: CPU or GPU hot, or a sensor lost, forces every fan. The source only picks the curve's temperature.
            bool forced = s.SensorLost || s.CpuHot || s.GpuHot;
            double duty = forced ? 100 : source switch
            {
                FanSource.Cpu => curve.Evaluate(cpuSmoothedC),
                FanSource.Gpu => curve.Evaluate(gpuSmoothedC),
                _ => Math.Max(curve.Evaluate(cpuSmoothedC), curve.Evaluate(gpuSmoothedC)),
            };
            duties[fan.Id] = Math.Clamp(duty, 0, 100);
        }
        warnings = warn;
        return duties;
    }
}
