using System.Diagnostics;
using PcMonitor.Core.Profiles;

namespace PcMonitor.Core.Boost;

public record BoostStatus(BoostTarget Target, BoostPlan Plan, bool GpuApplied)
{
    public string Text => $"Boost \u00b7 {Target.Name}" + (GpuApplied
        ? $" \u00b7 GPU +{Plan.CoreMhz}/+{Plan.MemMhz} MHz, {Plan.PowerW} W" : "");
}

/// <summary>Enter after the target is seen 5 s in a row, leave 30 s after it is gone. Everything it changes is put back on leave.</summary>
public sealed class BoostController(IBoostBackend hw, string markerPath, Func<Settings> settings,
    Func<BoostTarget, BoostPlan?> planFor, Action<string>? log = null)
{
    public static readonly TimeSpan EnterAfter = TimeSpan.FromSeconds(5), LeaveAfter = TimeSpan.FromSeconds(30);

    private readonly object _lock = new();
    private DateTimeOffset? _seen, _gone;
    private BoostMarker? _marker;
    private readonly List<(int Pid, ProcessPriorityClass Prev)> _prio = [];
    private volatile BoostStatus? _active;

    public BoostStatus? Active => _active;

    public void Stop() { lock (_lock) { if (_active is not null) Leave("app exit"); } }

    public void Tick(BoostTarget? detected, bool autoConfigRunning, DateTimeOffset now)
    {
        lock (_lock)
        {
            var s = settings();
            var target = s.Boost && !autoConfigRunning ? detected : null;
            if (_active is { } a)
            {
                if (!s.Boost || autoConfigRunning) { Leave(autoConfigRunning ? "auto-configure running" : "boost turned off"); return; }
                if (target is not null && (target.Kind != a.Target.Kind || target.Name != a.Target.Name))
                { Leave("workload changed"); _seen = now; _gone = null; return; }
                if (target is null) { _gone ??= now; if (now - _gone >= LeaveAfter) Leave("workload gone"); return; }
                _gone = null;
                if (a.GpuApplied && hw.ReadGpu() is { } g && g.TempC >= s.BoostGpuTempLimitC)
                {
                    log?.Invoke($"Boost: GPU at {g.TempC:0} \u00b0C (limit {s.BoostGpuTempLimitC:0}); GPU offsets off for the rest of this boost.");
                    if (_marker is { CoreOffsetMhz: { } c, MemOffsetMhz: { } m, PowerLimitMw: { } p })
                        try { hw.SetGpu(c, m, p); } catch (Exception e) { log?.Invoke("Boost: GPU reset failed: " + e.Message); }
                    _active = a with { GpuApplied = false };
                }
                return;
            }
            if (target is null) { _seen = null; return; }
            _seen ??= now;
            if (now - _seen >= EnterAfter) Enter(target, s);
        }
    }

    private void Enter(BoostTarget t, Settings s)
    {
        try
        {
            var gpu = hw.ReadGpu();
            var plan = (planFor(t) ?? BoostPlan.Default).Clamp(s, (gpu?.DefaultPowerMw ?? 0) / 1000, (gpu?.MaxPowerMw ?? 0) / 1000);
            _marker = new BoostMarker(hw.GetPowerPlan(), gpu?.CoreOffsetMhz, gpu?.MemOffsetMhz, gpu?.PowerLimitMw, hw.GetPowerMode());
            _marker.Save(markerPath); // before the first change
            if (plan.HighPlan && s.BoostCpu)
            {
                try { hw.SetPowerPlan(BoostPlan.HighPerformanceGuid); }
                catch (Exception e)
                {
                    log?.Invoke("Boost: no High performance plan (" + e.Message + "); using power mode Best performance.");
                    try { hw.SetPowerMode(BoostPlan.BestPerformanceModeGuid); } // some laptops refuse this too; the rest of the boost still counts
                    catch (Exception e2) { log?.Invoke("Boost: power mode not changed: " + e2.Message); }
                }
            }
            foreach (var pid in t.Pids)
                if (hw.SetPriority(pid, plan.Priority) is { } prev) _prio.Add((pid, prev));
            var gpuOn = s.BoostGpuOverclock && gpu is not null && gpu.TempC < s.BoostGpuTempLimitC && plan.PowerW > 0;
            if (gpuOn) hw.SetGpu(plan.CoreMhz, plan.MemMhz, plan.PowerW * 1000);
            _active = new BoostStatus(t, plan, gpuOn);
            _seen = null; _gone = null;
            log?.Invoke(_active.Text);
        }
        catch (Exception e)
        {
            log?.Invoke("Boost: could not apply, restoring: " + e.Message);
            Leave("apply failed");
        }
    }

    private void Leave(string why)
    {
        log?.Invoke($"Boost off ({why}).");
        foreach (var (pid, prev) in _prio) { try { hw.SetPriority(pid, prev); } catch { } }
        _prio.Clear();
        var ok = _marker?.Restore(hw, log) ?? true;
        _active = null; _seen = null; _gone = null;
        if (ok) Delete(); // a failed restore keeps the marker so the next start retries
        _marker = null;
    }

    private void Delete() { try { File.Delete(markerPath); } catch { } }
}
