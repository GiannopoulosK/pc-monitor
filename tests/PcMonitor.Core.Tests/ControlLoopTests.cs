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
    public void Fan_missing_from_profile_is_exposed_as_warning()
    {
        var hw = new FakeBackend(new[] { F }) { Snapshot = Snap(30) };
        using var loop = Make(hw, new Profile(DateTime.UtcNow, "m", Array.Empty<FanProfileEntry>()));
        IReadOnlyList<string>? seen = null;
        loop.Ticked += (_, _) => seen = loop.Warnings;
        loop.TickOnce();
        Assert.Contains(seen!, w => w.Contains("Case Fan"));
    }

    [Fact]
    public void Suspended_tick_only_writes_heartbeat_until_resumed()
    {
        var hw = new FakeBackend(new[] { F }) { Snapshot = Snap(30) };
        using var loop = Make(hw, Prof());
        var ticks = 0;
        loop.Ticked += (_, _) => ticks++;
        loop.Suspend();
        loop.TickOnce();
        Assert.Empty(hw.SetDutyCalls);
        Assert.Equal(0, ticks);
        Assert.Equal(_time.GetUtcNow().UtcTicks.ToString(), File.ReadAllText(_hb));
        loop.Resume();
        loop.TickOnce();
        Assert.Single(hw.SetDutyCalls);
    }

    [Fact]
    public void Suspend_waits_for_in_flight_tick()
    {
        var entered = new ManualResetEventSlim();
        var release = new ManualResetEventSlim();
        var hw = new FakeBackend(new[] { F }) { ReadFn = _ => { entered.Set(); release.Wait(); return Snap(30); } };
        using var loop = Make(hw, Prof());
        var tick = Task.Run(loop.TickOnce);
        Assert.True(entered.Wait(5000));
        var suspend = Task.Run(loop.Suspend);
        Assert.False(suspend.Wait(200));   // blocked behind the tick
        release.Set();
        Assert.True(suspend.Wait(5000));
        tick.Wait();
        Assert.Single(hw.SetDutyCalls);    // the tick's write landed before Suspend returned
        loop.TickOnce();
        Assert.Single(hw.SetDutyCalls);    // nothing after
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

    [Fact]
    public void Queued_timer_tick_after_stop_does_nothing()
    {
        var hw = new FakeBackend(new[] { F }) { Snapshot = Snap(30) };
        var loop = Make(hw, Prof());
        loop.Start();
        loop.Stop();
        loop.TimerTick();
        Assert.Empty(hw.SetDutyCalls);
        loop.Start();
        loop.TimerTick();
        Assert.Single(hw.SetDutyCalls);
        loop.Dispose();
    }

    [Fact]
    public void Heartbeat_failure_does_not_force_100()
    {
        var hw = new FakeBackend(new[] { F }) { Snapshot = Snap(30) };
        var log = new List<string>();
        using var loop = new ControlLoop(hw, Prof, () => new Settings(),
            Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString(), "hb"), _time, log.Add);
        loop.TickOnce();
        Assert.Equal(new[] { ("f", 30.0) }, hw.SetDutyCalls);
        Assert.Contains(log, l => l.Contains("Heartbeat"));
    }

    [Fact]
    public void Throwing_ticked_handler_does_not_break_loop()
    {
        var hw = new FakeBackend(new[] { F }) { Snapshot = Snap(30) };
        var log = new List<string>();
        using var loop = Make(hw, Prof(), log);
        loop.Ticked += (_, _) => throw new InvalidOperationException("ui boom");
        loop.TickOnce();
        loop.TickOnce();
        Assert.Equal(new[] { ("f", 30.0), ("f", 30.0) }, hw.SetDutyCalls);
        Assert.Contains(log, l => l.Contains("ui boom"));
    }

    [Fact]
    public void Silent_stops_fans_until_the_trigger_then_returns_to_standard()
    {
        var hw = new FakeBackend(new[] { F, Locked }) { Snapshot = Snap(45) };
        using var loop = Make(hw, Prof());
        loop.Manual = FanMode.Silent;
        loop.TickOnce();
        Assert.Equal(("f", 0.0), hw.SetDutyCalls[^1]);
        Assert.Equal("Silent", loop.Mode);
        hw.Snapshot = Snap(65);
        loop.TickOnce();
        Assert.Equal(("f", 100.0), hw.SetDutyCalls[^1]);
        Assert.Equal(FanMode.Standard, loop.Manual);
    }

    [Fact]
    public void A_fan_can_have_its_own_mode_and_the_safety_rule_still_wins()
    {
        var hw = new FakeBackend(new[] { F }) { Snapshot = Snap(45) };
        using var loop = Make(hw, Prof());
        loop.PerFan["f"] = FanMode.Full;
        loop.TickOnce();
        Assert.Equal(("f", 100.0), hw.SetDutyCalls[^1]);
        loop.PerFan["f"] = FanMode.Silent;
        loop.TickOnce();
        Assert.Equal(("f", 0.0), hw.SetDutyCalls[^1]);
        hw.Snapshot = Snap(65);
        loop.TickOnce();
        Assert.Equal(("f", 100.0), hw.SetDutyCalls[^1]);
        Assert.False(loop.PerFan.ContainsKey("f"));
    }

    [Fact]
    public void Full_runs_100_until_both_are_below_27_then_returns_to_standard()
    {
        var hw = new FakeBackend(new[] { F }) { Snapshot = Snap(40, 30) };
        using var loop = Make(hw, Prof());
        loop.Manual = FanMode.Full;
        loop.TickOnce();
        Assert.Equal(("f", 100.0), hw.SetDutyCalls[^1]);
        Assert.Equal(FanMode.Full, loop.Manual);
        hw.Snapshot = Snap(26, 25);
        loop.TickOnce();
        Assert.Equal(FanMode.Standard, loop.Manual);
        Assert.Equal("Normal", loop.Mode);
    }
}
