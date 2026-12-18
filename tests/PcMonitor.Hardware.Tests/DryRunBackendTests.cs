using PcMonitor.Core.Hardware;
using PcMonitor.Core.Tests;
using PcMonitor.Hardware;

namespace PcMonitor.Hardware.Tests;

public class DryRunBackendTests
{
    static (FakeBackend inner, DryRunBackend dry, List<string> log) Make()
    {
        var inner = new FakeBackend(new[] { new FanChannel("f1", "Fan #1", FanKind.Motherboard, true) });
        var log = new List<string>();
        return (inner, new DryRunBackend(inner, log.Add), log);
    }

    [Fact]
    public void ForwardsFansAndRead()
    {
        var (inner, dry, _) = Make();
        Assert.Same(inner.Fans, dry.Fans);
        Assert.Same(inner.Snapshot, dry.Read());
    }

    [Fact]
    public void SetDutyAndRestoreOnlyLog()
    {
        var (inner, dry, log) = Make();
        dry.SetDuty("f1", 55);
        dry.RestoreDefault("f1");
        Assert.Empty(inner.SetDutyCalls);
        Assert.Empty(inner.RestoreDefaultCalls);
        Assert.Equal(2, log.Count);
        Assert.Contains("f1", log[0]);
        Assert.Contains("55", log[0]);
    }
}

public class LhmPairingTests
{
    [Theory]
    [InlineData("/lpc/nct6798d/0/control/1", "/lpc/nct6798d/0/fan/1")]
    [InlineData("/gpu-nvidia/0/control/0", "/gpu-nvidia/0/fan/0")]
    public void RpmIdPairsBySameHardwareAndIndex(string control, string expected)
        => Assert.Equal(expected, LhmBackend.RpmIdFor(control));

    [Fact]
    public void RpmIdNullWhenNotControl() => Assert.Null(LhmBackend.RpmIdFor("/lpc/x/0/temperature/1"));
}

public class ClampDutyTests
{
    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void NonFiniteThrows(double v) => Assert.Throws<ArgumentOutOfRangeException>(() => LhmBackend.ClampDuty(v));

    [Theory]
    [InlineData(-5, 0)]
    [InlineData(150, 100)]
    [InlineData(42.5, 42.5)]
    public void ClampsFinite(double v, double expected) => Assert.Equal(expected, LhmBackend.ClampDuty(v));
}

public class DryRunBoostBackendTests
{
    [Fact]
    public void WritesOnlyLog()
    {
        var inner = new PcMonitor.Core.Tests.FakeBoostBackend();
        var log = new List<string>();
        var dry = new DryRunBoostBackend(inner, log.Add);
        dry.SetGpu(100, 500, 212_000); dry.SetPowerPlan("x"); dry.SetPriority(1, System.Diagnostics.ProcessPriorityClass.High);
        Assert.Empty(inner.Calls);
        Assert.Equal(3, log.Count);
        Assert.Same(inner.Gpu, dry.ReadGpu());
    }
}
