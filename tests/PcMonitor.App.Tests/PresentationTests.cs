using PcMonitor.App.ViewModels;

namespace PcMonitor.App.Tests;

public class PresentationTests
{
    [Fact]
    public void Formats_carry_units_and_dash_for_missing()
    {
        Assert.Equal("47 \u00b0C", Fmt.Temp(47.2));
        Assert.Equal("\u2014", Fmt.Temp(null));
        Assert.Equal("\u2014", Fmt.Temp(double.NaN));
        Assert.Equal("1240 rpm", Fmt.Rpm(1240));
        Assert.Equal("4.61 GHz", Fmt.Clock(4610));
        Assert.Equal("800 MHz", Fmt.Clock(800));
        Assert.Equal("62%", Fmt.Pct(62));
    }

    [Fact]
    public void Chart_window_keeps_five_minutes()
    {
        var w = new ChartWindow();
        var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        for (var s = 0; s <= 400; s++) w.Add(t0.AddSeconds(s), 40, null);
        Assert.Equal(301, w.Count);
        var (x, _, gpu) = w.Series(t0.AddSeconds(400));
        Assert.Equal(-5, x[0], 6);
        Assert.Equal(0, x[^1], 6);
        Assert.True(double.IsNaN(gpu[0]));
    }

    [Theory]
    [InlineData("Normal", false, true, "Normal \u00b7 hottest is CPU at 47 \u00b0C, 13 \u00b0C below the 60 \u00b0C trigger")]
    [InlineData("Normal", true, true, "Dry run \u00b7 Normal \u00b7 hottest is CPU at 47 \u00b0C, 13 \u00b0C below the 60 \u00b0C trigger")]
    [InlineData("Normal", false, false, "Monitor only \u00b7 hottest is CPU at 47 \u00b0C, 13 \u00b0C below the 60 \u00b0C trigger")]
    [InlineData("Idle", false, true, "Quiet idle \u00b7 case fans stopped, CPU fan at its lowest stable speed")]
    [InlineData("Safety 100%", false, true, "Safety \u00b7 all fans at 100% until both are below 57 \u00b0C")]
    public void Finding_line(string mode, bool dry, bool prof, string expected) =>
        Assert.Equal(expected, Finding.Text(mode, dry, 47, 41, 60, 57, true, prof));

    [Fact]
    public void Finding_line_variants()
    {
        Assert.Equal("Quiet idle \u00b7 all fans at their lowest stable speed", Finding.Text("Idle", false, 40, 40, 60, 57, false, true));
        Assert.Equal("Normal \u00b7 hottest is GPU at 52 \u00b0C, 8 \u00b0C below the 60 \u00b0C trigger", Finding.Text("Normal", false, 47, 52, 60, 57, true, true));
        Assert.Equal("Normal \u00b7 no temperature reading", Finding.Text("Normal", false, null, null, 60, 57, true, true));
    }
}
