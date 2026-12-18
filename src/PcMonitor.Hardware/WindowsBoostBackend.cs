using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using PcMonitor.Core.Boost;

namespace PcMonitor.Hardware;

/// <summary>NVML for the GPU, powercfg for the plan, Win32 for processes. Every GPU failure means "GPU unavailable": logged once, never thrown from reads.</summary>
public sealed partial class WindowsBoostBackend(Action<string>? log = null) : IBoostBackend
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

    // --- power plan ---

    private static string Powercfg(string args)
    {
        using var p = Process.Start(new ProcessStartInfo("powercfg", args) { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!;
        var o = p.StandardOutput.ReadToEnd();
        if (!p.WaitForExit(5000)) { try { p.Kill(); } catch { } throw new TimeoutException("powercfg timed out"); }
        if (p.ExitCode != 0) throw new InvalidOperationException($"powercfg {args} failed ({o.Trim()})");
        return o;
    }

    public string? GetPowerPlan() => PowerPlanText.Parse(Powercfg("/getactivescheme"));
    public void SetPowerPlan(string guid) => Powercfg("/setactive " + guid);

    // Undocumented but stable powrprof calls behind the Settings "Power mode" slider (Windows 10 1709+).
    [DllImport("powrprof.dll")] static extern uint PowerGetEffectiveOverlayScheme(out Guid mode);
    [DllImport("powrprof.dll")] static extern uint PowerSetActiveOverlayScheme(Guid mode);
    public string? GetPowerMode()
    {
        try { return PowerGetEffectiveOverlayScheme(out var g) == 0 ? g.ToString() : null; }
        catch (Exception) { return null; } // entry point missing on old Windows
    }
    public void SetPowerMode(string guid)
    {
        var rc = PowerSetActiveOverlayScheme(Guid.Parse(guid));
        if (rc != 0) throw new InvalidOperationException($"PowerSetActiveOverlayScheme returned {rc}");
    }

    // --- processes ---

    public ProcessPriorityClass? SetPriority(int pid, ProcessPriorityClass cls)
    {
        try { using var p = Process.GetProcessById(pid); var prev = p.PriorityClass; p.PriorityClass = cls; return prev; }
        catch { return null; }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry
    {
        public uint dwSize, cntUsage, th32ProcessID; public UIntPtr th32DefaultHeapID; public uint th32ModuleID, cntThreads, th32ParentProcessID;
        public int pcPriClassBase; public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool Process32FirstW(IntPtr h, ref ProcessEntry e);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool Process32NextW(IntPtr h, ref ProcessEntry e);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageNameW(IntPtr h, uint flags, char[] name, ref uint size);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);

    public IReadOnlyList<ProcInfo> Processes()
    {
        var list = new List<ProcInfo>();
        var snap = CreateToolhelp32Snapshot(2, 0); // TH32CS_SNAPPROCESS
        if (snap == IntPtr.Zero || snap == new IntPtr(-1)) return list;
        try
        {
            var e = new ProcessEntry { dwSize = (uint)Marshal.SizeOf<ProcessEntry>() };
            for (var ok = Process32FirstW(snap, ref e); ok; ok = Process32NextW(snap, ref e))
                list.Add(new ProcInfo((int)e.th32ProcessID, (int)e.th32ParentProcessID, e.szExeFile, ImagePath(e.th32ProcessID)));
        }
        finally { CloseHandle(snap); }
        return list;
    }

    private static string? ImagePath(uint pid)
    {
        if (pid == 0) return null;
        var h = OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION
        if (h == IntPtr.Zero) return null;
        try
        {
            var buf = new char[1024]; var n = (uint)buf.Length;
            return QueryFullProcessImageNameW(h, 0, buf, ref n) ? new string(buf, 0, (int)n) : null;
        }
        finally { CloseHandle(h); }
    }

    // --- Steam ---

    public IReadOnlyList<string> SteamCommonFolders()
    {
        try
        {
            var steam = (Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam")?.GetValue("SteamPath") as string)?.Replace('/', '\\');
            if (steam is null) return [];
            var libs = new List<string> { steam };
            var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
            if (File.Exists(vdf))
                libs.AddRange(PathLine().Matches(File.ReadAllText(vdf)).Select(m => m.Groups[1].Value.Replace(@"\\", @"\")));
            return libs.Distinct(StringComparer.OrdinalIgnoreCase).Select(l => Path.Combine(l, "steamapps", "common")).Where(Directory.Exists).ToList();
        }
        catch (Exception e) { log?.Invoke("Steam libraries not read: " + e.Message); return []; }
    }

    [GeneratedRegex("\"path\"\\s+\"([^\"]+)\"")]
    private static partial Regex PathLine();
}

/// <summary>Reads pass through; every write is logged instead of done.</summary>
public sealed class DryRunBoostBackend(IBoostBackend inner, Action<string> log) : IBoostBackend
{
    public GpuState? ReadGpu() => inner.ReadGpu();
    public void SetGpu(int c, int m, int p) => log($"[dry-run] SetGpu core +{c} mem +{m} power {p / 1000} W");
    public string? GetPowerPlan() => inner.GetPowerPlan();
    public void SetPowerPlan(string guid) => log("[dry-run] SetPowerPlan " + guid);
    public string? GetPowerMode() => inner.GetPowerMode();
    public void SetPowerMode(string guid) => log("[dry-run] SetPowerMode " + guid);
    public ProcessPriorityClass? SetPriority(int pid, ProcessPriorityClass cls) { log($"[dry-run] SetPriority {pid} {cls}"); return ProcessPriorityClass.Normal; }
    public IReadOnlyList<ProcInfo> Processes() => inner.Processes();
    public IReadOnlySet<int> GpuComputePids() => inner.GpuComputePids();
    public IReadOnlyList<string> SteamCommonFolders() => inner.SteamCommonFolders();
}

[StructLayout(LayoutKind.Sequential)]
internal struct NvmlProcessInfo { public uint pid; public ulong usedGpuMemory; public uint gpuInstanceId, computeInstanceId; }

internal static class Nvml
{
    const string Dll = "nvml.dll";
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
