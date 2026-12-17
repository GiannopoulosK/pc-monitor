using PcMonitor.Core.Calibration;
using PcMonitor.Core.Hardware;

namespace PcMonitor.Core.Tests;

public class FanTestTests
{
    private static readonly FanChannel A = new("a", "A", FanKind.Motherboard, true);
    private static readonly FanChannel B = new("b", "B", FanKind.Motherboard, true);

    private static FakeBackend Hw(params FanChannel[] fans) => new(fans)
    {
        Snapshot = new(DateTime.UtcNow, 40, 40, null, null, null, null, new Dictionary<string, double?>(), new Dictionary<string, double?>()),
    };

    private static FanTest Make() => new((_, _) => Task.CompletedTask);

    [Fact]
    public async Task Fan_that_spins_from_25_percent_gets_stall_30()
    {
        var hw = Hw(A); hw.RpmForDuty = (_, d) => d >= 25 ? d * 20 : 0;
        var r = await Make().RunAsync(hw, A, null, default);
        Assert.Equal(30, r.StallDutyPct);
        Assert.False(r.FixedSpeed);
        Assert.Equal(2000, r.MaxRpm);
        Assert.Equal(10, r.Steps.Count);
        Assert.Equal(100, hw.SetDutyCalls[^1].Pct);
    }

    [Fact]
    public async Task Fan_spinning_at_lowest_step_gets_stall_15()
    {
        var hw = Hw(A); hw.RpmForDuty = (_, d) => d * 20;
        Assert.Equal(15, (await Make().RunAsync(hw, A, null, default)).StallDutyPct);
    }

    [Fact]
    public async Task Fan_that_never_spins_gets_stall_100()
    {
        var hw = Hw(A); hw.RpmForDuty = (_, _) => 0;
        var r = await Make().RunAsync(hw, A, null, default);
        Assert.Equal(100, r.StallDutyPct);
        Assert.False(r.FixedSpeed);
    }

    [Fact]
    public async Task Fixed_speed_fan_is_detected()
    {
        var hw = Hw(A); hw.RpmForDuty = (_, d) => 1000 + d;
        Assert.True((await Make().RunAsync(hw, A, null, default)).FixedSpeed);
    }

    [Fact]
    public async Task Other_controllable_fans_stay_at_100_during_test()
    {
        var hw = Hw(A, B); hw.RpmForDuty = (_, d) => d * 20;
        await Make().RunAsync(hw, A, null, default);
        Assert.All(hw.SetDutyCalls.Where(c => c.FanId == "b"), c => Assert.Equal(100, c.Pct));
        Assert.Contains(hw.SetDutyCalls, c => c.FanId == "b");
    }

    [Fact]
    public async Task Cancellation_sets_all_fans_100_and_rethrows()
    {
        var hw = Hw(A, B); hw.RpmForDuty = (_, d) => d * 20;
        using var cts = new CancellationTokenSource();
        var n = 0;
        var test = new FanTest((_, _) => { if (++n == 3) cts.Cancel(); cts.Token.ThrowIfCancellationRequested(); return Task.CompletedTask; });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => test.RunAsync(hw, A, null, cts.Token));
        Assert.Equal(100, hw.CurrentDuty["a"]);
        Assert.Equal(100, hw.CurrentDuty["b"]);
    }

    [Fact]
    public async Task Cpu_at_trigger_mid_test_sets_all_fans_100_and_aborts()
    {
        var hw = Hw(A, B);
        hw.ReadFn = i => hw.Snapshot with { CpuTempC = i < 6 ? 45 : 61, FanRpm = new Dictionary<string, double?> { ["a"] = 1000 } };
        var ex = await Assert.ThrowsAsync<FanTestAbortedException>(() => Make().RunAsync(hw, A, null, default));
        Assert.Contains("CPU reached 60", ex.Message);
        Assert.Equal(100, hw.CurrentDuty["a"]);
        Assert.Equal(100, hw.CurrentDuty["b"]);
    }

    [Fact]
    public async Task Missing_cpu_temp_aborts_with_all_fans_100()
    {
        var hw = Hw(A);
        hw.Snapshot = hw.Snapshot with { CpuTempC = null };
        await Assert.ThrowsAsync<FanTestAbortedException>(() => Make().RunAsync(hw, A, null, default));
        Assert.Equal(100, hw.CurrentDuty["a"]);
    }
}
