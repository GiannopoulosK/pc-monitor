using System.Text.Json;
using PcMonitor.Core.Calibration;
using PcMonitor.Core.Control;
using PcMonitor.Core.Hardware;
using PcMonitor.Core.Llm;
using PcMonitor.Core.Profiles;

namespace PcMonitor.Core.Tests;

public class AutoConfiguratorTests
{
    private sealed class Burner : ICpuBurner { public void Start() { } public void Stop() { } }

    private static readonly FanChannel Cpu = new("cpu", "CPU Fan", FanKind.Motherboard, true);
    private static readonly FanChannel Case = new("case", "Case Fan", FanKind.Motherboard, true);
    private static readonly FanChannel Gpu = new("gpu", "GPU Fan", FanKind.Gpu, true);
    private static readonly FanChannel Locked = new("lock", "Locked", FanKind.Motherboard, false);

    private static SensorSnapshot Snap() =>
        new(DateTime.UtcNow, 50, 45, null, null, null, null, new Dictionary<string, double?>(), new Dictionary<string, double?>());

    private static FakeBackend Hw(params FanChannel[] fans) => new(fans)
    {
        Snapshot = Snap(),
        RpmForDuty = (_, d) => d * 20, // linear: spins down to 200 rpm at 10%
    };

    private static AutoConfigurator Make(FakeBackend hw, Func<string, JsonElement, CancellationToken, Task<string>> gen, Settings? s = null,
        Func<TimeSpan, CancellationToken, Task>? coolDelay = null) =>
        new(hw, new FanTest((_, _) => Task.CompletedTask), new LoadTest((_, _) => Task.CompletedTask),
            new Burner(), gen, s ?? new Settings(), TimeSpan.FromSeconds(3), coolDelay ?? ((_, _) => Task.CompletedTask));

    [Fact]
    public async Task Hot_spike_cools_down_at_100_and_retries_the_fan()
    {
        var hw = Hw(Cpu);
        hw.Snapshot = Snap() with { GpuTempC = 61 };
        var waits = 0;
        var r = await Make(hw, (_, _, _) => Task.FromResult(Reply(("cpu", Good))),
            coolDelay: (_, _) => { waits++; Assert.Equal(100, hw.CurrentDuty["cpu"]); hw.Snapshot = Snap(); return Task.CompletedTask; })
            .RunAsync(null, default);
        Assert.True(r.Ok, r.Error);
        Assert.Equal(1, waits);
    }

    [Fact]
    public async Task On_off_fans_are_left_out_of_the_tests_and_the_profile()
    {
        var hw = Hw(Cpu, new FanChannel("sw", "Laptop Fan", FanKind.Motherboard, true, OnOff: true));
        var r = await Make(hw, (_, _, _) => Task.FromResult(Reply(("cpu", Good)))).RunAsync(null, default);
        Assert.True(r.Ok, r.Error);
        Assert.Equal(["cpu"], r.FanTests.Select(t => t.FanId));
        Assert.Equal(["cpu"], r.Proposed!.Fans.Select(f => f.FanId));
    }

    [Fact]
    public async Task Only_on_off_fans_stop_before_any_test_or_model_call()
    {
        var hw = Hw(new FanChannel("sw", "Laptop Fan", FanKind.Motherboard, true, OnOff: true));
        var asked = false;
        var r = await Make(hw, (_, _, _) => { asked = true; return Task.FromResult(""); }).RunAsync(null, default);
        Assert.False(r.Ok);
        Assert.Contains("full speed and automatic", r.Error);
        Assert.False(asked);
        Assert.Empty(hw.SetDutyCalls);
    }

    private static string Reply(params (string id, string pts)[] curves) =>
        "{\"curves\":[" + string.Join(",", curves.Select(c => $"{{\"fanId\":\"{c.id}\",\"points\":{c.pts},\"reason\":\"r\"}}")) + "]}";

    private const string Good = "[{\"tempC\":30,\"dutyPct\":30},{\"tempC\":60,\"dutyPct\":100}]";

    [Fact]
    public async Task Known_fan_tests_skip_testing_even_when_hot()
    {
        var hw = Hw(Cpu, Case);
        hw.Snapshot = Snap() with { CpuTempC = 61 }; // a fan test would abort here
        var known = new[] { new FanTestResult("cpu", 20, 2000, false, []), new FanTestResult("case", 25, 1500, false, []) };
        var r = await Make(hw, (_, _, _) => Task.FromResult(Reply(("cpu", Good), ("case", Good)))).RunAsync(null, default, known);
        Assert.True(r.Ok, r.Error);
        Assert.Equal(["cpu", "case"], r.Proposed!.Fans.Select(f => f.FanId));
    }

    [Fact]
    public async Task Ollama_failure_gives_readable_error_and_no_profile()
    {
        var hw = Hw(Cpu);
        var r = await Make(hw, (_, _, _) => throw new OllamaException("Ollama is not running")).RunAsync(null, default);
        Assert.False(r.Ok);
        Assert.Null(r.Proposed);
        Assert.Contains("Ollama is not running", r.Error);
    }

