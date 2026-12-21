using PcMonitor.Core.Control;
using PcMonitor.Core.Curves;
using PcMonitor.Core.Hardware;
using PcMonitor.Core.Profiles;

namespace PcMonitor.Core.Tests;

public class DutyPlannerTests
{
    private static readonly SafetyState Ok = new(false, false, false);
    private static FanChannel Fan(string id, string name = "Fan", bool ctl = true) => new(id, name, FanKind.Motherboard, ctl);
    private static FanCurve Lin => new(new[] { new CurvePoint(30, 20), new CurvePoint(60, 100) });
    private static Profile P(params (string id, FanSource s)[] f) =>
        new(DateTime.UtcNow, "m", f.Select(x => new FanProfileEntry(x.id, Lin, x.s, 20, "")).ToList());

    private static IReadOnlyDictionary<string, double> Run(Profile p, FanChannel[] fans, double cpu, double gpu,
        SafetyState s, out IReadOnlyList<string> w) => DutyPlanner.Compute(p, fans, cpu, gpu, s, out w);

    [Fact]
    public void Cpu_source_uses_cpu_temp_and_gpu_source_uses_gpu_temp()
    {
        var d = Run(P(("a", FanSource.Cpu), ("b", FanSource.Gpu)), new[] { Fan("a"), Fan("b") }, 30, 60, Ok, out _);
        Assert.Equal(20, d["a"]);
        Assert.Equal(100, d["b"]);
    }

    [Fact]
    public void An_on_off_fan_outside_the_profile_gets_no_warning_and_still_goes_to_100_when_hot()
    {
        var sw = new FanChannel("sw", "Laptop Fan", FanKind.Motherboard, true, OnOff: true);
        var d = Run(P(), new[] { sw }, 40, 40, Ok, out var w);
        Assert.Empty(w);
        Assert.True(d["sw"] < 100);
        Assert.Equal(100, Run(P(), new[] { sw }, 40, 40, new SafetyState(true, false, false), out _)["sw"]);
    }

    [Fact]
    public void Max_source_takes_the_higher_evaluation()
    {
        var d = Run(P(("a", FanSource.MaxCpuGpu)), new[] { Fan("a") }, 30, 45, Ok, out _);
        Assert.Equal(60, d["a"], 6);
    }

    [Fact]
    public void CpuHot_forces_every_fan_whatever_its_source()
    {
        var d = Run(P(("a", FanSource.Cpu), ("b", FanSource.Gpu), ("c", FanSource.MaxCpuGpu)),
            new[] { Fan("a"), Fan("b"), Fan("c") }, 30, 30, new SafetyState(true, false, false), out _);
        Assert.Equal(100, d["a"]); Assert.Equal(100, d["b"]); Assert.Equal(100, d["c"]);
    }

    [Fact]
    public void GpuHot_forces_every_fan_whatever_its_source()
    {
        var d = Run(P(("a", FanSource.Cpu), ("b", FanSource.Gpu), ("c", FanSource.MaxCpuGpu)),
            new[] { Fan("a"), Fan("b"), Fan("c") }, 30, 30, new SafetyState(false, true, false), out _);
        Assert.Equal(100, d["a"]); Assert.Equal(100, d["b"]); Assert.Equal(100, d["c"]);
    }

    [Fact]
    public void Cpu_fan_overridden_to_gpu_source_still_goes_100_when_cpu_hits_61()
    {
        var safety = new SafetyOverride();
        var st = safety.Update(61, 30, DateTime.UtcNow);
        var d = Run(P(("a", FanSource.Gpu)), new[] { Fan("a", "CPU Fan") }, 61, 30, st, out _);
        Assert.Equal(100, d["a"]);
    }

    [Fact]
    public void SensorLost_forces_all_controllable_fans_and_skips_others()
    {
        var d = Run(P(("a", FanSource.Cpu)), new[] { Fan("a"), Fan("x", ctl: false), Fan("n") }, 30, 30,
            new SafetyState(false, false, true), out _);
        Assert.Equal(100, d["a"]); Assert.Equal(100, d["n"]);
        Assert.DoesNotContain("x", d.Keys);
    }

    [Fact]
    public void Fan_missing_from_profile_gets_safe_default_and_warning()
    {
        var d = Run(P(), new[] { Fan("n", "CPU Fan") }, 30, 30, Ok, out var w);
        Assert.Equal(30, d["n"]);
        Assert.Contains(w, m => m.Contains("CPU Fan"));
    }

    [Fact]
    public void Default_source_is_cpu_only_for_cpu_named_fans()
    {
        Assert.Equal(FanSource.Cpu, DutyPlanner.DefaultSource(Fan("a", "CPU Fan")));
        Assert.Equal(FanSource.MaxCpuGpu, DutyPlanner.DefaultSource(Fan("b", "Case Fan #1")));
        Assert.Equal(FanSource.MaxCpuGpu, DutyPlanner.DefaultSource(new FanChannel("g", "GPU Fan 1", FanKind.Gpu, true)));
    }
}
