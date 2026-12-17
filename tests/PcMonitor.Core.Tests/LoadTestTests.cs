using PcMonitor.Core.Calibration;
using PcMonitor.Core.Hardware;

namespace PcMonitor.Core.Tests;

public class LoadTestTests
{
    private sealed class Burner : ICpuBurner
    {
        public int Starts, Stops;
        public void Start() => Starts++;
        public void Stop() => Stops++;
    }

    private static readonly FanChannel A = new("a", "A", FanKind.Motherboard, true);
    private static readonly FanChannel Locked = new("l", "L", FanKind.Motherboard, false);

    private static SensorSnapshot Snap(double? cpu, double? gpu) =>
        new(DateTime.UtcNow, cpu, gpu, null, null, null, null, new Dictionary<string, double?>(), new Dictionary<string, double?>());

    private static LoadTest Make() => new((_, _) => Task.CompletedTask);

    [Fact]
    public async Task Completes_with_one_sample_per_second_and_fans_at_100()
    {
        var hw = new FakeBackend(new[] { A, Locked }) { Snapshot = Snap(60, 50) };
        var b = new Burner();
        var r = await Make().RunAsync(hw, b, TimeSpan.FromSeconds(5), null, default);
        Assert.False(r.Aborted);
        Assert.Equal(5, r.Samples.Count);
        Assert.Equal(TimeSpan.FromSeconds(5), r.Duration);
        Assert.Equal(new[] { ("a", 100.0) }, hw.SetDutyCalls);
        Assert.Equal((1, 1), (b.Starts, b.Stops));
    }

    [Theory]
    [InlineData(90, 50, "CPU")]
    [InlineData(60, 83, "GPU")]
    public async Task Aborts_on_temperature_limit(double cpu, double gpu, string who)
    {
        var hw = new FakeBackend(new[] { A }) { Snapshot = Snap(cpu, gpu) };
        var b = new Burner();
        var r = await Make().RunAsync(hw, b, TimeSpan.FromSeconds(5), null, default);
        Assert.True(r.Aborted);
        Assert.Contains(who, r.AbortReason);
        Assert.Equal(1, b.Stops);
    }

    [Fact]
    public async Task Burner_stopped_on_cancellation()
    {
        var hw = new FakeBackend(new[] { A }) { Snapshot = Snap(60, 50) };
        var b = new Burner();
        using var cts = new CancellationTokenSource();
        var test = new LoadTest((_, _) => { cts.Cancel(); cts.Token.ThrowIfCancellationRequested(); return Task.CompletedTask; });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => test.RunAsync(hw, b, TimeSpan.FromSeconds(5), null, cts.Token));
        Assert.Equal(1, b.Stops);
    }

    [Fact]
    public async Task Burner_stopped_when_start_throws()
    {
        var hw = new FakeBackend(new[] { A }) { Snapshot = Snap(60, 50) };
        var b = new ThrowingBurner();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Make().RunAsync(hw, b, TimeSpan.FromSeconds(5), null, default));
        Assert.Equal(1, b.Stops);
    }

    private sealed class ThrowingBurner : ICpuBurner
    {
        public int Stops;
        public void Start() => throw new InvalidOperationException("boom");
        public void Stop() => Stops++;
    }

    [Fact]
    public async Task Aborts_when_cpu_sensor_lost_for_more_than_3_samples()
    {
        var hw = new FakeBackend(new[] { A }) { Snapshot = Snap(double.NaN, 50) };
        var r = await Make().RunAsync(hw, new Burner(), TimeSpan.FromSeconds(10), null, default);
        Assert.True(r.Aborted);
        Assert.Contains("CPU sensor lost", r.AbortReason);
        Assert.Equal(4, r.Samples.Count);
    }

    [Fact]
    public async Task Short_cpu_sensor_dropout_does_not_abort()
    {
        var hw = new FakeBackend(new[] { A }) { ReadFn = i => Snap(i is 1 or 2 or 3 ? null : 60, 50) };
        var r = await Make().RunAsync(hw, new Burner(), TimeSpan.FromSeconds(8), null, default);
        Assert.False(r.Aborted);
    }
}
