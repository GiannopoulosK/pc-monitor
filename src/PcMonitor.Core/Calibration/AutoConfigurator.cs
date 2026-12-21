using System.Text.Json;
using PcMonitor.Core.Control;
using PcMonitor.Core.Curves;
using PcMonitor.Core.Hardware;
using PcMonitor.Core.Llm;
using PcMonitor.Core.Profiles;

namespace PcMonitor.Core.Calibration;

public record AutoConfigResult(bool Ok, Profile? Proposed, IReadOnlyList<FanTestResult> FanTests,
    IReadOnlyList<string> Notes, string? Error);

/// <summary>
/// Fan tests -> load test -> prompt -> Gemma -> validate -> proposed Profile. Never saves; the UI applies it.
/// Fans are deliberately left at 100% when this returns (success, failure or cancel): the caller restarts
/// the ControlLoop, which takes over from there.
/// </summary>
public sealed class AutoConfigurator
{
    private readonly IHardwareBackend _hw;
    private readonly FanTest _fanTest;
    private readonly LoadTest _loadTest;
    private readonly ICpuBurner _burner;
    private readonly Func<string, JsonElement, CancellationToken, Task<string>> _generate;
    private readonly Settings _settings;
    private readonly TimeSpan _loadDuration;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private const int HotRetries = 3;
    private static readonly TimeSpan CoolPoll = TimeSpan.FromSeconds(5), CoolMax = TimeSpan.FromMinutes(5);

    public AutoConfigurator(IHardwareBackend hw, FanTest fanTest, LoadTest loadTest, ICpuBurner burner,
        Func<string, JsonElement, CancellationToken, Task<string>> generate, Settings settings, TimeSpan? loadDuration = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        (_hw, _fanTest, _loadTest, _burner, _generate, _settings) = (hw, fanTest, loadTest, burner, generate, settings);
        _delay = delay ?? Task.Delay;
        _loadDuration = loadDuration ?? TimeSpan.FromMinutes(2);
    }

    /// <param name="knownTests">Fan tests measured earlier on this PC; when given, the fan tests are skipped.</param>
    public async Task<AutoConfigResult> RunAsync(IProgress<string>? progress, CancellationToken ct,
        IReadOnlyList<FanTestResult>? knownTests = null)
    {
        var fans = _hw.Fans.Where(f => f.Controllable && !f.OnOff).ToList();
        if (knownTests is not null) fans = fans.Where(f => knownTests.Any(t => t.FanId == f.Id)).ToList();
        var tests = knownTests?.ToList() ?? new List<FanTestResult>();
        var notes = new List<string>();
        if (fans.Count == 0)
            return Fail(tests, notes, _hw.Fans.Any(f => f.Controllable && f.OnOff)
                ? "This PC's fans only switch between full speed and automatic, so there is no curve to set up. Full mode and the safety rule still use them."
                : "No fan can be controlled, so there is nothing to set up.");
        try
        {
            foreach (var f in knownTests is null ? fans : [])
            {
                ct.ThrowIfCancellationRequested();
                tests.Add(await TestWithCoolDownAsync(f, progress, ct));
            }
        }
        catch (FanTestAbortedException e) { return Fail(tests, notes, e.Message); }

        var sources = fans.ToDictionary(f => f.Id,
            f => _settings.SourceOverrides?.TryGetValue(f.Id, out var s) == true ? s : DutyPlanner.DefaultSource(f));
        if (!_settings.UseLlm) // generic: the safe default curve from each fan's measured stall speed, no load test
            return Build(fans, tests, sources, null, notes, "Generic");

        var load = await _loadTest.RunAsync(_hw, _burner, _loadDuration, progress, ct);
        if (load.Aborted) notes.Add("Load test aborted early: " + load.AbortReason);

        var prompt = PromptBuilder.Build(fans, tests, load, sources, _settings.TriggerC);

        progress?.Report("Asking " + _settings.Model + "...");
        string json;
        try { json = await _generate(prompt, ReplyParser.Schema, ct); }
        catch (OllamaException e) { return Fail(tests, notes, e.Message + " To set up without a language model, turn off \"Use a language model\" in Settings."); }

        var outcome = ReplyParser.Parse(json, fans);
        if (outcome.Reply is null) return Fail(tests, notes, string.Join(" ", outcome.Errors));
        notes.AddRange(outcome.Errors);
        return Build(fans, tests, sources, outcome.Reply, notes, _settings.Model);
    }

    private AutoConfigResult Build(List<FanChannel> fans, List<FanTestResult> tests, Dictionary<string, FanSource> sources,
        AutoConfigReply? reply, List<string> notes, string madeBy)
    {
        var entries = new List<FanProfileEntry>();
        foreach (var f in fans)
        {
            var t = tests.First(x => x.FanId == f.Id);
            if (t.FixedSpeed)
            {
                notes.Add($"{f.Name} runs at a fixed speed; set that header to PWM or DC mode in BIOS to control it. It is not in the profile.");
                continue;
            }
            var sugg = reply?.Curves.FirstOrDefault(c => c.FanId == f.Id);
            FanCurve curve;
            if (sugg is null)
            {
                curve = FanCurve.SafeDefault(t.StallDutyPct, _settings.TriggerC);
                if (reply is not null) notes.Add($"{madeBy} gave no curve for {f.Name}; safe default used");
            }
            else curve = sugg.Curve;

            var v = CurveValidator.Fix(curve, new FanLimits(t.StallDutyPct, _settings.TriggerC));
            notes.AddRange(v.Fixes.Select(x => $"{f.Name}: {x}"));
            entries.Add(new FanProfileEntry(f.Id, v.Curve, sources[f.Id], t.StallDutyPct, sugg?.Reason ?? ""));
        }
        return new AutoConfigResult(true, new Profile(DateTime.UtcNow, madeBy, entries), tests, notes, null);
    }

    // Background GPU/CPU bursts can hit the trigger mid-test. FanTest already set every fan to 100%;
    // wait (still at 100%) until both are 5 degrees under the trigger, then test that fan again.
    private async Task<FanTestResult> TestWithCoolDownAsync(FanChannel f, IProgress<string>? progress, CancellationToken ct)
    {
        for (int attempt = 1; ; attempt++)
        {
            try { return await _fanTest.RunAsync(_hw, f, progress, ct); }
            catch (FanTestAbortedException e) when (e.Hot && attempt < HotRetries)
            {
                progress?.Report($"Too hot during the {f.Name} test; fans at 100%, cooling down before retry {attempt + 1}...");
                var cool = _settings.TriggerC - 5; // this CPU idles near 50, so 10 under would never clear
                for (var waited = TimeSpan.Zero; ; waited += CoolPoll)
                {
                    var s = _hw.Read();
                    if (s.CpuTempC < cool && !(s.GpuTempC >= cool)) break;
                    if (waited >= CoolMax) throw;
                    await _delay(CoolPoll, ct);
                }
            }
        }
    }

    private static AutoConfigResult Fail(List<FanTestResult> tests, List<string> notes, string error) =>
        new(false, null, tests, notes, error);
}
