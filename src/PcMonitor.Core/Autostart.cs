using System.Diagnostics;

namespace PcMonitor.Core;

// Starts the app elevated at logon via a scheduled task (the task has RL HIGHEST, so no UAC prompt).
public static class Autostart
{
    private const string TaskName = "PcMonitor";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    internal static string CreateArgs(string exePath)
    {
        // Embedded quotes would break the /TR quoting, so refuse them up front.
        if (exePath.Contains('"'))
            throw new ArgumentException("Executable path must not contain a double quote.", nameof(exePath));
        return $"/Create /TN \"{TaskName}\" /TR \"\\\"{exePath}\\\" --tray\" /SC ONLOGON /RL HIGHEST /F";
    }

    internal static string DeleteArgs() => $"/Delete /TN \"{TaskName}\" /F";

    internal static string QueryArgs() => $"/Query /TN \"{TaskName}\"";

    public static void Install(string exePath)
    {
        var (exit, stdout, stderr) = Run(CreateArgs(exePath));
        if (exit != 0) throw new InvalidOperationException(Describe("schtasks /Create failed", stdout, stderr));
    }

    public static void Uninstall()
    {
        var (exit, stdout, stderr) = Run(DeleteArgs());
        if (exit != 0) throw new InvalidOperationException(Describe("schtasks /Delete failed", stdout, stderr));
    }

    public static bool IsInstalled() => Run(QueryArgs()).ExitCode == 0;

    private static (int ExitCode, string StdOut, string StdErr) Run(string args)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo("schtasks.exe", args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            },
        };
        process.Start();
        // Read both pipes while waiting so a full buffer cannot deadlock the child.
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(Timeout))
        {
            process.Kill(entireProcessTree: true);
            throw new InvalidOperationException($"schtasks did not finish within {Timeout.TotalSeconds} s.");
        }
        process.WaitForExit(); // flush async redirected output
        return (process.ExitCode, stdoutTask.Result, stderrTask.Result);
    }

    private static string Describe(string prefix, string stdout, string stderr)
    {
        var detail = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
        return $"{prefix}: {detail.Trim()}";
    }
}
