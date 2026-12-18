using System.Collections.ObjectModel;
using PcMonitor.Core.Control;
using PcMonitor.Core.Hardware;

namespace PcMonitor.App.ViewModels;

public sealed class FanRowViewModel : Observable
{
    private string _rpm = Fmt.Dash, _duty = Fmt.Dash, _source = Fmt.Dash;
    public FanRowViewModel(FanChannel f)
    {
        Id = f.Id; Name = f.Name; Controllable = f.Controllable;
        Kind = f.Kind == FanKind.Gpu ? "GPU" : "Motherboard";
        Control = f.Controllable ? "Controllable" : "Fixed speed";
    }
    public string Id { get; }
    public string Name { get; }
    public string Kind { get; }
    public bool Controllable { get; }
    public string Control { get; }
    public string Source { get => _source; set => Set(ref _source, value); }
    public string Rpm { get => _rpm; set => Set(ref _rpm, value); }
    public string Duty { get => _duty; set => Set(ref _duty, value); }
}

public sealed class DashboardViewModel : Observable
{
    private readonly IAppServices _svc;
    private SafetyOverride? _safety;
    private (double, double) _safetyCfg;
    private string _cpuTemp = Fmt.Dash, _gpuTemp = Fmt.Dash, _cpuLoad = Fmt.Dash, _cpuClock = Fmt.Dash;
    private string _pill = StatusPill.MonitorOnly;
    private int _chartVersion;

    public DashboardViewModel(IAppServices svc)
    {
        _svc = svc;
        Fans = new ObservableCollection<FanRowViewModel>(svc.Fans.Select(f => new FanRowViewModel(f)));
        Diagnostics = string.Join(" ", svc.Diagnostics);
        Pill = StatusPill.Choose(false, svc.RunningDryRun, svc.Profile is { Fans.Count: > 0 } && svc.Fans.Any(f => f.Controllable));
        TestFan = new RelayCommand(p => _ = TestAsync((string)p!), _ => !Testing);
        Refresh();
    }

    public RelayCommand TestFan { get; }
    private bool _testing;
    private string _testStatus = "";
    public bool Testing { get => _testing; private set { if (Set(ref _testing, value)) TestFan.Changed(); } }
    public string TestStatus { get => _testStatus; private set { if (Set(ref _testStatus, value)) Raise(nameof(HasTestStatus)); } }
    public bool HasTestStatus => TestStatus.Length > 0;

    public async Task TestAsync(string fanId)
    {
        if (Testing) return;
        var name = Fans.FirstOrDefault(f => f.Id == fanId)?.Name ?? fanId;
        Testing = true;
        TestStatus = $"Testing {name}\u2026";
        try { TestStatus = await _svc.TestFanAsync(fanId, CancellationToken.None); }
        catch (Exception e) { TestStatus = "Test failed: " + e.Message; }
        finally { Testing = false; }
    }

    public ObservableCollection<FanRowViewModel> Fans { get; }
    public ChartWindow Chart { get; } = new();
    public string Diagnostics { get; }
    public bool HasDiagnostics => Diagnostics.Length > 0;
    public bool DryRun => _svc.RunningDryRun;
    private string _fanWarnings = "";
    public string FanWarnings { get => _fanWarnings; private set { if (Set(ref _fanWarnings, value)) Raise(nameof(HasFanWarnings)); } }
    public bool HasFanWarnings => FanWarnings.Length > 0;
    public double TriggerC => _svc.Settings.TriggerC;
    public string CpuTemp { get => _cpuTemp; private set => Set(ref _cpuTemp, value); }
    public string GpuTemp { get => _gpuTemp; private set => Set(ref _gpuTemp, value); }
    public string CpuLoad { get => _cpuLoad; private set => Set(ref _cpuLoad, value); }
    public string CpuClock { get => _cpuClock; private set => Set(ref _cpuClock, value); }
    public string Pill { get => _pill; private set { if (Set(ref _pill, value)) { Raise(nameof(PillKind)); } } }
    /// <summary>"ok", "alert" or "neutral": picks the pill's palette.</summary>
    public string PillKind => Pill == StatusPill.Active ? "ok" : Pill == StatusPill.Override ? "alert" : "neutral";
    /// <summary>Bumps on every tick; the view redraws the plot when it changes.</summary>
    public int ChartVersion { get => _chartVersion; private set => Set(ref _chartVersion, value); }

    /// <summary>Call on the UI thread.</summary>
    public void OnTick(SensorSnapshot s, IReadOnlyDictionary<string, double> duties, IReadOnlyList<string>? warnings = null)
    {
        FanWarnings = warnings is { Count: > 0 } ? string.Join(" ", warnings) : "";
        CpuTemp = Fmt.Temp(s.CpuTempC); GpuTemp = Fmt.Temp(s.GpuTempC);
        CpuLoad = Fmt.Pct(s.CpuLoadPct); CpuClock = Fmt.Clock(s.CpuClockMhz);
        var st = _svc.Settings;
        if (_safety is null || _safetyCfg != (st.TriggerC, st.ReleaseC))
        {
            _safety = new SafetyOverride(st.TriggerC, st.ReleaseC);
            _safetyCfg = (st.TriggerC, st.ReleaseC);
        }
        var ss = _safety.Update(s.CpuTempC, s.GpuTempC, DateTime.UtcNow);
        var profile = _svc.Profile;
        var hasFans = profile is { Fans.Count: > 0 } && _svc.Fans.Any(f => f.Controllable);
        Pill = StatusPill.Choose(ss.CpuHot || ss.GpuHot || ss.SensorLost, _svc.RunningDryRun, hasFans);
        foreach (var row in Fans)
        {
            s.FanRpm.TryGetValue(row.Id, out var rpm);
            double? duty = duties.TryGetValue(row.Id, out var d) ? d
                : s.FanDutyPct.TryGetValue(row.Id, out var m) ? m : null;
            row.Rpm = Fmt.Rpm(rpm); row.Duty = Fmt.Pct(duty);
        }
        Chart.Add(DateTime.UtcNow, s.CpuTempC, s.GpuTempC);
        ChartVersion++;
        Refresh();
    }

    /// <summary>Re-reads settings/profile-dependent text (sources, dry-run banner).</summary>
    public void Refresh()
    {
        var profile = _svc.Profile;
        foreach (var (row, fan) in Fans.Zip(_svc.Fans))
        {
            var entry = profile?.Fans.FirstOrDefault(e => e.FanId == fan.Id);
            row.Source = !fan.Controllable ? Fmt.Dash
                : Fmt.Source(entry?.Source ?? DutyPlanner.DefaultSource(fan));
        }
        Raise(nameof(DryRun)); Raise(nameof(TriggerC));
    }
}
