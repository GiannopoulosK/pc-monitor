using System.Globalization;
using System.Text;
using PcMonitor.Core.Calibration;
using PcMonitor.Core.Control;
using PcMonitor.Core.Hardware;

namespace PcMonitor.Core.Llm;

public static class PromptBuilder
{
    public static string Build(IReadOnlyList<FanChannel> fans, IReadOnlyList<FanTestResult> fanTests,
        LoadTestResult load, IReadOnlyDictionary<string, FanSource> sources, double fullAtC)
    {
        var ci = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine("You tune PC fan curves. Fans are driven by a temperature (CPU, GPU or the max of both) and a curve of (tempC, dutyPct) points.");
        sb.AppendLine();
        sb.AppendLine("Fans to configure:");
        foreach (var f in fans.Where(f => f.Controllable))
        {
            var t = fanTests.FirstOrDefault(x => x.FanId == f.Id);
            if (t is { FixedSpeed: true }) continue;
            var pump = f.Name.Contains("PUMP", StringComparison.OrdinalIgnoreCase) || f.Id.Contains("PUMP", StringComparison.OrdinalIgnoreCase);
            var kind = pump ? "case fan (on AIO_PUMP header)" : f.Kind == FanKind.Gpu ? "GPU fan" : "case fan";
            var src = sources.TryGetValue(f.Id, out var s) ? s.ToString() : "unknown";
            sb.Append(CultureInfo.InvariantCulture, $"- id \"{f.Id}\" name \"{f.Name}\": {kind}, driven by {src} temperature");
            if (t != null)
            {
                sb.Append(ci, $", stall duty {t.StallDutyPct:0.#}%, max {t.MaxRpm:0} RPM");
                if (t.Steps.Count > 0) sb.Append(", measured " + string.Join(" ", t.Steps.Select(x => $"{x.DutyPct:0.#}%={x.Rpm:0}rpm")));
            }
            sb.AppendLine();
        }

        var first = load.Samples.FirstOrDefault();
        var tail = load.Samples.Count == 0 ? load.Samples
            : load.Samples.Where(x => x.At >= load.Samples[^1].At.AddSeconds(-30)).ToList();
        string Max(IEnumerable<double?> v) { var l = v.Where(x => x.HasValue).ToList(); return l.Count == 0 ? "n/a" : l.Max()!.Value.ToString("0.#", ci); }
        string One(double? v) => v?.ToString("0.#", ci) ?? "n/a";
        sb.AppendLine();
        sb.AppendLine("Full load test (" + load.Duration.TotalSeconds.ToString("0", ci) + " s):");
        sb.AppendLine($"idle CPU {One(first?.CpuTempC)} °C, idle GPU {One(first?.GpuTempC)} °C");
        sb.AppendLine($"plateau CPU {Max(tail.Select(x => x.CpuTempC))} °C, plateau GPU {Max(tail.Select(x => x.GpuTempC))} °C (max over the last 30 s)");
        sb.AppendLine("aborted: " + (load.Aborted ? "yes" + (load.AbortReason is null ? "" : $" ({load.AbortReason})") : "no"));
        sb.AppendLine();
        sb.AppendLine("Rules:");
        sb.AppendLine("- Return one curve per fan id listed above, using exactly those ids.");
        sb.AppendLine("- 4 to 8 points per curve; temperatures in °C between 20 and 100; duties in percent 0 to 100 (not 0 to 1).");
        sb.AppendLine($"- Every curve must reach 100% at or before {fullAtC.ToString("0.#", ci)} °C.");
        sb.AppendLine("- Keep idle noise low.");
        sb.AppendLine("- Never go below that fan's stall duty.");
        sb.AppendLine("Give a short reason per curve. Reply as JSON only.");
        return sb.ToString();
    }
}
