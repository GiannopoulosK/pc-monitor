using PcMonitor.Core.Hardware;
using PcMonitor.Core.Profiles;

namespace PcMonitor.Core.Control;

/// <summary>Dashboard buttons. Standard follows the profile; Silent stops every fan until the trigger; Full runs 100% until it is cool.</summary>
public enum FanMode { Standard, Silent, Full }

public sealed class ControlLoop : IDisposable
{
    /// <summary>Full mode ends on its own when the hotter of CPU and GPU drops below this.</summary>
    public const double FullExitC = 27;

    private static readonly TimeSpan Window = TimeSpan.FromSeconds(5);
    private static readonly Profile Empty = new(DateTime.MinValue, "", Array.Empty<FanProfileEntry>());

    private readonly IHardwareBackend _hw;
    private readonly Func<Profile?> _profile;
    private readonly Func<Settings> _settings;
    private readonly string _heartbeatPath;
    private readonly TimeProvider _time;
    private readonly Action<string>? _log;
    private readonly object _lock = new();
    private readonly List<(DateTimeOffset At, double? Cpu, double? Gpu)> _window = new();
    private readonly IdleMode _idle = new();
    private bool _idleLogged;
    private SafetyOverride? _safety;
    private (double, double) _safetyCfg;
    private ITimer? _timer;
    private volatile bool _stopped;
    private volatile bool _suspended;

    /// <summary>Warnings from the latest tick (e.g. a fan missing from the profile); read inside Ticked or after it.</summary>
    public volatile IReadOnlyList<string> Warnings = Array.Empty<string>();

    /// <summary>"Normal", "Idle" or "Safety 100%" as of the latest tick.</summary>
    public volatile string Mode = "Normal";

    /// <summary>Set by the dashboard buttons; falls back to Standard by itself (see <see cref="FanMode"/>).</summary>
    public volatile FanMode Manual = FanMode.Standard;

    /// <summary>Per-fan mode (dashboard I / II / III); beats <see cref="Manual"/> for that fan, with the same end rules.</summary>
    public readonly System.Collections.Concurrent.ConcurrentDictionary<string, FanMode> PerFan = new();

    public event Action<SensorSnapshot, IReadOnlyDictionary<string, double>>? Ticked;

    public ControlLoop(IHardwareBackend hw, Func<Profile?> profile, Func<Settings> settings, string heartbeatPath,
        TimeProvider time, Action<string>? log = null)
        => (_hw, _profile, _settings, _heartbeatPath, _time, _log) = (hw, profile, settings, heartbeatPath, time, log);

