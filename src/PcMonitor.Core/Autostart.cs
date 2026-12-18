using System.Diagnostics;
using System.Security;

namespace PcMonitor.Core;

// Starts the app elevated at logon via a scheduled task (the task has RL HIGHEST, so no UAC prompt).
public static class Autostart
{
    private const string TaskName = "PcMonitor";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    // XML, not /TR: plain schtasks /Create gives the task a 72 h run limit, so Windows would kill the app after 3 days.
    internal static string TaskXml(string exePath)
    {
        // Embedded quotes would break the command quoting, so refuse them up front.
        if (exePath.Contains('"'))
            throw new ArgumentException("Executable path must not contain a double quote.", nameof(exePath));
        return $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>{SecurityElement.Escape(Environment.UserDomainName + "\\" + Environment.UserName)}</UserId></LogonTrigger></Triggers>
              <Principals><Principal id="Author"><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
              <Settings>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
              </Settings>
              <Actions Context="Author"><Exec><Command>{SecurityElement.Escape(exePath)}</Command><Arguments>--tray</Arguments></Exec></Actions>
            </Task>
            """;
    }

    internal static string CreateArgs(string xmlPath) => $"/Create /TN \"{TaskName}\" /XML \"{xmlPath}\" /F";

    internal static string DeleteArgs() => $"/Delete /TN \"{TaskName}\" /F";

    internal static string QueryArgs() => $"/Query /TN \"{TaskName}\"";

    public static void Install(string exePath)
    {
        var xml = Path.Combine(Path.GetTempPath(), "PcMonitor-task.xml");
        File.WriteAllText(xml, TaskXml(exePath), System.Text.Encoding.Unicode);
        var (exit, stdout, stderr) = Run(CreateArgs(xml));
        File.Delete(xml);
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
