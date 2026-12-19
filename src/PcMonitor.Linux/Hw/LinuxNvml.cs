using System.Runtime.InteropServices;

namespace PcMonitor.Linux.Hw;

/// <summary>NVIDIA sensors and fans. Separate from NvmlGpu (boost), which gives up for good where a laptop has no power limit.</summary>
public sealed class LinuxNvml(string root = "/", Action<string>? log = null)
{
    const string Dll = "libnvidia-ml.so.1";
    const int MaxTries = 3;
    private IntPtr _dev;
    private bool _ready;
    private int _tries;
    private readonly string? _pci = FindCard(root);

    public readonly record struct Reading(double? TempC, double? LoadPct, double? ClockMhz);
    public readonly record struct FanState(double? Rpm, double? DutyPct);

    /// <summary>An NVIDIA display card is on the PCI bus (whether or not its driver library is there).</summary>
    public bool CardPresent => _pci is not null;

    /// <summary>Any NVML call would wake a sleeping laptop GPU and drain the battery, so look here first.</summary>
    // shortcut: once awake, our own readings may keep the card awake; pause them when it is idle if laptops show that.
    public bool Asleep => _pci is not null && Sys.Text(Path.Combine(_pci, "power", "runtime_status")) == "suspended";

    private static string? FindCard(string root)
    {
        try
        {
            return Directory.EnumerateDirectories(Path.Combine(root, "sys/bus/pci/devices")).FirstOrDefault(d =>
                Sys.Text(Path.Combine(d, "vendor")) == "0x10de" && Sys.Text(Path.Combine(d, "class"))?.StartsWith("0x03") == true);
        }
        catch { return null; }
    }

    private bool Ready()
    {
        if (_pci is null || Asleep) return false;
        if (_ready) return true;
        if (_tries >= MaxTries) return false;
        _tries++;
        try
        {
            var rc = nvmlInit_v2();
            if (rc == 0) rc = nvmlDeviceGetHandleByIndex_v2(0, out _dev);
            if (rc != 0) throw new InvalidOperationException("code " + rc);
            return _ready = true;
        }
        catch (Exception e) { log?.Invoke("NVIDIA sensors not available: " + e.Message); return false; }
    }

    public Reading? Read()
    {
        if (!Ready()) return null;
        double? t = nvmlDeviceGetTemperature(_dev, 0, out var temp) == 0 ? temp : null;
        double? l = nvmlDeviceGetUtilizationRates(_dev, out var u) == 0 ? u.Gpu : null;
        double? c = nvmlDeviceGetClockInfo(_dev, 0, out var mhz) == 0 ? mhz : null;
        return new Reading(t, l, c);
    }

    public string? Name()
    {
        if (!Ready()) return null;
        var b = new byte[96];
        return nvmlDeviceGetName(_dev, b, (uint)b.Length) == 0 ? System.Text.Encoding.UTF8.GetString(b).TrimEnd('\0') : null;
    }

    public int FanCount()
    {
        try { return Ready() && nvmlDeviceGetNumFans(_dev, out var n) == 0 ? (int)n : 0; }
        catch (EntryPointNotFoundException) { return 0; }
    }

    public FanState ReadFan(int i)
    {
        if (!Ready()) return default;
        double? duty = nvmlDeviceGetFanSpeed_v2(_dev, (uint)i, out var pct) == 0 ? pct : null;
        double? rpm = null;
        try
        {
            var s = new FanSpeedInfo { Version = (uint)Marshal.SizeOf<FanSpeedInfo>() | (1u << 24), Fan = (uint)i };
            if (nvmlDeviceGetFanSpeedRPM(_dev, ref s) == 0) rpm = s.Speed;
        }
        catch (EntryPointNotFoundException) { } // older driver
        return new FanState(rpm, duty);
    }

    /// <summary>0 hands the fan to the driver, which stops it when cool; anything else is at least the card's own minimum.</summary>
    public void SetFan(int i, double pct)
    {
        if (!Ready()) throw new IOException("the NVIDIA card is not available");
        if (pct <= 0) { AutoFan(i); return; }
        uint min = 30, max = 100;
        try { if (nvmlDeviceGetMinMaxFanSpeed(_dev, out var lo, out var hi) == 0) (min, max) = (lo, hi); }
        catch (EntryPointNotFoundException) { }
        var rc = nvmlDeviceSetFanSpeed_v2(_dev, (uint)i, (uint)Math.Clamp(Math.Round(pct), min, Math.Max(min, max)));
        if (rc != 0) throw new IOException("NVIDIA fan refused, code " + rc);
    }

    public void AutoFan(int i)
    {
        if (!Ready()) return; // asleep: the driver already has it
        var rc = nvmlDeviceSetDefaultFanSpeed_v2(_dev, (uint)i);
        if (rc != 0) throw new IOException("NVIDIA fan could not go back to automatic, code " + rc);
    }

    [StructLayout(LayoutKind.Sequential)] struct Util { public uint Gpu, Mem; }
    [StructLayout(LayoutKind.Sequential)] struct FanSpeedInfo { public uint Version, Fan, Speed; }
    [DllImport(Dll)] static extern int nvmlInit_v2();
    [DllImport(Dll)] static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr dev);
    [DllImport(Dll)] static extern int nvmlDeviceGetName(IntPtr dev, byte[] name, uint length);
    [DllImport(Dll)] static extern int nvmlDeviceGetTemperature(IntPtr dev, int sensor, out uint temp);
    [DllImport(Dll)] static extern int nvmlDeviceGetUtilizationRates(IntPtr dev, out Util u);
    [DllImport(Dll)] static extern int nvmlDeviceGetClockInfo(IntPtr dev, int type, out uint mhz);
    [DllImport(Dll)] static extern int nvmlDeviceGetNumFans(IntPtr dev, out uint n);
    [DllImport(Dll)] static extern int nvmlDeviceGetFanSpeed_v2(IntPtr dev, uint fan, out uint pct);
    [DllImport(Dll)] static extern int nvmlDeviceGetFanSpeedRPM(IntPtr dev, ref FanSpeedInfo s);
    [DllImport(Dll)] static extern int nvmlDeviceGetMinMaxFanSpeed(IntPtr dev, out uint min, out uint max);
    [DllImport(Dll)] static extern int nvmlDeviceSetFanSpeed_v2(IntPtr dev, uint fan, uint pct);
    [DllImport(Dll)] static extern int nvmlDeviceSetDefaultFanSpeed_v2(IntPtr dev, uint fan);
}
