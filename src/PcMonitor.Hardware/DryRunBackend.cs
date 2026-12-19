using PcMonitor.Core.Hardware;

namespace PcMonitor.Hardware;

/// <summary>Forwards reads; logs writes instead of performing them.</summary>
public sealed class DryRunBackend(IHardwareBackend inner, Action<string> log) : IHardwareBackend
{
    public IReadOnlyList<FanChannel> Fans => inner.Fans;
    public SensorSnapshot Read() => inner.Read();
    public bool HasGpu => inner.HasGpu;
    public void SetDuty(string fanId, double pct) => log($"[dry-run] SetDuty {fanId} = {pct:0.#}%");
    public void RestoreDefault(string fanId) => log($"[dry-run] RestoreDefault {fanId}");
    public void Dispose() => inner.Dispose();
}