    public void Start()
    {
        lock (_lock)
        {
            _stopped = false;
            _timer ??= _time.CreateTimer(_ => TimerTick(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        }
    }

    // Timer.Dispose does not cancel callbacks already queued, so re-check _stopped before and inside the lock.
    internal void TimerTick()
    {
        if (_stopped) return;
        lock (_lock)
        {
            if (_stopped) return;
            TickOnce();
        }
    }

    public void Stop()
    {
        lock (_lock)
        {
            _stopped = true;
            _timer?.Dispose();
            _timer = null;
            foreach (var f in _hw.Fans.Where(f => f.Controllable))
            {
                try { _hw.RestoreDefault(f.Id); }
                catch (Exception e) { _log?.Invoke($"RestoreDefault {f.Id} failed: {e.Message}"); }
            }
        }
    }

    /// <summary>While suspended, ticks only write the heartbeat (keeps the guard quiet); nothing is read or set.</summary>
    // Under the lock so an in-flight tick has finished its writes by the time Suspend returns.
    public void Suspend() { lock (_lock) _suspended = true; }

    public void Resume() { lock (_lock) _suspended = false; }

    public void Dispose() => Stop();

    public void TickOnce()
    {
        lock (_lock)
        {
            if (_suspended)
            {
                try { File.WriteAllText(_heartbeatPath, _time.GetUtcNow().UtcTicks.ToString()); }
                catch (Exception e) { _log?.Invoke("Heartbeat write failed: " + e.Message); }
                return;
            }
            try
            {
                var s = _settings();
                var raw = _hw.Read();
                // No GPU in the PC (or a laptop GPU that is asleep) is not a lost sensor: the CPU decides alone.
                var snap = _hw.HasGpu ? raw : raw with { GpuTempC = raw.CpuTempC, GpuLoadPct = raw.GpuLoadPct ?? 0 };
                var now = _time.GetUtcNow();

                if (_safety is null || _safetyCfg != (s.TriggerC, s.ReleaseC))
                {
                    _safety = new SafetyOverride(s.TriggerC, s.ReleaseC);
                    _safetyCfg = (s.TriggerC, s.ReleaseC);
                }
                var state = _safety.Update(snap.CpuTempC, snap.GpuTempC, now.UtcDateTime);

                _window.Add((now, snap.CpuTempC, snap.GpuTempC));
                _window.RemoveAll(w => now - w.At >= Window);
                // A missing sensor falls back to the trigger temp so curves read 100% (SafetyOverride covers the >3 s case).
                var cpu = Avg(_window.Select(w => w.Cpu), snap.CpuTempC) ?? s.TriggerC;
                var gpu = Avg(_window.Select(w => w.Gpu), snap.GpuTempC) ?? s.TriggerC;

                var duties = DutyPlanner.Compute(_profile() ?? Empty, _hw.Fans, cpu, gpu, state, out var warnings);
                Warnings = warnings;
                var forced = state.SensorLost || state.CpuHot || state.GpuHot;
                var idle = _idle.Update(snap, s, now, forced);
                if (Manual == FanMode.Silent && forced) { Manual = FanMode.Standard; _log?.Invoke("Silent mode ended: the trigger temperature was reached."); }
                if (Manual == FanMode.Full && snap.CpuTempC is { } c && Math.Max(c, snap.GpuTempC ?? 0) < FullExitC)
                { Manual = FanMode.Standard; _log?.Invoke($"Full mode ended: below {FullExitC} \u00b0C."); }
                foreach (var (id, m) in PerFan) // per-fan Silent and Full end on the same rules as the global ones
                    if ((m == FanMode.Silent && forced) || (m == FanMode.Full && snap.CpuTempC is { } c2 && Math.Max(c2, snap.GpuTempC ?? 0) < FullExitC))
                        PerFan.TryRemove(id, out _);
                var curve = duties;
                var manual = forced ? FanMode.Standard : Manual; // the 100% safety rule always wins
                Mode = forced ? "Safety 100%" : manual == FanMode.Silent ? "Silent" : manual == FanMode.Full ? "Full" : idle ? "Idle" : "Normal";
                if (manual != FanMode.Standard)
                    duties = _hw.Fans.Where(f => f.Controllable).ToDictionary(f => f.Id, _ => manual == FanMode.Full ? 100.0 : 0.0);
                else if (idle) duties = IdleMode.Apply(duties, _hw.Fans, _profile() ?? Empty, _log, ref _idleLogged);
                if (!forced && !PerFan.IsEmpty)
                {
                    var own = new Dictionary<string, double>(duties);
                    foreach (var (id, m) in PerFan)
                        if (own.ContainsKey(id))
                            own[id] = m == FanMode.Full ? 100 : m == FanMode.Silent ? 0 : curve.GetValueOrDefault(id, own[id]);
                    duties = own;
                }
                foreach (var (id, pct) in duties) _hw.SetDuty(id, pct);

                // A stale heartbeat lets the external guard restore BIOS control, which is safe; don't fail the tick.
                try { File.WriteAllText(_heartbeatPath, now.UtcTicks.ToString()); }
                catch (Exception e) { _log?.Invoke("Heartbeat write failed: " + e.Message); }
                try { Ticked?.Invoke(raw, duties); }
                catch (Exception e) { _log?.Invoke("Ticked handler failed: " + e.Message); }
            }
            catch (Exception e)
            {
                _log?.Invoke("Control tick failed, fans to 100%: " + e);
                foreach (var f in _hw.Fans.Where(f => f.Controllable))
                {
                    try { _hw.SetDuty(f.Id, 100); }
                    catch (Exception e2) { _log?.Invoke($"SetDuty 100 {f.Id} failed: {e2.Message}"); }
                }
            }
        }
    }

    private static double? Avg(IEnumerable<double?> v, double? raw)
    {
        var l = v.Where(x => x.HasValue && !double.IsNaN(x.Value)).Select(x => x!.Value).ToList();
        if (l.Count > 0) return l.Average();
        return raw.HasValue && !double.IsNaN(raw.Value) ? raw : null;
    }
}
