using PcMonitor.Core.Calibration;
using PcMonitor.Core.Control;
using PcMonitor.Core.Hardware;
using PcMonitor.Core.Llm;

namespace PcMonitor.Core.Tests.Llm;

public class LiveGemmaTests
{
    [Fact, Trait("Category", "Live")]
    public async Task RealGemmaReturnsParsableCurves()
    {
        if (Environment.GetEnvironmentVariable("PCMON_LIVE") != "1") return; // skipped unless PCMON_LIVE=1

        var t0 = DateTime.UtcNow;
        SensorSnapshot S(int s, double c, double g) => new(t0.AddSeconds(s), c, g, null, null, null, null,
            new Dictionary<string, double?>(), new Dictionary<string, double?>());
        var load = new LoadTestResult(TimeSpan.FromSeconds(120), false, null,
            new[] { S(0, 34, 38), S(60, 72, 61), S(100, 79, 67), S(120, 78, 66) });
        var tests = new[]
        {
            new FanTestResult("cpu_fan", 25, 1900, false, new[] { new RpmStep(25, 650), new RpmStep(100, 1900) }),
            new FanTestResult("aio_pump", 40, 2800, false, new[] { new RpmStep(40, 1500), new RpmStep(100, 2800) }),
            new FanTestResult("case_fan", 20, 1400, false, new[] { new RpmStep(20, 450), new RpmStep(100, 1400) }),
            new FanTestResult("gpu0", 30, 3100, false, new[] { new RpmStep(30, 900), new RpmStep(100, 3100) }),
        };
        var sources = new Dictionary<string, FanSource>
        { ["cpu_fan"] = FanSource.Cpu, ["aio_pump"] = FanSource.Cpu, ["case_fan"] = FanSource.MaxCpuGpu, ["gpu0"] = FanSource.Gpu };

        var prompt = PromptBuilder.Build(LiveFans.Fans, tests, load, sources, 60);
        var client = new OllamaClient(new HttpClient(), "http://localhost:11434", "gemma4:12b");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var raw = await client.GenerateAsync(prompt, ReplyParser.Schema, default);
        Console.WriteLine($"Gemma latency {sw.Elapsed.TotalSeconds:F1} s");

        var dir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Llm", "replies"));
        File.WriteAllText(Path.Combine(dir, "real-gemma.json"), raw);
        Assert.NotNull(ReplyParser.Parse(raw, LiveFans.Fans).Reply);
    }
}
