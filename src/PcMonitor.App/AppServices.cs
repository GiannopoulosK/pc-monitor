using System.Diagnostics;
using PcMonitor.App.ViewModels;
using PcMonitor.Core;
using PcMonitor.Core.Boost;
using PcMonitor.Core.Calibration;
using PcMonitor.Core.Control;
using PcMonitor.Core.Hardware;
using PcMonitor.Core.Llm;
using PcMonitor.Core.Profiles;
using PcMonitor.Hardware;
#if PCM_LINUX
using PcMonitor.Linux.Hw;
#endif

namespace PcMonitor.App;

/// <summary>Owns the backend, control loop and guard process for the life of the app.</summary>
public sealed class AppServices : IAppServices
{
    private static readonly TimeSpan GuardRelaunchGap = TimeSpan.FromSeconds(30);

    private readonly string _folder;
    private readonly ProfileStore _store;
    private readonly IHardwareBackend _backend;
    private readonly string _heartbeat, _clean, _appLog;
    private readonly object _logLock = new();
    private readonly Dictionary<string, string> _lastDry = new();
    private volatile Settings _settings;
    private volatile Profile? _profile;
    private Process? _guard;
    private DateTime _guardStarted = DateTime.MinValue;
    private Timer? _guardTimer;
    private CancellationTokenSource? _autoCts;
    private Task? _autoTask;
    private volatile bool _exiting;
    private bool _shutDown;
    private readonly IReadOnlyList<string> _diagnostics;
    private readonly IBoostBackend _boostHw;
    private readonly BoostController _boost;
    private readonly BoostProfiles _boostProfiles;
    private readonly Timer _boostTimer;
    private readonly HttpClient _http = new();
    private readonly HashSet<string> _pendingGames = [];
    private int _boostBusy, _askBusy;

    public ControlLoop Loop { get; }
#if PCM_LINUX
    private readonly HelperClient _helper = new();
    private readonly string _hardware;
#else
    private readonly string _hardware = "Intel i7-8700 (6 cores, locked multiplier), NVIDIA RTX 3060 12 GB";
#endif
    private double? _gpuLoad; // from the fan loop; gates the LLM boost
    private const double LlmBusyGpuPct = 30;

