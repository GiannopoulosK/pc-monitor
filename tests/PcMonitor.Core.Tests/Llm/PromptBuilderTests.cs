using PcMonitor.Core.Calibration;
using PcMonitor.Core.Control;
using PcMonitor.Core.Hardware;
using PcMonitor.Core.Llm;

namespace PcMonitor.Core.Tests.Llm;

public class PromptBuilderTests
{
    static readonly FanChannel[] Fans =
    {
        new("cpu_fan", "CPU Fan", FanKind.Motherboard, true),
        new("aio_pump", "AIO_PUMP", FanKind.Motherboard, true),
        new("gpu0", "GPU Fan", FanKind.Gpu, true),
        new("fixed1", "Fixed Fan", FanKind.Motherboard, false),
    };

    static SensorSnapshot Snap(DateTime t, double cpu, double gpu) => new(t, cpu, gpu, null, null, null, null,
        new Dictionary<string, double?>(), new Dictionary<string, double?>());

    static string Build()
    {
        var t0 = DateTime.UtcNow;
        var samples = new List<SensorSnapshot>
        {
            Snap(t0, 35, 40), Snap(t0.AddSeconds(60), 70, 60), Snap(t0.AddSeconds(100), 78, 66), Snap(t0.AddSeconds(120), 77, 65),
        };
        var load = new LoadTestResult(TimeSpan.FromSeconds(120), false, null, samples);
        var tests = new[]
        {
            new FanTestResult("cpu_fan", 22, 1800, false, new[] { new RpmStep(22, 600), new RpmStep(100, 1800) }),
            new FanTestResult("aio_pump", 40, 2800, false, Array.Empty<RpmStep>()),
            new FanTestResult("gpu0", 30, 3000, false, Array.Empty<RpmStep>()),
            new FanTestResult("fixed1", 100, 1200, true, Array.Empty<RpmStep>()),
        };
        var sources = new Dictionary<string, FanSource> { ["cpu_fan"] = FanSource.Cpu, ["aio_pump"] = FanSource.Cpu, ["gpu0"] = FanSource.Gpu };
        return PromptBuilder.Build(Fans, tests, load, sources, 60);
    }

    [Fact]
    public void ListsControllableFansWithIdAndName()
    {
        var p = Build();
        Assert.Contains("cpu_fan", p); Assert.Contains("CPU Fan", p);
        Assert.Contains("gpu0", p); Assert.Contains("GPU Fan", p);
        Assert.DoesNotContain("fixed1", p);
    }

    [Fact]
    public void LabelsPumpAsCaseFan() => Assert.Contains("case fan (on AIO_PUMP header)", Build());

    [Fact]
    public void IncludesStallDutyPlateauAndRules()
    {
        var p = Build();
        Assert.Contains("stall duty 22", p);
        Assert.Contains("plateau CPU 78", p);
        Assert.Contains("plateau GPU 66", p);
        Assert.Contains("idle CPU 35", p);
        Assert.Contains("100% at or before 60 °C", p);
        Assert.Contains("aborted: no", p);
    }
}
