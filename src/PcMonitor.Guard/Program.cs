using System.Diagnostics;
using PcMonitor.Core.Boost;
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
// A marker left by an earlier run would make a later crash look clean.
if (File.Exists(cleanPath)) { try { File.Delete(cleanPath); Log("Deleted stale clean-exit marker at start."); } catch (Exception e) { Log("Could not delete stale clean-exit marker: " + e.Message); } }
DateTime? lastGood = null;
Log($"Guard started for pid {pid}, heartbeat {hbPath}");
while (true)
{
    var alive = Alive();
    DateTime baseline;
    (baseline, lastGood) = GuardLogic.EffectiveHeartbeat(ReadHeartbeat(), lastGood, started);
    var action = GuardLogic.Decide(alive, baseline, DateTime.UtcNow, !alive && File.Exists(cleanPath));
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
        int set = 0;
        LhmBackend? hw = null;
        for (int attempt = 1; attempt <= 3 && hw is null; attempt++)
        {
            try { hw = new LhmBackend(); }
            catch (Exception e) { Log($"Backend open failed (attempt {attempt}/3): {e.Message}"); if (attempt < 3) Thread.Sleep(2000); }
        }
        try
        {
            if (hw is not null)
                foreach (var f in hw.Fans.Where(f => f.Controllable))
                {
                    try { hw.SetDuty(f.Id, 100); set++; Log($"{f.Id} -> 100%"); }
                    catch (Exception e) { Log($"{f.Id} SetDuty failed: {e.Message}"); }
                }
        }
        catch (Exception e) { Log("Fan enumeration failed: " + e.Message); }
        // After the fans, and walled off so a failure here can never stop them.
        try
        {
            var markerPath = BoostMarker.PathIn(dir);
            if (BoostMarker.Load(markerPath) is { } marker)
            {
                Log("Boost marker found; restoring GPU and power plan.");
                if (marker.Restore(new WindowsBoostBackend(Log), Log)) File.Delete(markerPath);
            }
        }
        catch (Exception e) { Log("Boost restore failed: " + e.Message); }
        if (set == 0) { Log("FAILED: no fan could be set to 100%."); Environment.Exit(1); }
        Environment.Exit(0); // no dispose
    }
    Thread.Sleep(2000);
}