    public AppServices()
    {
        _folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PcMonitor");
        Directory.CreateDirectory(_folder);
        _heartbeat = Path.Combine(_folder, "heartbeat");
        _clean = Path.Combine(_folder, "clean-exit");
        _appLog = Path.Combine(_folder, "app.log");
        try { if (new FileInfo(_appLog).Length > 5_000_000) File.Move(_appLog, _appLog + ".old", true); } catch { }
        // A marker or heartbeat from an earlier run would hide a crash from the guard.
        foreach (var f in new[] { _clean, _heartbeat }) { try { File.Delete(f); } catch (Exception e) { Log($"Could not delete {f}: {e.Message}"); } }

        _store = new ProfileStore(_folder, Log);
        _settings = _store.LoadSettings();
        _profile = _store.Load(_settings.TriggerC);

#if PCM_LINUX
        var root = Environment.GetEnvironmentVariable("PCMONITOR_ROOT"); // a folder with made-up sensors, to try the app without hardware
        var lhm = root is not null ? new LinuxBackend(root, _settings.FanNames, log: Log)
            : new LinuxBackend("/", _settings.FanNames, _helper.Send, _settings.DryRun || _helper.Send("ping") is null, log: Log);
        _hardware = lhm.Describe();
#else
        var lhm = new LhmBackend(_settings.FanNames);
#endif
        _diagnostics = lhm.Diagnostics;
        _backend = _settings.DryRun ? new DryRunBackend(lhm, DryLog) : lhm;
        RunningDryRun = _settings.DryRun;
        foreach (var d in _diagnostics) Log("Hardware: " + d);

        // Dry run never writes fans and the BIOS keeps control, so there is nothing for the guard to restore.
        if (_settings.DryRun) Log("Dry run: guard not started."); else LaunchGuard();
        Loop = new ControlLoop(_backend, () => Profile, () => _settings, _heartbeat, TimeProvider.System, Log);
        Loop.Ticked += (snap, _) => _gpuLoad = snap.GpuLoadPct;
        Loop.Start();
#if PCM_LINUX
        var realBoost = new LinuxBoostBackend(_helper.Send, log: Log);
#else
        var realBoost = new WindowsBoostBackend(Log);
#endif
        _boostHw = _settings.DryRun ? new DryRunBoostBackend(realBoost, DryLog) : realBoost;
        _boostProfiles = new BoostProfiles(_folder);
        _boost = new BoostController(_boostHw, BoostMarker.PathIn(_folder), () => _settings, PlanFor, Log);
        try // an earlier run that died mid-boost left the originals here; always restore for real, even in dry run
        {
            var marker = BoostMarker.Load(BoostMarker.PathIn(_folder));
            if (marker is not null)
            {
                Log("Boost: restoring the originals from an earlier run.");
                if (marker.Restore(realBoost, Log)) File.Delete(BoostMarker.PathIn(_folder));
            }
        }
        catch (Exception e) { Log("Boost recovery failed: " + e.Message); }
        _boostTimer = new Timer(_ => BoostTick(), null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));
        if (!_settings.DryRun) _guardTimer = new Timer(_ => WatchGuard(), null, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(3));
    }

    public Settings Settings => _settings;
    public bool RunningDryRun { get; }
    public string ControlMode => Loop.Mode;
    public FanMode FanMode { get => Loop.Manual; set { Loop.Manual = value; Log("Fan mode: " + value + "."); } }
    public IDictionary<string, FanMode> FanOverrides => Loop.PerFan;
    // Names from the current settings, so a rename shows without a restart.
    // shortcut: a removed name falls back to the name the backend got at startup until the next restart.
    public IReadOnlyList<FanChannel> Fans => _backend.Fans
        .Select(f => _settings.FanNames?.TryGetValue(f.Id, out var n) == true ? f with { Name = n } : f)
        .OrderBy(f => _settings.FanOrder is { } o && o.Contains(f.Id) ? o.ToList().IndexOf(f.Id) : int.MaxValue).ToList(); // the user's order, others after
    public IReadOnlyList<string> Diagnostics => _diagnostics;

    public Profile? Profile
    {
        get
        {
            var p = _profile;
            var ov = _settings.SourceOverrides;
            if (p is null || ov is null || ov.Count == 0) return p;
            return p with { Fans = p.Fans.Select(e => ov.TryGetValue(e.FanId, out var s) ? e with { Source = s } : e).ToList() };
        }
    }

    public void SaveSettings(Settings s) { _store.SaveSettings(s); _settings = s; }

    public void ApplyProfile(Profile p) { _store.Save(p); _profile = p; }

    public string BoostText => _boost.Active?.Text ?? "";

    private BoostPlan? PlanFor(BoostTarget t)
    {
        if (t.Kind != BoostKind.Game) return null;
        var plan = _boostProfiles.Get(t.Name);
        if (plan is null) lock (_pendingGames) _pendingGames.Add(t.Name); // ask the model once no game is running
        return plan;
    }

    /// <summary>Own timer, own try/catch: nothing in here can delay or break the fan loop.</summary>
    private void BoostTick()
    {
        if (_exiting || Interlocked.Exchange(ref _boostBusy, 1) == 1) return;
        try
        {
            var s = _settings;
            BoostTarget? target = null;
            if (s.Boost)
            {
                var procs = _boostHw.Processes();
                var ollama = procs.Any(p => p.Name.StartsWith("ollama", StringComparison.OrdinalIgnoreCase))
                    && new OllamaClient(_http, s.OllamaUrl, s.Model).IsModelLoadedAsync(CancellationToken.None).GetAwaiter().GetResult();
                target = WorkloadDetector.Detect(procs, _boostHw.GpuComputePids(), _boostHw.SteamCommonFolders(), ollama);
                // A model can stay loaded for hours (Ollama keep_alive); boost an LLM only while the GPU is busy.
                if (target?.Kind == BoostKind.Llm && !(_gpuLoad >= LlmBusyGpuPct)) target = null;
            }
            _boost.Tick(target, _autoTask is { IsCompleted: false }, DateTimeOffset.UtcNow);
            if (target?.Kind != BoostKind.Game) AskForGamePlan(s); // spec: ask only while no game runs; an LLM boost is fine
        }
        catch (Exception e) { Log("Boost tick failed: " + e.Message); }
        finally { Volatile.Write(ref _boostBusy, 0); }
    }

    private void AskForGamePlan(Settings s)
    {
        string? game;
        lock (_pendingGames) game = _pendingGames.FirstOrDefault();
        if (game is null || Interlocked.Exchange(ref _askBusy, 1) == 1) return;
        _ = Task.Run(async () =>
        {
            try
            {
                var gpu = _boostHw.ReadGpu();
                int defW = (gpu?.DefaultPowerMw ?? 0) / 1000, maxW = (gpu?.MaxPowerMw ?? 0) / 1000;
                var hw = $"{_hardware}, GPU power limit {defW} W default and {maxW} W maximum";
                var reply = await new OllamaClient(_http, s.OllamaUrl, s.Model).GenerateAsync(
                    BoostPlanAi.Prompt(game, hw, s), BoostPlanAi.Schema, BoostPlanAi.System, CancellationToken.None);
                var plan = BoostPlanAi.Parse(reply, BoostPlan.Default.Clamp(s, defW, maxW), s, defW, maxW);
                _boostProfiles.Put(game, plan);
                Log($"Boost plan for {game}: +{plan.CoreMhz}/+{plan.MemMhz} MHz, {plan.PowerW} W, {plan.Priority}.");
            }
            catch (Exception e) { Log($"Boost plan for {game} not available ({e.Message}); using the default."); }
            finally { lock (_pendingGames) _pendingGames.Remove(game); Volatile.Write(ref _askBusy, 0); }
        });
    }

