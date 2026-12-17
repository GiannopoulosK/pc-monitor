using System.Diagnostics;
using PcMonitor.Core.Control;
using PcMonitor.Hardware;

const string Usage = "Usage: PcMonitor.Guard.exe --pid <appPid> --heartbeat <path>";

int pid = 0; string? hbPath = null;
for (int i = 0; i + 1 < args.Length; i += 2)
{
    if (args[i] == "--pid") int.TryParse(args[i + 1], out pid);
    else if (args[i] == "--heartbeat") hbPath = args[i + 1];
}
if (pid <= 0 || string.IsNullOrWhiteSpace(hbPath)) { Console.Error.WriteLine(Usage); return 2; }

var dir = Path.GetDirectoryName(Path.GetFullPath(hbPath))!;
var logPath = Path.Combine(dir, "guard.log");
var cleanPath = Path.Combine(dir, "clean-exit");
void Log(string m)
{
    try { File.AppendAllText(logPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {m}{Environment.NewLine}"); } catch { }
}

// Capture start time so a reused pid (different start time) counts as dead.
DateTime? appStart = null;
try { using var p = Process.GetProcessById(pid); appStart = p.StartTime; }
catch (Exception e) { Log($"Cannot open pid {pid} at launch ({e.Message}); treating as dead."); }

bool Alive()
{
    if (appStart is null) return false;
    try { using var p = Process.GetProcessById(pid); return !p.HasExited && p.StartTime == appStart; }
    catch (ArgumentException) { return false; }
    catch (Exception e) { Log("Liveness check failed: " + e.Message); return true; } // unknown: don't restore on a hiccup
}

DateTime? ReadHeartbeat()
{
    try { return long.TryParse(File.ReadAllText(hbPath), out var t) ? new DateTime(t, DateTimeKind.Utc) : null; }
    catch { return null; }
}

var started = DateTime.UtcNow;
Log($"Guard started for pid {pid}, heartbeat {hbPath}");
while (true)
{
    var alive = Alive();
    var action = GuardLogic.Decide(alive, ReadHeartbeat() ?? started, DateTime.UtcNow, !alive && File.Exists(cleanPath));
    if (action == GuardAction.Exit)
    {
        try { File.Delete(cleanPath); } catch { }
        Log("App exited cleanly; guard exiting.");
        return 0;
    }
    if (action == GuardAction.Restore)
    {
        Log(alive ? "Heartbeat stale; forcing fans to 100%." : "App died without clean exit; forcing fans to 100%.");
        // Deliberately NOT RestoreDefault / Dispose: LHM records a fan's "default" mode at the first write in each
        // process, so in this fresh process RestoreDefault (and Computer.Close()) would put back the dead app's
        // manual duty. 100% is safe; the app's next start resumes control; a reboot returns BIOS control.
        try
        {
            var hw = new LhmBackend();
            foreach (var f in hw.Fans.Where(f => f.Controllable))
            {
                try { hw.SetDuty(f.Id, 100); Log($"{f.Id} -> 100%"); }
                catch (Exception e) { Log($"{f.Id} SetDuty failed: {e.Message}"); }
            }
        }
        catch (Exception e) { Log("Backend open failed: " + e.Message); }
        Environment.Exit(0); // no dispose
    }
    Thread.Sleep(2000);
}
