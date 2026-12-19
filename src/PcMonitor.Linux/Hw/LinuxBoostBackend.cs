using System.Diagnostics;
using System.Text.RegularExpressions;
using PcMonitor.Core.Boost;
using PcMonitor.Hardware;

namespace PcMonitor.Linux.Hw;

/// <summary>GPU reads through NVML, power profile through power-profiles-daemon, the rest through the root helper.</summary>
public sealed partial class LinuxBoostBackend(Func<string, string?> helper, string root = "/", Action<string>? log = null) : NvmlGpu(log), IBoostBackend
{
    private readonly LinuxNvml _card = new(root);
    private bool CardAwake => _card.CardPresent && !_card.Asleep;

    public new GpuState? ReadGpu() => CardAwake ? base.ReadGpu() : null;
    public new IReadOnlySet<int> GpuComputePids() => CardAwake ? base.GpuComputePids() : new HashSet<int>();
    public new void SetGpu(int core, int mem, int powerMw) { if (helper($"gpu {core} {mem} {powerMw}") is { } e) throw new InvalidOperationException(e); }

    // --- power profile: "power-saver", "balanced" or "performance" ---

    private static string Profiles(params string[] args)
    {
        var i = new ProcessStartInfo("powerprofilesctl") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) i.ArgumentList.Add(a);
        using var p = Process.Start(i)!;
        var err = p.StandardError.ReadToEndAsync();
        var o = p.StandardOutput.ReadToEndAsync();
        if (!p.WaitForExit(5000)) { try { p.Kill(); } catch { } throw new TimeoutException("powerprofilesctl timed out"); }
        if (p.ExitCode != 0) throw new InvalidOperationException(err.Result.Trim().Split('\n')[^1]);
        return o.Result.Trim();
    }

    public string? GetPowerPlan() { try { return Profiles("get") is { Length: > 0 } s ? s : null; } catch { return null; } }
    public void SetPowerPlan(string guid) => Profiles("set", guid == BoostPlan.HighPerformanceGuid ? "performance" : guid);
    public string? GetPowerMode() => null;
    /// <summary>The fallback on Windows. Nothing to do here, and it must not fail or the rest of the boost is undone.</summary>
    public void SetPowerMode(string guid) => log?.Invoke("Boost: this PC has no performance profile; the CPU stays as it is.");

    // --- processes ---

    private static int NiceOf(ProcessPriorityClass c) => c switch
    {
        ProcessPriorityClass.High or ProcessPriorityClass.RealTime => -10,
        ProcessPriorityClass.AboveNormal => -5,
        ProcessPriorityClass.BelowNormal => 5,
        ProcessPriorityClass.Idle => 19,
        _ => 0,
    };

    public ProcessPriorityClass? SetPriority(int pid, ProcessPriorityClass cls)
    {
        if (Stat(pid) is not { } s) return null;
        var before = s.Nice switch
        {
            <= -10 => ProcessPriorityClass.High,
            < 0 => ProcessPriorityClass.AboveNormal,
            0 => ProcessPriorityClass.Normal,
            < 19 => ProcessPriorityClass.BelowNormal,
            _ => ProcessPriorityClass.Idle,
        };
        return helper($"nice {pid} {NiceOf(cls)}") is null ? before : null;
    }

    private (string Comm, int Parent, int Nice)? Stat(int pid)
    {
        // "12 (name, may hold ) and spaces) S ppid ...": split after the last bracket; nice is field 19
        var t = Sys.Text(Path.Combine(root, $"proc/{pid}/stat"));
        int a = t?.IndexOf('(') ?? -1, b = t?.LastIndexOf(')') ?? -1;
        if (a < 0 || b < a) return null;
        var f = t![(b + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return f.Length > 16 && int.TryParse(f[1], out var pp) && int.TryParse(f[16], out var ni) ? (t[(a + 1)..b], pp, ni) : null;
    }

    public IReadOnlyList<ProcInfo> Processes()
    {
        var list = new List<ProcInfo>();
        var steam = SteamCommonFolders();
        foreach (var d in Directory.EnumerateDirectories(Path.Combine(root, "proc")))
        {
            if (!int.TryParse(Path.GetFileName(d), out var pid) || Stat(pid) is not { } s) continue;
            string? exe = null;
            try { exe = new FileInfo(Path.Combine(d, "exe")).LinkTarget; } catch { } // other users' programs
            // The kernel cuts names at 15 letters.
            var name = exe is not null && s.Comm.Length >= 15 && Path.GetFileName(exe).StartsWith(s.Comm) ? Path.GetFileName(exe) : s.Comm;
            var arg0 = exe is null ? null : Sys.Text(Path.Combine(d, "cmdline"))?.Split('\0')[0];
            list.Add(new ProcInfo(pid, s.Parent, name, GamePath(arg0, steam) ?? (IsSteamTool(exe) ? null : exe)));
        }
        return list;
    }

    private const string Common = "/steamapps/common/";

    private static string? AfterCommon(string? path) =>
        path?.IndexOf(Common, StringComparison.OrdinalIgnoreCase) is >= 0 and var i ? path[(i + Common.Length)..] : null;

    private static bool IsSteamTool(string? path) => AfterCommon(path) is { } rest && Tool().IsMatch(rest);

    /// <summary>A Windows game runs inside Proton, so its program file is wine; the game's own path is its first argument ("Z:\...\game.exe").</summary>
    internal static string? GamePath(string? arg0, IReadOnlyList<string> steamCommon)
    {
        if (steamCommon.Count == 0 || AfterCommon(arg0?.Replace('\\', '/')) is not { } rest || Tool().IsMatch(rest)) return null;
        var lib = steamCommon.FirstOrDefault(c => Directory.Exists(Path.Combine(c, rest.Split('/')[0]))) ?? steamCommon[0];
        return lib + "/" + rest;
    }

    public IReadOnlyList<string> SteamCommonFolders()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var libs = new List<string>();
        foreach (var s in new[] { ".local/share/Steam", ".steam/steam", ".var/app/com.valvesoftware.Steam/.local/share/Steam" }.Select(x => Path.Combine(home, x)))
        {
            if (!Directory.Exists(s)) continue;
            libs.Add(s);
            if (Sys.Text(Path.Combine(s, "steamapps/libraryfolders.vdf")) is { } vdf) libs.AddRange(PathLine().Matches(vdf).Select(m => m.Groups[1].Value));
        }
        return libs.Distinct().Select(l => l + "/steamapps/common").Where(Directory.Exists).ToList();
    }

    [GeneratedRegex("\"path\"\\s+\"([^\"]+)\"")] private static partial Regex PathLine();
    [GeneratedRegex("^(Proton|SteamLinuxRuntime|Steamworks)", RegexOptions.IgnoreCase)] private static partial Regex Tool();
}