#if PCM_LINUX
    public bool IsAutostartInstalled() => LinuxAutostart.IsInstalled();

    public void SetAutostart(bool on)
    {
        if (on) LinuxAutostart.Install(Environment.ProcessPath!); else LinuxAutostart.Uninstall();
    }
#else
    public bool IsAutostartInstalled() => Autostart.IsInstalled();

    public void SetAutostart(bool on)
    {
        if (on) Autostart.Install(Environment.ProcessPath!); else Autostart.Uninstall();
    }
#endif

    public Task<AutoConfigResult> RunAutoConfigAsync(IProgress<string> progress, CancellationToken ct)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _autoCts = cts;
        var task = RunSuspended(progress, cts);
        _autoTask = task;
        return task;
    }

    private async Task<AutoConfigResult> RunSuspended(IProgress<string> progress, CancellationTokenSource cts)
    {
        // Only one writer at a time: the loop keeps its heartbeat going but sets nothing while we test.
        Loop.Suspend();
        try
        {
            var s = _settings;
            var cfg = new AutoConfigurator(_backend, new FanTest(triggerC: s.TriggerC), new LoadTest(), new ThreadCpuBurner(),
                new OllamaClient(new HttpClient(), s.OllamaUrl, s.Model).GenerateAsync, s);
            // Off the UI thread: Core awaits resume on the caller context, which would block cancel during exit.
            return await Task.Run(() => cfg.RunAsync(progress, cts.Token)).ConfigureAwait(false);
        }
        finally { Loop.Resume(); cts.Dispose(); }
    }

    /// <summary>How long a manual fan test holds; settable so it stays short if ever tested.</summary>
    public TimeSpan TestHold { get; set; } = TimeSpan.FromSeconds(10);

    public async Task<string> TestFanAsync(string fanId, CancellationToken ct)
    {
        var fan = Fans.FirstOrDefault(f => f.Id == fanId && f.Controllable);
        if (fan is null) return "That fan cannot be controlled.";
        if (RunningDryRun) { var m = $"[dry-run] would test {fan.Name}"; Log(m); return m; }
        var trigger = _settings.TriggerC;
        // Only one writer at a time, as in auto-configure; the loop's own safety takes over after Resume.
        Loop.Suspend();
        try
        {
            return await Task.Run(async () =>
            {
                string? Check()
                {
                    var s = _backend.Read();
                    if (!s.CpuTempC.HasValue || double.IsNaN(s.CpuTempC.Value)) return "Test stopped: the CPU temperature could not be read.";
                    if (s.CpuTempC >= trigger || s.GpuTempC >= trigger) return $"Test stopped: temperature reached {trigger:0} \u00b0C.";
                    return null;
                }
                try
                {
                    var stop = Check();
                    if (stop is null)
                    {
                        if (fan.Kind == FanKind.Motherboard)
                            foreach (var o in _backend.Fans.Where(f => f.Controllable && f.Kind == FanKind.Motherboard)) _backend.SetDuty(o.Id, 30);
                        _backend.SetDuty(fan.Id, 100);
                        Log($"Manual test: {fan.Name} at 100% for {TestHold.TotalSeconds:0} s.");
                        for (var end = DateTime.UtcNow + TestHold; stop is null && DateTime.UtcNow < end;)
                        {
                            await Task.Delay(TimeSpan.FromSeconds(1), ct);
                            stop = Check();
                        }
                    }
                    if (stop is null) return $"{fan.Name} test finished.";
                    Log(stop);
                    return stop;
                }
                catch (OperationCanceledException) { return "Test cancelled."; }
                catch (Exception e) { Log("Manual test failed: " + e.Message); return "Test stopped: " + e.Message; }
            }).ConfigureAwait(false);
        }
        finally { Loop.Resume(); }
    }

    // --- guard process ---

