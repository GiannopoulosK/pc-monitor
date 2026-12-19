using System.Collections.ObjectModel;
using System.Globalization;
using PcMonitor.Core.Control;

namespace PcMonitor.App.ViewModels;

public sealed class SourceChoice(FanSource? value, string label)
{
    public FanSource? Value { get; } = value;
    public string Label { get; } = label;
    public override string ToString() => Label;
}

public sealed class FanSourceRow(string fanId, string name, SourceChoice selected) : Observable
{
    private SourceChoice _selected = selected;
    public string FanId { get; } = fanId;
    private string _name = name;
    public string Name { get => _name; set => Set(ref _name, value); }
    public string OriginalName { get; } = name;
    public SourceChoice Selected { get => _selected; set => Set(ref _selected, value); }
}

/// <summary>One fan in "Fans on the dashboard": shown or hidden (saved at once) and testable.</summary>
public sealed class FanShowRow(string id, string name, bool controllable, bool shown, Action<FanShowRow> saved) : Observable
{
    private bool _shown = shown;
    public string Id { get; } = id;
    public string Name { get; } = name;
    public bool Controllable { get; } = controllable;
    public bool Shown { get => _shown; set { if (Set(ref _shown, value)) saved(this); } }
}

public sealed class SettingsViewModel : Observable
{
    public static readonly IReadOnlyList<SourceChoice> Choices =
    [
        new(null, "Automatic"), new(FanSource.Cpu, "CPU temperature"),
        new(FanSource.Gpu, "GPU temperature"), new(FanSource.MaxCpuGpu, "Hotter of CPU and GPU"),
    ];

    private readonly IAppServices _svc;
    private string _trigger, _release, _model, _url, _status = "", _autostartText = "";
    private bool _boostCpu, _useLlm, _quietIdle, _boost, _boostGpu, _dryRun, _statusIsError, _autostartKnown, _autostartOn;
    private string? _autostartError;

    public SettingsViewModel(IAppServices svc)
    {
        _svc = svc;
        var s = svc.Settings;
        (_trigger, _release, _model, _url, _dryRun) = (Num(s.TriggerC), Num(s.ReleaseC), s.Model, s.OllamaUrl, s.DryRun);
        _useLlm = s.UseLlm; _quietIdle = s.QuietIdle; _boost = s.Boost; _boostGpu = s.BoostGpuOverclock; _boostCpu = s.BoostCpu;
        foreach (var f in svc.Fans.Where(f => f.Controllable))
        {
            FanSource? ov = s.SourceOverrides is not null && s.SourceOverrides.TryGetValue(f.Id, out var v) ? v : null;
            Sources.Add(new FanSourceRow(f.Id, f.Name, Choices.First(c => c.Value == ov)));
        }
        foreach (var f in svc.Fans)
            Shown.Add(new FanShowRow(f.Id, f.Name, f.Controllable, s.HiddenFans?.Contains(f.Id) != true, _ => SaveShown()));
        TestFan = new RelayCommand(p => _ = TestAsync((string)p!), _ => !Testing);
        Save = new RelayCommand(_ => SaveNow());
        ToggleAutostart = new RelayCommand(_ => SetAutostart(!_autostartOn), _ => _autostartKnown);
        RefreshAutostart();
    }

    private static string Num(double d) => d.ToString("0.#", CultureInfo.InvariantCulture);

    public ObservableCollection<FanSourceRow> Sources { get; } = new();
    public RelayCommand Save { get; }
    public ObservableCollection<FanShowRow> Shown { get; } = new();
    public RelayCommand TestFan { get; }
    private bool _testing;
    private string _testStatus = "";
    public bool Testing { get => _testing; private set { if (Set(ref _testing, value)) TestFan.Changed(); } }
    public string TestStatus { get => _testStatus; private set { if (Set(ref _testStatus, value)) Raise(nameof(HasTestStatus)); } }
    public bool HasTestStatus => TestStatus.Length > 0;

    public async Task TestAsync(string fanId)
    {
        if (Testing) return;
        var name = Shown.FirstOrDefault(f => f.Id == fanId)?.Name ?? fanId;
        Testing = true;
        TestStatus = $"Testing {name}\u2026";
        try { TestStatus = await _svc.TestFanAsync(fanId, CancellationToken.None); }
        catch (Exception e) { TestStatus = "Test failed: " + e.Message; }
        finally { Testing = false; }
    }

