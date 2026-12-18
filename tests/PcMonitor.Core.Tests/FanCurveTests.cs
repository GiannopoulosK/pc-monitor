using PcMonitor.Core.Curves;

namespace PcMonitor.Core.Tests;

public class FanCurveTests
{
    private static FanCurve TwoPoint() =>
        new(new[] { new CurvePoint(30, 20), new CurvePoint(60, 100) });

    [Fact]
    public void Evaluate_interpolates_linearly_between_points()
    {
        Assert.Equal(60, TwoPoint().Evaluate(45), 6);
    }

    [Fact]
    public void Evaluate_clamps_below_first_and_above_last_point()
    {
        var curve = TwoPoint();
        Assert.Equal(20, curve.Evaluate(10), 6);
        Assert.Equal(100, curve.Evaluate(90), 6);
    }

    [Fact]
    public void SafeDefault_is_stall_duty_at_30C_and_full_at_60C()
    {
        var curve = FanCurve.SafeDefault(25);
        Assert.Equal(25, curve.Evaluate(30), 6);
        Assert.Equal(100, curve.Evaluate(60), 6);
    }

    [Fact]
    public void Ctor_sorts_points_by_temperature()
    {
        var curve = new FanCurve(new[] { new CurvePoint(60, 100), new CurvePoint(30, 20) });
        Assert.Equal(30, curve.Points[0].TempC);
        Assert.Equal(60, curve.Points[1].TempC);
    }

    [Fact]
    public void Ctor_rejects_empty_points()
    {
        Assert.Throws<ArgumentException>(() => new FanCurve(Array.Empty<CurvePoint>()));
    }
}