#if PCM_LINUX
    // The root helper is the guard and is already running. It lets go of the fans after 10 s of silence,
    // so tell it we are alive, but only while the fan loop itself is (its heartbeat file is fresh).
    private static void LaunchGuard() { }

    private void WatchGuard()
    {
        if (!_exiting && DateTime.UtcNow - File.GetLastWriteTimeUtc(_heartbeat) < TimeSpan.FromSeconds(5)) _helper.Send("ping");
    }
#else
    private void LaunchGuard()
    {
        try
        {
            var exe = Path.Combine(AppContext.BaseDirectory, "PcMonitor.Guard.exe");
            _guard = Process.Start(new ProcessStartInfo(exe, $"--pid {Environment.ProcessId} --heartbeat \"{_heartbeat}\"")
            { UseShellExecute = false, CreateNoWindow = true });
            Log("Guard launched, pid " + _guard?.Id);
        }
        catch (Exception e) { Log("Guard launch failed: " + e.Message); }
        _guardStarted = DateTime.UtcNow;
    }

    private void WatchGuard()
    {
        try
        {
            if (_exiting) return;
            var g = _guard;
            if ((g is null || g.HasExited) && DateTime.UtcNow - _guardStarted >= GuardRelaunchGap)
            {
                Log("Guard is not running; relaunching.");
                LaunchGuard();
            }
        }
        catch (Exception e) { Log("Guard watch failed: " + e.Message); }
    }
#endif

    // --- exit paths ---

    /// <summary>Normal exit: restore fans, release hardware, tell the guard it is clean (it exits once we are gone).</summary>
    public void Shutdown()
    {
        if (_shutDown) return;
        _shutDown = true;
        _exiting = true;
        _guardTimer?.Dispose();
        try { _autoCts?.Cancel(); _autoTask?.Wait(5000); } catch { }
        try { Loop.Stop(); } catch (Exception e) { Log("Loop.Stop failed: " + e.Message); }
        _boostTimer.Dispose();
        try { _boost.Stop(); } catch (Exception e) { Log("Boost restore failed: " + e.Message); }
        try { _backend.Dispose(); } catch (Exception e) { Log("Backend dispose failed: " + e.Message); }
        try { File.WriteAllText(_clean, DateTime.UtcNow.ToString("o")); } catch (Exception e) { Log("Clean-exit marker failed: " + e.Message); }
    }

    /// <summary>Crash path: hand fans back if we can, but leave no clean-exit marker so the guard acts.</summary>
    public void Crash(string what, Exception? e)
    {
        _exiting = true;
        Log($"{what}: {e}");
        try { Loop.Stop(); } catch { }
        try { _boost.Stop(); } catch { }
        try { _backend.Dispose(); } catch { }
    }

    public void Log(string m)
    {
        lock (_logLock)
            try { File.AppendAllText(_appLog, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {m}{Environment.NewLine}"); } catch { }
    }

    // Dry-run writes every second; log only when a fan's duty changes.
    private void DryLog(string m)
    {
        var i = m.IndexOf(" = ", StringComparison.Ordinal);
        var key = i < 0 ? m : m[..i];
        lock (_lastDry)
        {
            if (_lastDry.TryGetValue(key, out var last) && last == m) return;
            _lastDry[key] = m;
        }
        Log(m);
    }
}