    [Fact]
    public async Task Hot_cpu_during_fan_test_fails_with_readable_message_and_fans_100()
    {
        var hw = Hw(Cpu, Case);
        hw.Snapshot = Snap() with { CpuTempC = 61 };
        var r = await Make(hw, (_, _, _) => Task.FromResult("{}")).RunAsync(null, default);
        Assert.False(r.Ok);
        Assert.Null(r.Proposed);
        Assert.Equal("Stopped: CPU reached 60 \u00b0C during the fan test. Let the PC cool and try again.", r.Error);
        Assert.Equal(100, hw.CurrentDuty["cpu"]);
        Assert.Equal(100, hw.CurrentDuty["case"]);
    }

    [Fact]
    public async Task Rejected_reply_gives_error()
    {
        var hw = Hw(Cpu);
        var bad = Reply(("cpu", "[{\"tempC\":30,\"dutyPct\":0.3},{\"tempC\":60,\"dutyPct\":1}]"));
        var r = await Make(hw, (_, _, _) => Task.FromResult(bad)).RunAsync(null, default);
        Assert.False(r.Ok);
        Assert.Null(r.Proposed);
        Assert.False(string.IsNullOrWhiteSpace(r.Error));
    }

    [Fact]
    public async Task Fixed_speed_fan_excluded_with_bios_note()
    {
        var hw = Hw(Cpu, Case);
        hw.RpmForDuty = (id, d) => id == "case" ? 1000 : d * 20;
        var r = await Make(hw, (_, _, _) => Task.FromResult(Reply(("cpu", Good), ("case", Good)))).RunAsync(null, default);
        Assert.True(r.Ok);
        Assert.Single(r.Proposed!.Fans);
        Assert.Equal("cpu", r.Proposed.Fans[0].FanId);
        Assert.Contains(r.Notes, n => n.Contains("Case Fan") && n.Contains("BIOS") && n.Contains("PWM"));
    }

    [Fact]
    public async Task Validator_fixes_and_missing_curve_noted()
    {
        var hw = Hw(Cpu, Case);
        var low = "[{\"tempC\":30,\"dutyPct\":30},{\"tempC\":70,\"dutyPct\":80}]"; // never reaches 100 by 60
        var r = await Make(hw, (_, _, _) => Task.FromResult(Reply(("cpu", low)))).RunAsync(null, default);
        Assert.True(r.Ok);
        Assert.Equal(2, r.Proposed!.Fans.Count);
        Assert.All(r.Proposed.Fans, e => Assert.Equal(100, e.Curve.Evaluate(60)));
        Assert.Contains(r.Notes, n => n.Contains("100"));
        Assert.Contains(r.Notes, n => n.Contains("gemma4:12b gave no curve for Case Fan; safe default used"));
    }

    [Fact]
    public async Task Fan_tests_only_for_controllable_fans_and_default_sources_used()
    {
        var hw = Hw(Cpu, Gpu, Locked);
        string? prompt = null;
        var r = await Make(hw, (p, _, _) => { prompt = p; return Task.FromResult(Reply(("cpu", Good), ("gpu", Good))); }).RunAsync(null, default);
        Assert.True(r.Ok);
        Assert.Equal(2, r.FanTests.Count);
        Assert.Equal(FanSource.Cpu, r.Proposed!.Fans.Single(e => e.FanId == "cpu").Source);
        Assert.Equal(FanSource.MaxCpuGpu, r.Proposed.Fans.Single(e => e.FanId == "gpu").Source);
        Assert.Equal("gemma4:12b", r.Proposed.Model);
        Assert.Contains("\"cpu\"", prompt);
    }

    [Fact]
    public async Task Cancellation_propagates()
    {
        var hw = Hw(Cpu);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Make(hw, (_, _, ct) => Task.FromResult(Good)).RunAsync(null, cts.Token));
    }

    [Fact]
    [Trait("Category", "Live")]
    public async Task Live_end_to_end_against_ollama()
    {
        if (Environment.GetEnvironmentVariable("PCMON_LIVE") != "1") return;
        var hw = Hw(Cpu, Case);
        var s = new Settings();
        var ollama = new OllamaClient(new HttpClient(), "http://localhost:11434", "gemma4:12b");
        var r = await Make(hw, ollama.GenerateAsync, s).RunAsync(null, default);
        Assert.True(r.Ok, r.Error);
        Assert.Equal(2, r.Proposed!.Fans.Count);
        Assert.All(r.Proposed.Fans, e => Assert.Equal(100, e.Curve.Evaluate(s.TriggerC)));
    }

    [Fact]
    public async Task Without_a_language_model_each_fan_gets_the_generic_curve()
    {
        var hw = Hw(Cpu);
        var asked = false;
        var r = await Make(hw, (_, _, _) => { asked = true; return Task.FromResult("{}"); }, new Settings(UseLlm: false)).RunAsync(null, default);
        Assert.True(r.Ok);
        Assert.False(asked);
        Assert.Equal("Generic", r.Proposed!.Model);
        var e = Assert.Single(r.Proposed.Fans);
        Assert.Equal(100, e.Curve.Evaluate(60));
    }
}
