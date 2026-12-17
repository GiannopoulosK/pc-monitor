namespace PcMonitor.Core.Curves;

public record FanLimits(double StallDutyPct, double FullAtC);

public record ValidationResult(FanCurve Curve, IReadOnlyList<string> Fixes);

public static class CurveValidator
{
    /// <summary>Repairs a curve to satisfy the safety rules and reports each repair.</summary>
    public static ValidationResult Fix(FanCurve c, FanLimits l)
    {
        var fixes = new List<string>();
        var pts = new List<CurvePoint>();
        double max = l.StallDutyPct;
        foreach (var p in c.Points)
        {
            double d = p.DutyPct;
            if (d > 100) { d = 100; fixes.Add($"{p.TempC}C: duty above 100 clamped to 100"); }
            if (p.TempC >= l.FullAtC && d < 100) { d = 100; fixes.Add($"{p.TempC}C: at or above {l.FullAtC}C set to 100"); }
            if (d < l.StallDutyPct) { d = l.StallDutyPct; fixes.Add($"{p.TempC}C: raised to stall duty {l.StallDutyPct}"); }
            else if (d < max) { d = max; fixes.Add($"{p.TempC}C: raised to {max} to keep curve rising"); }
            max = Math.Max(max, d);
            pts.Add(p with { DutyPct = d });
        }
        if (!pts.Any(p => p.TempC <= l.FullAtC && p.DutyPct >= 100))
        {
            pts.Add(new CurvePoint(l.FullAtC, 100));
            fixes.Add($"added 100% point at {l.FullAtC}C");
        }
        return new ValidationResult(new FanCurve(pts), fixes);
    }
}
