using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using PcMonitor.Core.Boost;

namespace PcMonitor.Hardware;

/// <summary>NVML for the GPU, powercfg for the plan, Win32 for processes.</summary>
public sealed partial class WindowsBoostBackend(Action<string>? log = null) : NvmlGpu(log), IBoostBackend
{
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
