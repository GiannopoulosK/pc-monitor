namespace PcMonitor.Core.Hardware;

public enum FanKind { Motherboard, Gpu }

/// <param name="OnOff">The fan only switches between full speed and its own automatic curve (many laptops): a duty
/// of 100 means full speed and anything less means automatic. It has no stall speed, so auto-configure leaves it out.</param>
public record FanChannel(string Id, string Name, FanKind Kind, bool Controllable, bool OnOff = false);

public record SensorSnapshot(DateTime At, double? CpuTempC, double? GpuTempC, double? CpuLoadPct,
    double? GpuLoadPct, double? CpuClockMhz, double? GpuClockMhz,
    IReadOnlyDictionary<string, double?> FanRpm, IReadOnlyDictionary<string, double?> FanDutyPct, double? RamLoadPct = null);

public interface IHardwareBackend : IDisposable
{
    IReadOnlyList<FanChannel> Fans { get; }
    SensorSnapshot Read();
    /// <summary>False when this PC has no GPU sensor, or its laptop GPU is asleep; true keeps "no GPU temperature" a fault.</summary>
    bool HasGpu => true;
    void SetDuty(string fanId, double pct);   // 0..100
    void RestoreDefault(string fanId);        // back to BIOS/driver control
}
