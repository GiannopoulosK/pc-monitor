using Microsoft.Extensions.Time.Testing;
using PcMonitor.Core.Control;
using PcMonitor.Core.Curves;
using PcMonitor.Core.Hardware;
using PcMonitor.Core.Profiles;

namespace PcMonitor.Core.Tests;

public class ControlLoopTests : IDisposable
{
    private static readonly FanChannel F = new("f", "Case Fan", FanKind.Motherboard, true);
    private static readonly FanChannel Locked = new("l", "Locked", FanKind.Motherboard, false);
    private readonly string _hb = Path.Combine(Path.GetTempPath(), "pcmon-hb-" + Guid.NewGuid());
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));

    public void Dispose() { if (File.Exists(_hb)) File.Delete(_hb); }

    private static SensorSnapshot Snap(double? cpu, double? gpu = 40) =>
        new(DateTime.UtcNow, cpu, gpu, null, null, null, null, new Dictionary<string, double?>(), new Dictionary<string, double?>());

    private static Profile Prof() => new(DateTime.UtcNow, "m", new[]
    {
        new FanProfileEntry("f", new FanCurve(new[] { new CurvePoint(30, 30), new CurvePoint(60, 100) }), FanSource.Cpu, 30, ""),
    });

    private ControlLoop Make(FakeBackend hw, Profile? p, List<string>? log = null) =>
        new(hw, () => p, () => new Settings(), _hb, _time, log is null ? null : log.Add);

    [Fact]
    public void Tick_writes_duty_heartbeat_and_raises_event()
    {
        var hw = new FakeBackend(new[] { F, Locked }) { Snapshot = Snap(30) };
        using var loop = Make(hw, Prof());
        var ticks = 0;
        loop.Ticked += (_, d) => { ticks++; Assert.Equal(30, d["f"]); };
        loop.TickOnce();
        Assert.Equal(new[] { ("f", 30.0) }, hw.SetDutyCalls);
        Assert.Equal(_time.GetUtcNow().UtcTicks.ToString(), File.ReadAllText(_hb));
        Assert.Equal(1, ticks);
    }

    [Fact]
    public void Timer_ticks_each_second()
    {
        var hw = new FakeBackend(new[] { F }) { Snapshot = Snap(30) };
        using var loop = Make(hw, Prof());
        loop.Start();
        _time.Advance(TimeSpan.FromSeconds(3));
        Assert.Equal(3, hw.SetDutyCalls.Count);
    }

    [Fact]
    public void Cpu_at_trigger_gives_100_same_tick_unsmoothed()
    {
        var hw = new FakeBackend(new[] { F }) { ReadFn = i => Snap(i < 4 ? 30 : 60) };
        using var loop = Make(hw, Prof());
        for (var i = 0; i < 5; i++) { loop.TickOnce(); _time.Advance(TimeSpan.FromSeconds(1)); }
        Assert.Equal(100, hw.SetDutyCalls[^1].Pct);
        Assert.Equal(30, hw.SetDutyCalls[0].Pct);
    }

    [Fact]
    public void Temps_are_smoothed_over_5_seconds()
    {
        var hw = new FakeBackend(new[] { F }) { ReadFn = i => Snap(i < 4 ? 30 : 50) };
        using var loop = Make(hw, Prof());
        for (var i = 0; i < 5; i++) { loop.TickOnce(); _time.Advance(TimeSpan.FromSeconds(1)); }
        // avg (4*30+50)/5 = 34 -> 30 + 4/30*70
        Assert.Equal(30 + 4.0 / 30 * 70, hw.SetDutyCalls[^1].Pct, 6);
    }

    [Fact]
    public void Null_profile_uses_safe_default_curves()
    {
        var hw = new FakeBackend(new[] { F }) { Snapshot = Snap(30, 30) };
        using var loop = Make(hw, null);
        loop.TickOnce();
        Assert.Equal(FanCurve.SafeDefault(30).Evaluate(30), hw.SetDutyCalls[0].Pct);
    }

    [Fact]
    public void Exception_in_tick_sets_all_fans_100_and_logs_and_continues()
    {
        var hw = new FakeBackend(new[] { F }) { ReadFn = i => i == 0 ? throw new InvalidOperationException("sensor boom") : Snap(30) };
        var log = new List<string>();
        using var loop = Make(hw, Prof(), log);
        loop.TickOnce();
        Assert.Equal(new[] { ("f", 100.0) }, hw.SetDutyCalls);
        Assert.Contains(log, l => l.Contains("sensor boom"));
        loop.TickOnce();
        Assert.Equal(30, hw.SetDutyCalls[^1].Pct);
    }

    [Fact]
    public void Dispose_restores_defaults_for_controllable_fans_and_stops_timer()
    {
        var hw = new FakeBackend(new[] { F, Locked }) { Snapshot = Snap(30) };
        var loop = Make(hw, Prof());
        loop.Start();
        loop.Dispose();
        Assert.Equal(new[] { "f" }, hw.RestoreDefaultCalls);
        _time.Advance(TimeSpan.FromSeconds(5));
        Assert.Empty(hw.SetDutyCalls);
    }
}
