using System.Text.Json.Serialization;

namespace PcMonitor.Core.Curves;

public record CurvePoint(double TempC, double DutyPct);

public sealed class FanCurve
{
    [JsonConstructor]
    public FanCurve(IReadOnlyList<CurvePoint> points)
    {
        if (points.Count == 0) throw new ArgumentException("A curve needs at least one point.", nameof(points));
        Points = points.OrderBy(p => p.TempC).ToList();
    }

    public IReadOnlyList<CurvePoint> Points { get; }

    public double Evaluate(double tempC)
    {
        if (tempC <= Points[0].TempC) return Points[0].DutyPct;
        if (tempC >= Points[^1].TempC) return Points[^1].DutyPct;

        for (int i = 1; i < Points.Count; i++)
        {
            var a = Points[i - 1];
            var b = Points[i];
            if (tempC <= b.TempC)
            {
                double t = (tempC - a.TempC) / (b.TempC - a.TempC);
                return a.DutyPct + t * (b.DutyPct - a.DutyPct);
            }
        }
        return Points[^1].DutyPct;
    }

    public static FanCurve SafeDefault(double stallDutyPct, double fullAtC = 60) =>
        new(new[] { new CurvePoint(30, stallDutyPct), new CurvePoint(fullAtC, 100) });
}
