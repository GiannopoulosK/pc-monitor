using PcMonitor.Core.Hardware;
using PcMonitor.Core.Profiles;

namespace PcMonitor.Core.Control;

public sealed class ControlLoop : IDisposable
{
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
                var snap = _hw.Read();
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
                Mode = forced ? "Safety 100%" : idle ? "Idle" : "Normal";
                if (idle) duties = IdleMode.Apply(duties, _hw.Fans, _profile() ?? Empty, _log, ref _idleLogged);
                foreach (var (id, pct) in duties) _hw.SetDuty(id, pct);

                // A stale heartbeat lets the external guard restore BIOS control, which is safe; don't fail the tick.
                try { File.WriteAllText(_heartbeatPath, now.UtcTicks.ToString()); }
                catch (Exception e) { _log?.Invoke("Heartbeat write failed: " + e.Message); }
                try { Ticked?.Invoke(snap, duties); }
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
