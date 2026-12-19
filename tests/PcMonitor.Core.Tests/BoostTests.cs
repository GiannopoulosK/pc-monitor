using System.Diagnostics;
using System.Net;
using PcMonitor.Core.Boost;
using PcMonitor.Core.Llm;
using PcMonitor.Core.Profiles;

namespace PcMonitor.Core.Tests;

public class WorkloadDetectorTests
{
    const string Common = @"D:\SteamLibrary\steamapps\common";
    static readonly string[] Steam = [Common];
    static IReadOnlySet<int> Gpu(params int[] p) => new HashSet<int>(p);

    [Fact]
    public void Game_beats_llm()
    {
        ProcInfo[] procs = [new(1, 0, "ollama_llama_server.exe", @"C:\ollama\x.exe"), new(2, 0, "game.exe", Common + @"\Cyberpunk 2077\bin\game.exe")];
        var t = WorkloadDetector.Detect(procs, Gpu(1, 2), Steam, true)!;
        Assert.Equal(BoostKind.Game, t.Kind);
        Assert.Equal("Cyberpunk 2077", t.Name);
        Assert.Equal([2], t.Pids);
    }

    [Fact]
    public void Inference_process_on_gpu_is_llm()
    {
        ProcInfo[] procs = [new(5, 0, "llama-server.exe", @"C:\x\llama-server.exe")];
        var t = WorkloadDetector.Detect(procs, Gpu(5), [], false)!;
        Assert.Equal((BoostKind.Llm, "llama-server"), (t.Kind, t.Name));
    }

    [Fact]
    public void Inference_process_idle_on_gpu_is_nothing()
        => Assert.Null(WorkloadDetector.Detect([new(5, 0, "llama-server.exe", null)], Gpu(), [], false));

    [Fact]
    public void Gpu_process_under_claude_or_antigravity_is_llm()
    {
        ProcInfo[] procs = [new(1, 0, "claude.exe", null), new(2, 1, "powershell.exe", null), new(3, 2, "python.exe", null)];
        Assert.Equal("python", WorkloadDetector.Detect(procs, Gpu(3), [], false)!.Name);
        ProcInfo[] ag = [new(1, 0, "Antigravity.exe", null), new(3, 1, "my-model.exe", null)];
        Assert.Equal(BoostKind.Llm, WorkloadDetector.Detect(ag, Gpu(3), [], false)!.Kind);
    }

    [Fact]
    public void Gpu_process_with_unrelated_parents_is_nothing()
        => Assert.Null(WorkloadDetector.Detect([new(1, 0, "explorer.exe", null), new(3, 1, "python.exe", null)], Gpu(3), [], false));

    [Fact]
    public void Ollama_with_loaded_model_is_llm_without_gpu_pid()
    {
        var t = WorkloadDetector.Detect([new(9, 0, "ollama.exe", null)], Gpu(), [], true)!;
        Assert.Equal(BoostKind.Llm, t.Kind);
        Assert.Equal([9], t.Pids);
    }

    [Fact]
    public void Nothing_running_is_null()
        => Assert.Null(WorkloadDetector.Detect([new(1, 0, "chrome.exe", @"C:\chrome.exe")], Gpu(), Steam, false));
}

public class BoostControllerTests : IDisposable
{
    readonly string _marker = Path.Combine(Path.GetTempPath(), "pcmon-boost-" + Guid.NewGuid());
    readonly FakeBoostBackend _hw = new();
    readonly List<string> _log = [];
    readonly DateTimeOffset _t0 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    Settings _s = new();
    static readonly BoostTarget Game = new(BoostKind.Game, "Cyberpunk 2077", [42]);

    public void Dispose() { if (File.Exists(_marker)) File.Delete(_marker); }
    BoostController Make() => new(_hw, _marker, () => _s, _ => null, _log.Add);
    DateTimeOffset At(int s) => _t0.AddSeconds(s);

    [Fact]
    public void Enters_after_5s_not_before()
    {
        var c = Make();
        c.Tick(Game, false, At(0)); c.Tick(Game, false, At(4));
        Assert.Null(c.Active);
        c.Tick(Game, false, At(5));
        Assert.NotNull(c.Active);
        Assert.Contains("gpu 100/500/212000", _hw.Calls);
        Assert.Contains("plan 8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c", _hw.Calls);
        Assert.Contains("prio 42 AboveNormal", _hw.Calls);
        Assert.True(File.Exists(_marker));
        Assert.Equal("Boost \u00b7 Cyberpunk 2077 \u00b7 GPU +100/+500 MHz, 212 W", c.Active!.Text);
    }

