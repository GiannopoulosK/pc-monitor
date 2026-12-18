using PcMonitor.Core.Hardware;
using PcMonitor.Core.Profiles;

namespace PcMonitor.Core.Control;

/// <summary>Quiet idle: after a calm minute, case fans stop and the CPU cooler drops to just above its stall duty.</summary>
public sealed class IdleMode
{
    private DateTimeOffset? _calmSince;
    private bool _idle;

    /// <summary>Returns whether idle is active. Safety (forced) or QuietIdle=false always resets it.</summary>
    public bool Update(SensorSnapshot snap, Settings s, DateTimeOffset now, bool forced)
    {
        double?[] loads = [snap.CpuLoadPct, snap.GpuLoadPct, snap.RamLoadPct];
        double?[] temps = [snap.CpuTempC, snap.GpuTempC];
        if (!s.QuietIdle || forced || loads.Any(l => l is null) || temps.Any(t => t is null)) return Reset();

        if (_idle)
        {
            if (loads.Any(l => l >= s.IdleLoadPct) || temps.Any(t => t >= s.IdleExitTempC)) Reset();
            return _idle;
        }
        if (loads.Any(l => l >= s.IdleLoadPct) || temps.Any(t => t >= s.IdleTempC)) return Reset();
        _calmSince ??= now;
        if (now - _calmSince >= TimeSpan.FromSeconds(s.IdleHoldSeconds)) _idle = true;
        return _idle;
    }

    private bool Reset() { _calmSince = null; return _idle = false; }

    public static IReadOnlyDictionary<string, double> Apply(IReadOnlyDictionary<string, double> duties,
        IReadOnlyList<FanChannel> fans, Profile p, Action<string>? log, ref bool logged)
    {
        double Floor(FanChannel f, double normal) =>
            p.Fans.FirstOrDefault(e => e.FanId == f.Id) is { } e ? Math.Clamp(e.StallDutyPct + 5, 0, 100) : normal;
        bool IsCpu(FanChannel f) =>
            (p.Fans.FirstOrDefault(e => e.FanId == f.Id)?.Source ?? DutyPlanner.DefaultSource(f)) == FanSource.Cpu;

        var ctl = fans.Where(f => f.Controllable && duties.ContainsKey(f.Id)).ToList();
        var noCpu = !ctl.Any(f => f.Kind == FanKind.Motherboard && IsCpu(f));
        if (noCpu && !logged)
        {
            log?.Invoke("Idle mode: no fan named CPU; keeping all fans at their lowest stable speed.");
            logged = true;
        }
        var result = new Dictionary<string, double>(duties);
        foreach (var f in ctl)
            result[f.Id] = f.Kind == FanKind.Gpu ? 0
                : noCpu || IsCpu(f) ? Floor(f, duties[f.Id]) : 0;
        return result;
    }
}
