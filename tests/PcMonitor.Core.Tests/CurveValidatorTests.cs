using PcMonitor.Core.Curves;

namespace PcMonitor.Core.Tests;

public class CurveValidatorTests
{
    private static readonly FanLimits L = new(25, 60);
    private static FanCurve C(params (double t, double d)[] p) => new(p.Select(x => new CurvePoint(x.t, x.d)).ToList());

    [Fact]
    public void Valid_curve_is_unchanged()
    {
        var r = CurveValidator.Fix(C((30, 25), (60, 100)), L);
        Assert.Empty(r.Fixes);
        Assert.Equal(new[] { 25.0, 100.0 }, r.Curve.Points.Select(p => p.DutyPct));
    }

    [Fact]
    public void Non_monotonic_points_are_raised_to_running_max()
    {
        var r = CurveValidator.Fix(C((30, 40), (40, 30), (60, 100)), L);
        Assert.Equal(40, r.Curve.Points[1].DutyPct);
        Assert.Single(r.Fixes);
    }

    [Fact]
    public void Points_below_stall_are_raised_to_stall()
    {
        var r = CurveValidator.Fix(C((30, 10), (60, 100)), L);
        Assert.Equal(25, r.Curve.Points[0].DutyPct);
        Assert.Single(r.Fixes);
    }

    [Fact]
    public void Missing_full_point_is_added_and_points_above_full_set_to_100()
    {
        var r = CurveValidator.Fix(C((30, 25), (50, 60), (70, 80)), L);
        Assert.Contains(r.Curve.Points, p => p.TempC == 60 && p.DutyPct == 100);
        Assert.Equal(100, r.Curve.Points[^1].DutyPct);
        Assert.Equal(100, r.Curve.Evaluate(60));
        Assert.Equal(2, r.Fixes.Count);
    }

    [Fact]
    public void Curve_reaching_100_early_gets_no_extra_point()
    {
        var r = CurveValidator.Fix(C((30, 25), (55, 100)), L);
        Assert.Empty(r.Fixes);
        Assert.Equal(2, r.Curve.Points.Count);
    }

    [Fact]
    public void Point_exactly_at_full_temp_is_set_to_100_without_duplicate()
    {
        var r = CurveValidator.Fix(C((30, 25), (60, 80)), L);
        Assert.Equal(100, r.Curve.Evaluate(60));
        Assert.Equal(2, r.Curve.Points.Count);
        Assert.Single(r.Fixes);
    }
}
