using PcMonitor.Core.Control;

namespace PcMonitor.Core.Tests;

public class SafetyOverrideTests
{
    private static readonly DateTime T0 = new(2026, 12, 17, 12, 0, 0, DateTimeKind.Utc);

    private static SafetyOverride Make() => new();

    [Fact]
    public void Cpu_is_not_hot_just_below_trigger()
    {
        Assert.False(Make().Update(59.9, null, T0).CpuHot);
    }

    [Fact]
    public void Cpu_becomes_hot_at_trigger_and_stays_hot_until_below_release()
    {
        var safety = Make();
        Assert.True(safety.Update(60.0, null, T0).CpuHot);
        Assert.True(safety.Update(58, null, T0).CpuHot);
        Assert.False(safety.Update(56.9, null, T0).CpuHot);
    }

    [Fact]
    public void Gpu_becomes_hot_at_trigger_and_releases_below_release()
    {
        var safety = Make();
        Assert.False(safety.Update(null, 59.9, T0).GpuHot);
        Assert.True(safety.Update(null, 60.0, T0).GpuHot);
        Assert.True(safety.Update(null, 58, T0).GpuHot);
        Assert.False(safety.Update(null, 56.9, T0).GpuHot);
    }

    [Fact]
    public void Missing_readings_do_not_change_hot_latch()
    {
        var safety = Make();
        safety.Update(61, 61, T0);
        var state = safety.Update(null, double.NaN, T0.AddSeconds(1));
        Assert.True(state.CpuHot);
        Assert.True(state.GpuHot);
    }

    [Fact]
    public void Sensor_missing_for_2_seconds_is_not_lost()
    {
        var safety = Make();
        safety.Update(null, 50, T0);
        Assert.False(safety.Update(null, 50, T0.AddSeconds(2)).SensorLost);
    }

    [Fact]
    public void Sensor_missing_for_3_1_seconds_is_lost()
    {
        var safety = Make();
        safety.Update(double.NaN, 50, T0);
        Assert.True(safety.Update(double.NaN, 50, T0.AddSeconds(3.1)).SensorLost);
    }

    [Fact]
    public void Valid_reading_resets_loss_timer()
    {
        var safety = Make();
        safety.Update(null, 50, T0);
        safety.Update(55, 50, T0.AddSeconds(2.5));
        safety.Update(null, 50, T0.AddSeconds(5));
        Assert.False(safety.Update(null, 50, T0.AddSeconds(7)).SensorLost);
    }

    [Fact]
    public void Gpu_loss_timer_is_independent_of_cpu_readings()
    {
        var safety = Make();
        safety.Update(55, null, T0);
        safety.Update(55, double.NaN, T0.AddSeconds(2));
        Assert.True(safety.Update(55, null, T0.AddSeconds(3.1)).SensorLost);
    }
}