    [Fact]
    public void Laptop_without_high_plan_uses_best_performance_mode_and_puts_it_back()
    {
        _hw.HasHighPlan = false;
        var c = Make();
        c.Tick(Game, false, At(0)); c.Tick(Game, false, At(5));
        Assert.NotNull(c.Active);
        Assert.Equal(BoostPlan.BestPerformanceModeGuid, _hw.Mode);
        Assert.Contains("prio 42 AboveNormal", _hw.Calls);
        c.Tick(null, false, At(6)); c.Tick(null, false, At(40));
        Assert.Null(c.Active);
        Assert.Equal("00000000-0000-0000-0000-000000000000", _hw.Mode);
    }

    [Fact]
    public void Neither_high_plan_nor_power_mode_still_boosts_the_rest()
    {
        _hw.HasHighPlan = false; _hw.HasPowerMode = false;
        var c = Make();
        c.Tick(Game, false, At(0)); c.Tick(Game, false, At(5));
        Assert.NotNull(c.Active);
        Assert.Contains("prio 42 AboveNormal", _hw.Calls);
        Assert.Contains("gpu 100/500/212000", _hw.Calls);
    }

    [Fact]
    public void Cpu_boost_off_keeps_the_power_plan()
    {
        _s = new Settings(BoostCpu: false);
        var c = Make();
        c.Tick(Game, false, At(0)); c.Tick(Game, false, At(5));
        Assert.NotNull(c.Active);
        Assert.DoesNotContain(_hw.Calls, x => x.StartsWith("plan "));
        Assert.Contains("prio 42 AboveNormal", _hw.Calls);
    }

    [Fact]
    public void A_gap_resets_the_enter_timer()
    {
        var c = Make();
        c.Tick(Game, false, At(0)); c.Tick(null, false, At(3)); c.Tick(Game, false, At(4)); c.Tick(Game, false, At(8));
        Assert.Null(c.Active);
        c.Tick(Game, false, At(9));
        Assert.NotNull(c.Active);
    }

    [Fact]
    public void Leaves_30s_after_target_gone_and_restores_everything()
    {
        var c = Make();
        c.Tick(Game, false, At(0)); c.Tick(Game, false, At(5));
        c.Tick(null, false, At(10)); c.Tick(null, false, At(39));
        Assert.NotNull(c.Active);
        c.Tick(null, false, At(40));
        Assert.Null(c.Active);
        Assert.Equal("381b4222-f694-41f0-9685-ff5bb260df2e", _hw.Plan);
        Assert.Equal((0, 0, 170_000), (_hw.Gpu!.CoreOffsetMhz, _hw.Gpu.MemOffsetMhz, _hw.Gpu.PowerLimitMw));
        Assert.Contains("prio 42 Normal", _hw.Calls);
        Assert.False(File.Exists(_marker));
    }

    [Fact]
    public void Returning_target_cancels_leave()
    {
        var c = Make();
        c.Tick(Game, false, At(0)); c.Tick(Game, false, At(5));
        c.Tick(null, false, At(10)); c.Tick(Game, false, At(30)); c.Tick(null, false, At(35)); c.Tick(null, false, At(64));
        Assert.NotNull(c.Active);
    }

    [Fact]
    public void Hot_gpu_drops_offsets_but_keeps_plan_and_priority()
    {
        var c = Make();
        c.Tick(Game, false, At(0)); c.Tick(Game, false, At(5));
        _hw.Gpu = _hw.Gpu! with { TempC = 75 };
        c.Tick(Game, false, At(7));
        Assert.NotNull(c.Active);
        Assert.False(c.Active!.GpuApplied);
        Assert.Equal((0, 0, 170_000), (_hw.Gpu.CoreOffsetMhz, _hw.Gpu.MemOffsetMhz, _hw.Gpu.PowerLimitMw));
        Assert.Equal(BoostPlan.HighPerformanceGuid, _hw.Plan);
        Assert.DoesNotContain("GPU", c.Active.Text);
        Assert.Contains(_log, l => l.Contains("75"));
    }

    [Fact]
    public void No_boost_during_auto_configure_and_it_ends_a_running_one()
    {
        var c = Make();
        c.Tick(Game, true, At(0)); c.Tick(Game, true, At(10));
        Assert.Null(c.Active);
        c.Tick(Game, false, At(11)); c.Tick(Game, false, At(16));
        Assert.NotNull(c.Active);
        c.Tick(Game, true, At(17));
        Assert.Null(c.Active);
        Assert.Equal("381b4222-f694-41f0-9685-ff5bb260df2e", _hw.Plan);
    }

    [Fact]
    public void Gpu_unavailable_still_does_plan_and_priority()
    {
        _hw.Gpu = null;
        var c = Make();
        c.Tick(Game, false, At(0)); c.Tick(Game, false, At(5));
        Assert.NotNull(c.Active);
        Assert.False(c.Active!.GpuApplied);
        Assert.DoesNotContain(_hw.Calls, x => x.StartsWith("gpu"));
        Assert.Equal(BoostPlan.HighPerformanceGuid, _hw.Plan);
    }

