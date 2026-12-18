using System.Collections.ObjectModel;
using PcMonitor.Core.Control;
using PcMonitor.Core.Hardware;

namespace PcMonitor.App.ViewModels;

public sealed class FanRowViewModel : Observable
{
    private string _rpm = Fmt.Dash, _duty = Fmt.Dash, _source = Fmt.Dash, _control, _name;
    private bool _empty;
    public FanRowViewModel(FanChannel f)
    {
        Id = f.Id; _name = f.Name; Controllable = f.Controllable;
        Kind = f.Kind == FanKind.Gpu ? "GPU" : "Motherboard";
        _control = f.Controllable ? "Controllable" : Fmt.Dash; // a header without a fan is only known from its rpm
    }
    public string Id { get; }
    public string Name { get => _name; set => Set(ref _name, value); }
    public string Kind { get; }
    public bool Controllable { get; }
    public string Control { get => _control; private set => Set(ref _control, value); }
    /// <summary>An uncontrollable header that does not spin: nothing is plugged in.</summary>
    public bool IsEmpty { get => _empty; private set => Set(ref _empty, value); }
    public void SetRpm(double? rpm)
    {
        Rpm = Fmt.Rpm(rpm); RpmValue = rpm;
        if (Controllable || rpm is null) return;
        IsEmpty = !(rpm > 0);
        Control = IsEmpty ? "No fan" : "Fixed speed";
    }
    public string Source { get => _source; set => Set(ref _source, value); }
    public string Rpm { get => _rpm; set => Set(ref _rpm, value); }
    public string Duty { get => _duty; set => Set(ref _duty, value); }
    private double? _rpmValue, _dutyValue;
    public double? RpmValue { get => _rpmValue; private set => Set(ref _rpmValue, value); }
    public double? DutyValue { get => _dutyValue; set => Set(ref _dutyValue, value); }
    private bool _hidden;
    public bool IsHidden { get => _hidden; set => Set(ref _hidden, value); }
}

public sealed class DashboardViewModel : Observable
{
    private readonly IAppServices _svc;
    private string _cpuTemp = Fmt.Dash, _gpuTemp = Fmt.Dash, _cpuLoad = Fmt.Dash, _gpuLoad = Fmt.Dash, _ramLoad = Fmt.Dash, _cpuClock = "";
    private string _finding = "";
    private double? _cpuC, _gpuC;
    private int _chartVersion;

    public DashboardViewModel(IAppServices svc)
    {
        _svc = svc;
        Fans = new ObservableCollection<FanRowViewModel>(svc.Fans.Select(f => new FanRowViewModel(f)));
        Diagnostics = string.Join(" ", svc.Diagnostics);
        TestFan = new RelayCommand(p => _ = TestAsync((string)p!), _ => !Testing);
        SetMode = new RelayCommand(p => { _svc.FanMode = Enum.Parse<FanMode>((string)p!); Refresh(); });
        HideFan = new RelayCommand(p => SaveHidden((_svc.Settings.HiddenFans ?? []).Append((string)p!).Distinct().ToList()));
        ShowHidden = new RelayCommand(_ => SaveHidden(null));
        Refresh();
    }

    public RelayCommand TestFan { get; }
    public RelayCommand SetMode { get; }
    public RelayCommand HideFan { get; }
    public RelayCommand ShowHidden { get; }
    public int HiddenCount => Fans.Count(f => f.IsHidden);
    public string ShowHiddenText => HiddenCount == 1 ? "Show 1 hidden fan" : $"Show {HiddenCount} hidden fans";

    private void SaveHidden(IReadOnlyList<string>? ids)
    {
        try { _svc.SaveSettings(_svc.Settings with { HiddenFans = ids is { Count: > 0 } ? ids : null }); }
        catch (Exception e) { TestStatus = "Could not save: " + e.Message; }
        Refresh();
    }
    private FanMode _mode;
    /// <summary>The highlighted button; follows the loop when it drops back to Standard by itself.</summary>
    public FanMode Mode { get => _mode; private set { if (Set(ref _mode, value)) { Raise(nameof(IsSilent)); Raise(nameof(IsStandard)); Raise(nameof(IsFull)); } } }
    public bool IsSilent => Mode == FanMode.Silent;
    public bool IsStandard => Mode == FanMode.Standard;
    public bool IsFull => Mode == FanMode.Full;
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
    public string GpuLoad { get => _gpuLoad; private set => Set(ref _gpuLoad, value); }
    public string RamLoad { get => _ramLoad; private set => Set(ref _ramLoad, value); }
    /// <summary>Small grey subline under CPU load, e.g. "at 4.30 GHz"; empty when unknown.</summary>
    public string CpuClock { get => _cpuClock; private set => Set(ref _cpuClock, value); }
    private SensorSnapshot? _last;
    // Raw numbers for the rings and bars.
    public double? CpuTempC => _last?.CpuTempC;
    public double? GpuTempC => _last?.GpuTempC;
    public double? CpuLoadPct => _last?.CpuLoadPct;
    public double? GpuLoadPct => _last?.GpuLoadPct;
    public double? RamLoadPct => _last?.RamLoadPct;
    /// <summary>One line: are the fans keeping things cool, and in what mode.</summary>
    public string FindingText { get => _finding; private set => Set(ref _finding, value); }
    public bool FindingAlert => _svc.ControlMode == "Safety 100%";
    /// <summary>Bumps on every tick; the view redraws the plot when it changes.</summary>
    public int ChartVersion { get => _chartVersion; private set => Set(ref _chartVersion, value); }

