using System.Runtime.InteropServices;
using System.Text;
using PcMonitor.Core.Boost;

namespace PcMonitor.Hardware;

/// <summary>The first NVIDIA card through NVML. Every GPU failure means "GPU unavailable": logged once, never thrown from reads.</summary>
public class NvmlGpu(Action<string>? log = null)
{
    private bool _tried, _failed;
    private IntPtr _dev;

    // --- NVML ---

    private bool Gpu()
    {
        if (_failed) return false;
        if (_tried) return true;
        _tried = true;
        try
        {
            if (Nvml.nvmlInit_v2() != 0 || Nvml.nvmlDeviceGetHandleByIndex_v2(0, out _dev) != 0) throw new InvalidOperationException("NVML init or device 0 failed");
            return true;
        }
        catch (Exception e) { _failed = true; log?.Invoke("GPU boost unavailable: " + e.Message); return false; }
    }

    private void Fail(string what, int rc) { _failed = true; log?.Invoke($"GPU boost unavailable: {what} returned {rc}."); }

    public GpuState? ReadGpu()
    {
        if (!Gpu()) return null;
        try
        {
            if (Nvml.nvmlDeviceGetTemperature(_dev, 0, out var t) != 0) { Fail("temperature", 1); return null; }
            Nvml.nvmlDeviceGetClockInfo(_dev, 0, out var core); Nvml.nvmlDeviceGetClockInfo(_dev, 2, out var mem);
            if (Nvml.GetOffset(_dev, Nvml.ClockGraphics, out var co) != 0) co = 0;
            if (Nvml.GetOffset(_dev, Nvml.ClockMem, out var mo) != 0) mo = 0;
            var rc = Nvml.nvmlDeviceGetPowerManagementLimit(_dev, out var lim);
            if (rc != 0) { Fail("power limit", rc); return null; }
            Nvml.nvmlDeviceGetPowerManagementDefaultLimit(_dev, out var def);
            rc = Nvml.nvmlDeviceGetPowerManagementLimitConstraints(_dev, out _, out var max);
            if (rc != 0) { Fail("power constraints", rc); return null; }
            return new GpuState(t, (int)core, (int)mem, co, mo, (int)lim, (int)def, (int)max);
        }
        catch (Exception e) { _failed = true; log?.Invoke("GPU boost unavailable: " + e.Message); return null; }
    }

    public void SetGpu(int coreOffsetMhz, int memOffsetMhz, int powerLimitMw)
    {
        if (!Gpu()) return;
        Check("SetClockOffsets(graphics)", Nvml.SetOffset(_dev, Nvml.ClockGraphics, coreOffsetMhz));
        Check("SetClockOffsets(memory)", Nvml.SetOffset(_dev, Nvml.ClockMem, memOffsetMhz));
        Check("SetPowerManagementLimit", Nvml.nvmlDeviceSetPowerManagementLimit(_dev, (uint)powerLimitMw));
    }

    private static void Check(string what, int rc) { if (rc != 0) throw new InvalidOperationException($"NVML {what} returned {rc}"); }

    public IReadOnlySet<int> GpuComputePids()
    {
        if (!Gpu()) return new HashSet<int>();
        try
        {
            uint n = 32;
            for (var attempt = 0; attempt < 3; attempt++)
            {
                var buf = new NvmlProcessInfo[n];
                var rc = Nvml.nvmlDeviceGetComputeRunningProcesses_v3(_dev, ref n, buf);
                if (rc == 0) return buf.Take((int)n).Select(p => (int)p.pid).ToHashSet();
                if (rc != 7) break; // 7 = insufficient size, n now holds the needed count
                n += 8;
            }
        }
        catch (Exception e) { log?.Invoke("GPU process list failed: " + e.Message); }
        return new HashSet<int>();
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct NvmlProcessInfo { public uint pid; public ulong usedGpuMemory; public uint gpuInstanceId, computeInstanceId; }

internal static class Nvml
{
#if PCM_LINUX
    const string Dll = "libnvidia-ml.so.1";
#else
    const string Dll = "nvml.dll";
#endif
    [DllImport(Dll)] public static extern int nvmlInit_v2();
    [DllImport(Dll)] public static extern int nvmlShutdown();
    [DllImport(Dll)] public static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr dev);
    [DllImport(Dll)] public static extern int nvmlDeviceGetTemperature(IntPtr dev, int sensor, out uint temp);
    [DllImport(Dll)] public static extern int nvmlDeviceGetClockInfo(IntPtr dev, int type, out uint mhz);
    // nvml*ClkVfOffset returns NOT_SUPPORTED on GeForce under Windows; the struct API works (tested on the RTX 3060, driver 621).
    public const int ClockGraphics = 0, ClockMem = 2;
    [StructLayout(LayoutKind.Sequential)]
    public struct ClockOffset { public uint version; public int type, pstate, clockOffsetMHz, minClockOffsetMHz, maxClockOffsetMHz; }
    [DllImport(Dll)] private static extern int nvmlDeviceGetClockOffsets(IntPtr dev, ref ClockOffset o);
    [DllImport(Dll)] private static extern int nvmlDeviceSetClockOffsets(IntPtr dev, ref ClockOffset o);
    private static ClockOffset Make(int type) => new() { version = (uint)Marshal.SizeOf<ClockOffset>() | (1u << 24), type = type, pstate = 0 };
    public static int GetOffset(IntPtr dev, int type, out int mhz) { var o = Make(type); var r = nvmlDeviceGetClockOffsets(dev, ref o); mhz = o.clockOffsetMHz; return r; }
    public static int SetOffset(IntPtr dev, int type, int mhz) { var o = Make(type); o.clockOffsetMHz = mhz; return nvmlDeviceSetClockOffsets(dev, ref o); }
    [DllImport(Dll)] public static extern int nvmlDeviceGetPowerManagementLimit(IntPtr dev, out uint mw);
    [DllImport(Dll)] public static extern int nvmlDeviceGetPowerManagementDefaultLimit(IntPtr dev, out uint mw);
    [DllImport(Dll)] public static extern int nvmlDeviceGetPowerManagementLimitConstraints(IntPtr dev, out uint min, out uint max);
    [DllImport(Dll)] public static extern int nvmlDeviceSetPowerManagementLimit(IntPtr dev, uint mw);
    [DllImport(Dll)] public static extern int nvmlDeviceGetComputeRunningProcesses_v3(IntPtr dev, ref uint count, [Out] NvmlProcessInfo[] infos);
}
