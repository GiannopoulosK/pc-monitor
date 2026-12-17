namespace PcMonitor.Core.Control;

public record SafetyState(bool CpuHot, bool GpuHot, bool SensorLost);

/// <summary>
/// Latches CPU/GPU "hot" at triggerC and releases below releaseC (hysteresis).
/// Reports SensorLost once a temperature has been missing for longer than lossTimeout.
/// </summary>
public sealed class SafetyOverride
{
    private readonly double _triggerC;
    private readonly double _releaseC;
    private readonly TimeSpan _lossTimeout;
    private bool _cpuHot;
    private bool _gpuHot;
    private DateTime? _cpuLostSince;
    private DateTime? _gpuLostSince;

    public SafetyOverride(double triggerC = 60, double releaseC = 57, TimeSpan? lossTimeout = null)
    {
        _triggerC = triggerC;
        _releaseC = releaseC;
        _lossTimeout = lossTimeout ?? TimeSpan.FromSeconds(3);
    }

    public SafetyState Update(double? cpuC, double? gpuC, DateTime now)
    {
        _cpuHot = Latch(_cpuHot, cpuC);
        _gpuHot = Latch(_gpuHot, gpuC);
        bool cpuLost = TrackLoss(cpuC, now, ref _cpuLostSince);
        bool gpuLost = TrackLoss(gpuC, now, ref _gpuLostSince);
        return new SafetyState(_cpuHot, _gpuHot, cpuLost || gpuLost);
    }

    private static bool IsValid(double? c) => c.HasValue && !double.IsNaN(c.Value);

    private bool Latch(bool hot, double? c)
    {
        if (!IsValid(c)) return hot;
        return hot ? c!.Value >= _releaseC : c!.Value >= _triggerC;
    }

    private bool TrackLoss(double? c, DateTime now, ref DateTime? lostSince)
    {
        if (IsValid(c))
        {
            lostSince = null;
            return false;
        }
        lostSince ??= now;
        return now - lostSince.Value > _lossTimeout;
    }
}