    private void SaveShown()
    {
        var hidden = Shown.Where(r => !r.Shown).Select(r => r.Id).ToList();
        try { _svc.SaveSettings(_svc.Settings with { HiddenFans = hidden.Count == 0 ? null : hidden }); StatusIsError = false; Status = "Saved."; }
        catch (Exception e) { StatusIsError = true; Status = "Could not save: " + e.Message; }
    }
    public RelayCommand ToggleAutostart { get; }
    /// <summary>The Christmas layer; applied and saved at once.</summary>
    public bool Christmas
    {
        get => Xmas.IsOn(_svc.Settings.Christmas, DateTime.Now);
        set
        {
            try { _svc.SaveSettings(_svc.Settings with { Christmas = value }); StatusIsError = false; Status = "Saved."; }
            catch (Exception e) { StatusIsError = true; Status = "Could not save: " + e.Message; }
            Raise(nameof(Christmas));
        }
    }
    public string TriggerText { get => _trigger; set => Set(ref _trigger, value); }
    public string ReleaseText { get => _release; set => Set(ref _release, value); }
    public string Model { get => _model; set => Set(ref _model, value); }
    public string OllamaUrl { get => _url; set => Set(ref _url, value); }
    public bool UseLlm { get => _useLlm; set => Set(ref _useLlm, value); }
    public bool QuietIdle { get => _quietIdle; set => Set(ref _quietIdle, value); }
    public bool Boost { get => _boost; set => Set(ref _boost, value); }
    public bool BoostCpu { get => _boostCpu; set => Set(ref _boostCpu, value); }
    public bool BoostGpuOverclock { get => _boostGpu; set => Set(ref _boostGpu, value); }
    public bool DryRun { get => _dryRun; set => Set(ref _dryRun, value); }
    public string Status { get => _status; private set => Set(ref _status, value); }
    public bool StatusIsError { get => _statusIsError; private set => Set(ref _statusIsError, value); }
    public string AutostartText { get => _autostartText; private set => Set(ref _autostartText, value); }
    public string? AutostartError { get => _autostartError; private set { Set(ref _autostartError, value); Raise(nameof(HasAutostartError)); } }
    public bool HasAutostartError => !string.IsNullOrEmpty(AutostartError);
    public string AutostartButton => _autostartOn ? "Turn off" : "Turn on";

    /// <summary>Null when valid. Mirrors the clamp ProfileStore applies on load.</summary>
    public static string? Validate(string trigger, string release, string model, string url, out double t, out double r)
    {
        t = r = 0;
        if (!double.TryParse(trigger, NumberStyles.Float, CultureInfo.InvariantCulture, out t) || t < 40 || t > 95)
            return "Trigger must be a number from 40 to 95 \u00b0C.";
        if (!double.TryParse(release, NumberStyles.Float, CultureInfo.InvariantCulture, out r) || r > t - 1 || r < t - 10)
            return $"Release must be 1 to 10 \u00b0C below the trigger ({t - 10:0.#} to {t - 1:0.#} \u00b0C).";
        if (string.IsNullOrWhiteSpace(model)) return "Model name is required.";
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https"))
            return "Ollama URL must start with http:// or https://.";
        return null;
    }

    /// <summary>Drag-to-reorder: slides a row while dragging; <see cref="SaveOrder"/> runs on drop.</summary>
    public void MoveFan(FanSourceRow row, FanSourceRow over)
    {
        int from = Sources.IndexOf(row), to = Sources.IndexOf(over);
        if (from >= 0 && to >= 0 && from != to) Sources.Move(from, to);
    }

    public void SaveOrder()
    {
        try { _svc.SaveSettings(_svc.Settings with { FanOrder = Sources.Select(s => s.FanId).ToList() }); StatusIsError = false; Status = "Order saved."; }
        catch (Exception e) { StatusIsError = true; Status = "Could not save the order: " + e.Message; }
    }

    public void SaveNow()
    {
        var err = Validate(TriggerText, ReleaseText, Model, OllamaUrl, out var t, out var r);
        StatusIsError = err is not null;
        if (err is not null) { Status = err; return; }
        var names = Sources.Where(s => !string.IsNullOrWhiteSpace(s.Name) &&
                (s.Name.Trim() != s.OriginalName || _svc.Settings.FanNames?.ContainsKey(s.FanId) == true))
            .ToDictionary(s => s.FanId, s => s.Name.Trim());
        var overrides = Sources.Where(s => s.Selected.Value is not null).ToDictionary(s => s.FanId, s => s.Selected.Value!.Value);
        try
        {
            _svc.SaveSettings(_svc.Settings with
            {
                TriggerC = t, ReleaseC = r, Model = Model.Trim(), OllamaUrl = OllamaUrl.Trim(), DryRun = DryRun, UseLlm = UseLlm, QuietIdle = QuietIdle, Boost = Boost, BoostGpuOverclock = BoostGpuOverclock, BoostCpu = BoostCpu,
                SourceOverrides = overrides.Count == 0 ? null : overrides,
                FanNames = names.Count == 0 ? null : names,
                FanOrder = Sources.Select(s => s.FanId).ToList(),
            });
            Status = DryRun != _svc.RunningDryRun
                ? "Saved. The dry-run change takes effect the next time PC Monitor starts."
                : "Saved.";
        }
        catch (Exception e) { StatusIsError = true; Status = "Could not save: " + e.Message; }
    }

    private void RefreshAutostart()
    {
        try
        {
            _autostartOn = _svc.IsAutostartInstalled();
            _autostartKnown = true;
            AutostartText = _autostartOn ? "On: PC Monitor starts in the tray at sign-in." : "Off";
        }
        catch (Exception e)
        {
            _autostartKnown = false;
            AutostartText = "Unknown";
            AutostartError = "Could not read the startup task: " + e.Message;
        }
        Raise(nameof(AutostartButton)); ToggleAutostart.Changed();
    }

    private void SetAutostart(bool on)
    {
        try
        {
            if (on) _svc.SetAutostart(true); else _svc.SetAutostart(false);
            AutostartError = null;
            RefreshAutostart();
        }
        catch (Exception e) { AutostartError = (on ? "Could not turn on: " : "Could not turn off: ") + e.Message; }
    }
}