    /// <summary>Call on the UI thread.</summary>
    public void OnTick(SensorSnapshot s, IReadOnlyDictionary<string, double> duties, IReadOnlyList<string>? warnings = null)
    {
        FanWarnings = warnings is { Count: > 0 } ? string.Join(" ", warnings) : "";
        CpuTemp = Fmt.Temp(s.CpuTempC); GpuTemp = Fmt.Temp(s.GpuTempC);
        CpuLoad = Fmt.Pct(s.CpuLoadPct); GpuLoad = Fmt.Pct(s.GpuLoadPct); RamLoad = Fmt.Pct(s.RamLoadPct);
        CpuClock = s.CpuClockMhz.HasValue ? "at " + Fmt.Clock(s.CpuClockMhz) : "";
        _cpuC = s.CpuTempC; _gpuC = s.GpuTempC; _last = s;
        foreach (var n in new[] { nameof(CpuTempC), nameof(GpuTempC), nameof(CpuLoadPct), nameof(GpuLoadPct), nameof(RamLoadPct) }) Raise(n);
        foreach (var row in Fans)
        {
            double? rpm = s.FanRpm.TryGetValue(row.Id, out var r) ? r : null;
            double? duty = duties.TryGetValue(row.Id, out var d) ? d
                : s.FanDutyPct.TryGetValue(row.Id, out var m) ? m : null;
            row.SetRpm(rpm); row.Duty = Fmt.Pct(duty); row.DutyValue = duty;
        }
        Chart.Add(DateTime.UtcNow, s.CpuTempC, s.GpuTempC);
        ChartVersion++;
        Refresh();
    }

    private int IndexOfRow(string id, int from)
    {
        for (int k = from; k < Fans.Count; k++) if (Fans[k].Id == id) return k;
        return -1;
    }

    /// <summary>Re-reads settings/profile-dependent text (sources, dry-run banner).</summary>
    public void Refresh()
    {
        Mode = _svc.FanMode;
        var profile = _svc.Profile;
        var fans = _svc.Fans;
        for (int i = 0; i < fans.Count && i < Fans.Count; i++) // follow the order chosen in Settings
        {
            var j = IndexOfRow(fans[i].Id, i);
            if (j > i) Fans.Move(j, i);
        }
        foreach (var (row, fan) in Fans.Zip(fans))
        {
            row.Name = fan.Name;
            var entry = profile?.Fans.FirstOrDefault(e => e.FanId == fan.Id);
            row.Source = !fan.Controllable ? Fmt.Dash
                : Fmt.Source(entry?.Source ?? DutyPlanner.DefaultSource(fan));
        }
        var st = _svc.Settings;
        foreach (var row in Fans) row.IsHidden = st.HiddenFans?.Contains(row.Id) == true;
        Raise(nameof(HiddenCount)); Raise(nameof(ShowHiddenText));
        var hasCpuFan = _svc.Fans.Any(f => f.Controllable && f.Kind == FanKind.Motherboard
            && (profile?.Fans.FirstOrDefault(e => e.FanId == f.Id)?.Source ?? DutyPlanner.DefaultSource(f)) == FanSource.Cpu);
        FindingText = Finding.Text(_svc.ControlMode, _svc.RunningDryRun, _cpuC, _gpuC, st.TriggerC, st.ReleaseC, hasCpuFan,
            profile is { Fans.Count: > 0 } && _svc.Fans.Any(f => f.Controllable));
        if (_svc.BoostText is { Length: > 0 } boost) FindingText += "  |  " + boost;
        Raise(nameof(FindingAlert)); Raise(nameof(DryRun)); Raise(nameof(TriggerC));
    }
}
