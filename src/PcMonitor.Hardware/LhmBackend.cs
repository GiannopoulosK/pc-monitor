using LibreHardwareMonitor.Hardware;
using PcMonitor.Core.Hardware;

namespace PcMonitor.Hardware;

public sealed class LhmBackend : IHardwareBackend
{
    private readonly Computer _computer;
    private readonly object _gate = new();
    private readonly Dictionary<string, ISensor> _controls = new();
    private readonly List<FanChannel> _fans = new();
    private readonly List<string> _diagnostics = new();
    private bool _disposed;

    public IReadOnlyList<FanChannel> Fans => _fans;
    public IReadOnlyList<string> Diagnostics => _diagnostics;

    public LhmBackend(IReadOnlyDictionary<string, string>? fanNames = null)
    {
        _computer = new Computer { IsCpuEnabled = true, IsGpuEnabled = true, IsMotherboardEnabled = true, IsControllerEnabled = true, IsMemoryEnabled = true };
        try { _computer.Open(); }
        catch (Exception ex) { _diagnostics.Add($"Computer.Open failed: {ex.GetType().Name}: {ex.Message}"); }

        try
        {
            foreach (var hw in AllHardware())
            {
                hw.Update();
                foreach (var s in hw.Sensors.Where(s => s.SensorType == SensorType.Control))
                {
                    var id = s.Identifier.ToString();
                    var kind = hw.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel
                        ? FanKind.Gpu : FanKind.Motherboard;
                    _controls[id] = s;
                    _fans.Add(new FanChannel(id, fanNames is not null && fanNames.TryGetValue(id, out var n) ? n : s.Name, kind, s.Control != null));
                }
            }
        }
        catch (Exception ex) { _diagnostics.Add($"Sensor scan failed: {ex.GetType().Name}: {ex.Message}"); }

        if (_fans.Count == 0)
            _diagnostics.Add("No fan control sensors found. Is PawnIO installed and the app running as admin?");
        else if (!_fans.Any(f => f.Kind == FanKind.Motherboard))
            _diagnostics.Add("No motherboard fan controls found. Is PawnIO installed and the app running as admin?");
        if (!_fans.Any(f => f.Controllable))
            _diagnostics.Add("No controllable fans: every fan is read-only.");
        try
        {
            if (!AllSensors().Any(s => s is { SensorType: SensorType.Temperature, Name: "CPU Package" }))
                _diagnostics.Add("CPU Package temperature sensor not found (driver/admin missing?).");
            if (!AllSensors().Any(s => s is { SensorType: SensorType.Temperature, Name: "GPU Core" }))
                _diagnostics.Add("GPU Core temperature sensor not found.");
        }
        catch (Exception ex) { _diagnostics.Add($"Sensor check failed: {ex.GetType().Name}: {ex.Message}"); }
    }

    /// <summary>Non-finite is rejected (NaN could be written as 0 and stop a fan); finite values clamp to 0..100.</summary>
    internal static double ClampDuty(double pct)
        => double.IsFinite(pct) ? Math.Clamp(pct, 0, 100) : throw new ArgumentOutOfRangeException(nameof(pct), pct, "Duty must be finite");

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    /// <summary>
    /// RPM pairing assumption (spike must verify): a Control sensor ".../control/N" pairs with the
    /// Fan sensor ".../fan/N" on the same hardware. Returns null if not a control identifier.
    /// </summary>
    internal static string? RpmIdFor(string controlId)
        => controlId.Contains("/control/") ? controlId.Replace("/control/", "/fan/") : null;

    private IEnumerable<IHardware> AllHardware()
    {
        foreach (var h in _computer.Hardware)
        {
            yield return h;
            foreach (var sub in h.SubHardware) yield return sub;
        }
    }

    private IEnumerable<ISensor> AllSensors() => AllHardware().SelectMany(h => h.Sensors);

    public SensorSnapshot Read()
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            foreach (var hw in AllHardware()) hw.Update();
            var sensors = AllSensors().ToList();

            double? Val(SensorType t, string name) => sensors.FirstOrDefault(s => s.SensorType == t && s.Name == name)?.Value;
            double? Max(SensorType t, string prefix, HardwareType[] hws) =>
                sensors.Where(s => s.SensorType == t && s.Name.StartsWith(prefix) && hws.Contains(s.Hardware.HardwareType))
                       .Select(s => s.Value).Where(v => v.HasValue).Select(v => (double?)v!.Value).DefaultIfEmpty(null).Max();

            var rpm = new Dictionary<string, double?>();
            var duty = new Dictionary<string, double?>();
            foreach (var (id, ctl) in _controls)
            {
                duty[id] = ctl.Value;
                var rpmId = RpmIdFor(id);
                rpm[id] = rpmId is null ? null
                    : sensors.FirstOrDefault(s => s.SensorType == SensorType.Fan && s.Identifier.ToString() == rpmId)?.Value;
            }

            var gpus = new[] { HardwareType.GpuNvidia, HardwareType.GpuAmd, HardwareType.GpuIntel };
            return new SensorSnapshot(DateTime.UtcNow,
                Val(SensorType.Temperature, "CPU Package"), Val(SensorType.Temperature, "GPU Core"),
                Val(SensorType.Load, "CPU Total"), Val(SensorType.Load, "GPU Core"),
                Max(SensorType.Clock, "CPU Core", new[] { HardwareType.Cpu }),
                Max(SensorType.Clock, "GPU Core", gpus),
                rpm, duty, sensors.FirstOrDefault(s => s.SensorType == SensorType.Load && s.Name == "Memory"
                    && s.Hardware.HardwareType == HardwareType.Memory && !s.Hardware.Name.StartsWith("Virtual"))?.Value); // physical RAM, as Task Manager shows
        }
    }

    private ISensor Controllable(string fanId)
    {
        if (!_controls.TryGetValue(fanId, out var s)) throw new KeyNotFoundException($"Unknown fan id {fanId}");
        if (s.Control is null) throw new InvalidOperationException($"Fan {fanId} is not controllable");
        return s;
    }

    public void SetDuty(string fanId, double pct)
    {
        var v = ClampDuty(pct);
        lock (_gate) { ThrowIfDisposed(); Controllable(fanId).Control!.SetSoftware((float)v); }
    }

    public void RestoreDefault(string fanId)
    {
        lock (_gate) { ThrowIfDisposed(); Controllable(fanId).Control!.SetDefault(); }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            foreach (var f in _fans.Where(f => f.Controllable))
                try { _controls[f.Id].Control!.SetDefault(); } catch { /* keep restoring the rest */ }
            try { _computer.Close(); } catch { }
        }
    }
}
