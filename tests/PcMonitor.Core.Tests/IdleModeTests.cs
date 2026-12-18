using Microsoft.Extensions.Time.Testing;
using PcMonitor.Core.Control;
using PcMonitor.Core.Curves;
using PcMonitor.Core.Hardware;
using PcMonitor.Core.Profiles;

namespace PcMonitor.Core.Tests;

public class IdleModeTests : IDisposable
{
    private static readonly FanChannel Cpu = new("cpu", "CPU Fan", FanKind.Motherboard, true);
    private static readonly FanChannel Case = new("case", "Case Fan", FanKind.Motherboard, true);
    private static readonly FanChannel Gpu = new("gpu", "GPU Fan", FanKind.Gpu, true);
    private readonly string _hb = Path.Combine(Path.GetTempPath(), "pcmon-hb-" + Guid.NewGuid());
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
    public void Dispose() { if (File.Exists(_hb)) File.Delete(_hb); }

    private static SensorSnapshot Snap(double cpuT = 35, double load = 10, double? ram = 20) =>
        new(DateTime.UtcNow, cpuT, 35, load, load, null, null, new Dictionary<string, double?>(), new Dictionary<string, double?>(), ram);

    private static Profile Prof() => new(DateTime.UtcNow, "m", new[] { Cpu, Case }.Select(f =>
        new FanProfileEntry(f.Id, new FanCurve(new[] { new CurvePoint(30, 40), new CurvePoint(60, 100) }),
            f == Cpu ? FanSource.Cpu : FanSource.MaxCpuGpu, 20, "")).ToArray());

    private (ControlLoop, FakeBackend, List<string>) Make(Func<SensorSnapshot> snap, Settings? s = null, params FanChannel[] fans)
    {
        var hw = new FakeBackend(fans.Length == 0 ? new[] { Cpu, Case, Gpu } : fans) { ReadFn = _ => snap() };
        var log = new List<string>();
        return (new ControlLoop(hw, Prof, () => s ?? new Settings(), _hb, _time, log.Add), hw, log);
    }

    private static double Last(FakeBackend hw, string id) => hw.SetDutyCalls.Last(c => c.FanId == id).Pct;

    private void Run(ControlLoop l, int seconds) { for (var i = 0; i < seconds; i++) { l.TickOnce(); _time.Advance(TimeSpan.FromSeconds(1)); } }

    [Fact]
    public void Enters_after_60s_not_before()
    {
        var (l, hw, _) = Make(() => Snap());
        Run(l, 59);
        Assert.Equal("Normal", l.Mode);
        Assert.True(Last(hw, "case") > 0);
        Run(l, 2);
        Assert.Equal("Idle", l.Mode);
        Assert.Equal(0, Last(hw, "case"));
        Assert.Equal(0, Last(hw, "gpu"));
        Assert.Equal(25, Last(hw, "cpu"));
    }

    [Fact]
    public void Exits_on_load_40_and_needs_full_hold_again()
    {
        var load = 10.0;
        var (l, hw, _) = Make(() => Snap(load: load));
        Run(l, 61);
        load = 40;
        Run(l, 1);
        Assert.Equal("Normal", l.Mode);
        load = 10;
        Run(l, 30);
        Assert.Equal("Normal", l.Mode);
    }

    [Fact]
    public void Exits_at_48C_but_stays_between_45_and_48()
    {
        var t = 35.0;
        var (l, _, _) = Make(() => Snap(cpuT: t));
        Run(l, 61);
        t = 47; Run(l, 1);
        Assert.Equal("Idle", l.Mode);
        t = 48; Run(l, 1);
        Assert.Equal("Normal", l.Mode);
    }

    [Fact]
    public void Missing_ram_reading_never_idles()
    {
        var (l, _, _) = Make(() => Snap(ram: null));
        Run(l, 120);
        Assert.Equal("Normal", l.Mode);
    }

    [Fact]
    public void No_cpu_fan_keeps_motherboard_fans_at_stall_plus_5_and_logs_once()
    {
        var (l, hw, log) = Make(() => Snap(), null, Case, Gpu);
        Run(l, 65);
        Assert.Equal("Idle", l.Mode);
        Assert.Equal(25, Last(hw, "case"));
        Assert.Equal(1, log.Count(m => m.Contains("no fan named CPU")));
    }

    [Fact]
    public void Safety_beats_idle()
    {
        var t = 35.0;
        var (l, hw, _) = Make(() => Snap(cpuT: t));
        Run(l, 61);
        t = 60; Run(l, 1);
        Assert.Equal("Safety 100%", l.Mode);
        Assert.All(new[] { "cpu", "case", "gpu" }, id => Assert.Equal(100, Last(hw, id)));
    }

    [Fact]
    public void QuietIdle_off_never_idles()
    {
        var (l, _, _) = Make(() => Snap(), new Settings(QuietIdle: false));
        Run(l, 120);
        Assert.Equal("Normal", l.Mode);
    }
}
