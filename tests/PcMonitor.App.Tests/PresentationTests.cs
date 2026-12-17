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
    [InlineData(true, true, true, "Safety override: fans 100%")]
    [InlineData(false, true, true, "Dry run")]
    [InlineData(false, false, true, "Control active")]
    [InlineData(false, false, false, "Monitor only")]
    public void Pill_choice(bool ov, bool dry, bool prof, string expected) =>
        Assert.Equal(expected, StatusPill.Choose(ov, dry, prof));
}