    [Fact]
    public void Overclock_off_leaves_gpu_alone()
    {
        _s = _s with { BoostGpuOverclock = false };
        var c = Make();
        c.Tick(Game, false, At(0)); c.Tick(Game, false, At(5));
        Assert.DoesNotContain(_hw.Calls, x => x.StartsWith("gpu"));
    }

    [Fact]
    public void Stop_restores()
    {
        var c = Make();
        c.Tick(Game, false, At(0)); c.Tick(Game, false, At(5));
        c.Stop();
        Assert.Null(c.Active);
        Assert.Equal(0, _hw.Gpu!.CoreOffsetMhz);
        Assert.False(File.Exists(_marker));
    }
}

public class BoostPlanTests
{
    static readonly Settings S = new();

    [Fact]
    public void Clamp_limits_offsets_power_and_priority()
    {
        var p = new BoostPlan(true, ProcessPriorityClass.RealTime, 999, 400, -5).Clamp(S, 170, 212);
        Assert.Equal((100, 0, 212, ProcessPriorityClass.AboveNormal), (p.CoreMhz, p.MemMhz, p.PowerW, p.Priority));
        Assert.Equal(170, new BoostPlan(true, ProcessPriorityClass.High, 50, 0, 0).Clamp(S, 170, 212).PowerW);
        Assert.Equal(ProcessPriorityClass.High, new BoostPlan(true, ProcessPriorityClass.High, 0, 0, 0).Clamp(S, 170, 212).Priority);
    }

    [Fact]
    public void Default_clamps_to_max_and_settings_limits()
    {
        var p = BoostPlan.Default.Clamp(S with { BoostMaxCoreMhz = 60 }, 170, 212);
        Assert.Equal((60, 500, 212), (p.CoreMhz, p.MemMhz, p.PowerW));
    }

    [Fact]
    public void Unknown_gpu_gives_zero_power()
        => Assert.Equal(0, BoostPlan.Default.Clamp(S, 0, 0).PowerW);

    static BoostPlan Parse(string json) => BoostPlanAi.Parse(json, BoostPlan.Default.Clamp(S, 170, 212), S, 170, 212);

    [Fact]
    public void Good_reply_is_used()
    {
        var p = Parse("""{"coreOffsetMhz":60,"memOffsetMhz":300,"powerPct":90,"priority":"High","reason":"x"}""");
        Assert.Equal((60, 300, 191, ProcessPriorityClass.High), (p.CoreMhz, p.MemMhz, p.PowerW, p.Priority));
    }

    [Fact]
    public void Out_of_range_reply_is_clamped()
    {
        var p = Parse("""{"coreOffsetMhz":900,"memOffsetMhz":-40,"powerPct":500,"priority":"Realtime","reason":"x"}""");
        Assert.Equal((100, 0, 212, ProcessPriorityClass.AboveNormal), (p.CoreMhz, p.MemMhz, p.PowerW, p.Priority));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"coreOffsetMhz":"lots"}""")]
    [InlineData("[]")]
    [InlineData("")]
    public void Garbage_gives_default(string json)
        => Assert.Equal(BoostPlan.Default.Clamp(S, 170, 212), Parse(json));

    [Fact]
    public void Marker_round_trips_and_restores()
    {
        var path = Path.Combine(Path.GetTempPath(), "pcmon-marker-" + Guid.NewGuid());
        try
        {
            var m = new BoostMarker("381b4222-f694-41f0-9685-ff5bb260df2e", 15, -20, 170_000);
            m.Save(path);
            Assert.Equal(m, BoostMarker.Load(path));
            var hw = new FakeBoostBackend { Plan = BoostPlan.HighPerformanceGuid };
            Assert.True(BoostMarker.Load(path)!.Restore(hw, null));
            Assert.Equal(m.PowerPlan, hw.Plan);
            Assert.Equal((15, -20, 170_000), (hw.Gpu!.CoreOffsetMhz, hw.Gpu.MemOffsetMhz, hw.Gpu.PowerLimitMw));
        }
        finally { File.Delete(path); }
        Assert.Null(BoostMarker.Load(path));
    }

    [Fact]
    public void Power_plan_guid_is_parsed()
        => Assert.Equal("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c",
            PowerPlanText.Parse("Power Scheme GUID: 8C5E7FDA-E8BF-4A96-9A85-A6E23A8C635C  (High performance)"));

    sealed class H(string body, HttpStatusCode code = HttpStatusCode.OK) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
            => Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(body) });
    }

    [Theory]
    [InlineData("""{"models":[{"name":"gemma4:12b"}]}""", HttpStatusCode.OK, true)]
    [InlineData("""{"models":[]}""", HttpStatusCode.OK, false)]
    [InlineData("oops", HttpStatusCode.OK, false)]
    [InlineData("", HttpStatusCode.InternalServerError, false)]
    public async Task Ollama_loaded_check(string body, HttpStatusCode code, bool expected)
        => Assert.Equal(expected, await new OllamaClient(new HttpClient(new H(body, code)), "http://x", "m").IsModelLoadedAsync(default));
}
