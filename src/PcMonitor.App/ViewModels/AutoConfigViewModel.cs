using System.Collections.ObjectModel;
using PcMonitor.Core.Calibration;
using PcMonitor.Core.Curves;
using PcMonitor.Core.Profiles;

namespace PcMonitor.App.ViewModels;

public sealed record FanResultViewModel(string Name, string Source, string Stall, string Reason,
    IReadOnlyList<string> Fixes, FanCurve Curve)
{
    public bool HasReason => Reason.Length > 0;
    public bool HasFixes => Fixes.Count > 0;
}

public sealed class AutoConfigViewModel : Observable
{
    private readonly IAppServices _svc;
    private CancellationTokenSource? _cts;
    private AutoConfigResult? _result;
    private bool _running;
    private string? _error, _message;

    public AutoConfigViewModel(IAppServices svc)
    {
        _svc = svc;
        Start = new RelayCommand(_ => _ = RunAsync(), _ => !Running);
        Cancel = new RelayCommand(_ => _cts?.Cancel(), _ => Running);
        Apply = new RelayCommand(_ => ApplyResult(), _ => CanApply);
        Discard = new RelayCommand(_ => Clear("Discarded. The current profile is unchanged."), _ => HasResult);
        Log.CollectionChanged += (_, _) => Raise(nameof(ShowProgress));
    }

    public ObservableCollection<string> Log { get; } = new();
    public ObservableCollection<FanResultViewModel> Fans { get; } = new();
    public ObservableCollection<string> Notes { get; } = new();
    public RelayCommand Start { get; }
    public RelayCommand Cancel { get; }
    public RelayCommand Apply { get; }
    public RelayCommand Discard { get; }

    public bool Running { get => _running; private set { if (Set(ref _running, value)) Changed(); } }
    public string? Error { get => _error; private set { Set(ref _error, value); Raise(nameof(HasError)); } }
    public string? Message { get => _message; private set { Set(ref _message, value); Raise(nameof(HasMessage)); } }
    /// <summary>The progress panel appears once a run starts; before that a single grey line stands in.</summary>
    public bool ShowProgress => Running || Log.Count > 0;
    public bool ShowNotRun => !ShowProgress;
    public string NotRunText => "Not run yet. Takes about 8 minutes; fans run at 100% during the tests.";
    public bool HasError => !string.IsNullOrEmpty(Error);
    public bool HasMessage => !string.IsNullOrEmpty(Message);
    public bool NoResult => !HasResult;
    public bool HasResult => _result is { Ok: true };
    public bool HasNotes => Notes.Count > 0;
    public bool CanApply => _result is { Ok: true, Proposed.Fans.Count: > 0 } && !DryRun;
    public bool DryRun => _svc.RunningDryRun;
    public string Description =>
        (_svc.Settings.UseLlm ? $"Tests each controllable fan, then loads the CPU, then asks {_svc.Settings.Model} for fan curves. "
            : "Tests each controllable fan, then gives each a generic curve from its lowest stable speed (no language model). ") +
        $"Every curve is checked so it reaches 100% by {_svc.Settings.TriggerC:0} \u00b0C. Fans run at 100% while the tests run.";
    public string EmptyText => "Nothing to apply: no controllable fan received a curve. The current profile is unchanged.";
    public bool ShowEmptyText => HasResult && _result is { Proposed.Fans.Count: 0 };
    public string DryRunText => "Dry run measured nothing; turn dry run off and run again to apply.";
    public bool ShowDryRunText => HasResult && DryRun;
    public double TriggerC => _svc.Settings.TriggerC;

    private void Changed() { Start.Changed(); Cancel.Changed(); Apply.Changed(); Discard.Changed(); Raise(nameof(HasResult)); Raise(nameof(NoResult)); Raise(nameof(CanApply)); Raise(nameof(ShowProgress)); Raise(nameof(ShowNotRun)); Raise(nameof(ShowEmptyText)); Raise(nameof(ShowDryRunText)); }

    private void Clear(string? message)
    {
        _result = null; Fans.Clear(); Notes.Clear(); Error = null; Message = message;
        Raise(nameof(HasNotes)); Changed();
    }

    public async Task RunAsync()
    {
        if (Running) return;
        Clear(null); Log.Clear();
        Running = true;
        _cts = new CancellationTokenSource();
        var progress = new Progress<string>(m => Log.Add(m));
        try
        {
            var r = await _svc.RunAutoConfigAsync(progress, _cts.Token);
            Show(r);
        }
        catch (OperationCanceledException)
        {
            Log.Add("Cancelled."); Message = "Cancelled. The current profile is unchanged.";
        }
        catch (Exception e)
        {
            Error = e.Message;
        }
        finally { _cts.Dispose(); _cts = null; Running = false; }
    }

    /// <summary>Called on the UI thread with a finished run.</summary>
    public void Show(AutoConfigResult r)
    {
        _result = r;
        Fans.Clear(); Notes.Clear();
        if (!r.Ok)
        {
            Error = r.Error ?? "Auto-configure failed.";
            _result = null;
        }
        else
        {
            Error = null;
            var remaining = r.Notes.ToList();
            foreach (var e in r.Proposed?.Fans ?? [])
            {
                var fan = _svc.Fans.FirstOrDefault(f => f.Id == e.FanId);
                var name = fan?.Name ?? e.FanId;
                var prefix = name + ": ";
                var fixes = remaining.Where(n => n.StartsWith(prefix, StringComparison.Ordinal)).ToList();
                remaining.RemoveAll(n => n.StartsWith(prefix, StringComparison.Ordinal));
                Fans.Add(new FanResultViewModel(name, Fmt.Source(e.Source), $"Stall at {e.StallDutyPct:0}% duty", e.Reason,
                    fixes.Select(x => x[prefix.Length..]).ToList(), e.Curve));
            }
            foreach (var n in remaining) Notes.Add(n);
        }
        Raise(nameof(HasNotes)); Changed();
    }

    private void ApplyResult()
    {
        if (_result?.Proposed is not { } p || !CanApply) return;
        try { _svc.ApplyProfile(p); }
        catch (Exception e) { Error = "Could not save the profile: " + e.Message; Message = null; return; } // old profile stays active
        Clear("Applied. The new profile is active and saved.");
    }
}
