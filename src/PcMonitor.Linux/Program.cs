using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using Avalonia;
using Avalonia.Threading;
using PcMonitor.App;
using PcMonitor.App.ViewModels;
using PcMonitor.Core.Control;
using PcMonitor.Core.Profiles;
using PcMonitor.Hardware;
using PcMonitor.Linux.Hw;

namespace PcMonitor.Linux;

static class Program
{
    const string Help = """
        pc-monitor                     open the window (or the one that is already running)
        pc-monitor --tray              start without opening the window
        pc-monitor --status            print what this PC's sensors and fans say; changes nothing
        pc-monitor --headless          control the fans without a window, until Ctrl+C
        pc-monitor --autoconfig        test the fans, work out a curve for each and save it, without a window
        pc-monitor --mode MODE         set the running copy to silent, standard or full
        pc-monitor --dry-run on|off    off lets the app set fan speeds; used from the next start
        pc-monitor --exit              end the running copy and hand the fans back
        """;

    static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PcMonitor");

    [STAThread]
    static int Main(string[] args)
    {
        // On Windows this would share its folder with the real Windows app.
        if (!OperatingSystem.IsLinux()) { Console.Error.WriteLine("This is the Linux version of PC Monitor."); return 1; }
        // A new account may have no ~/.config yet; .NET then answers "" and the settings would land in the current folder.
        if (args is not ["helper", ..]) Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.Create);
        switch (args)
        {
            case ["helper", "--uid", var uid] when uint.TryParse(uid, out var u): return RunHelper(u);
            case ["--status"]: return Status();
            case ["--exit"]: return Tell("exit");
            case ["--mode", var m] when Enum.TryParse<FanMode>(m, true, out var mode) && Enum.IsDefined(mode): return Tell("mode " + mode);
            case ["--dry-run", "on" or "off"]:
                Directory.CreateDirectory(Folder);
                var store = new ProfileStore(Folder);
                store.SaveSettings(store.LoadSettings() with { DryRun = args[1] == "on" });
                Console.WriteLine($"Dry run is {args[1]}. Used the next time PC Monitor starts.");
                return 0;
            case [] or ["--tray"] or ["--headless"] or ["--autoconfig"]: return RunApp(args.FirstOrDefault() ?? "");
            default: Console.WriteLine(Help); return args is ["--help" or "-h"] ? 0 : 2;
        }
    }

    // --- the root helper ---

    static int RunHelper(uint uid)
    {
        if (HelperServer.geteuid() != 0) { Console.Error.WriteLine("The helper must run as root; the installer sets that up."); return 1; }
        using var stop = new CancellationTokenSource();
        using var signals = OnStop(stop.Cancel);
        using var fans = new LinuxBackend(state: HelperServer.StatePath, log: Console.WriteLine); // Dispose hands the fans back
        var gpu = new NvmlGpu(Console.WriteLine);
        new HelperServer(fans, gpu.ReadGpu, gpu.SetGpu, (pid, nice) => HelperServer.Nice(pid, nice, uid), Console.WriteLine)
            .Run(HelperServer.SocketPath, p => HelperServer.OnlyFor(p, uid), stop.Token);
        return 0;
    }

    sealed class Signals(PosixSignalRegistration[] all) : IDisposable { public void Dispose() { foreach (var s in all) s.Dispose(); } }

    static Signals OnStop(Action run) => new([.. new[] { PosixSignal.SIGTERM, PosixSignal.SIGINT, PosixSignal.SIGHUP }
        .Select(s => PosixSignalRegistration.Create(s, c => { c.Cancel = true; run(); }))]);

    // --- commands ---

    static int Status()
    {
        using var hw = new LinuxBackend(Environment.GetEnvironmentVariable("PCMONITOR_ROOT") ?? "/", remote: _ => "read only");
        hw.Read(); Thread.Sleep(1000);
        var s = hw.Read();
        Console.WriteLine(hw.Describe());
        Console.WriteLine($"CPU  {Fmt.Temp(s.CpuTempC)}, load {Fmt.Pct(s.CpuLoadPct)}, {Fmt.Clock(s.CpuClockMhz)}");
        Console.WriteLine($"GPU  {Fmt.Temp(s.GpuTempC)}, load {Fmt.Pct(s.GpuLoadPct)}, {Fmt.Clock(s.GpuClockMhz)}");
        Console.WriteLine($"RAM  {Fmt.Pct(s.RamLoadPct)} used");
        Console.WriteLine(hw.Fans.Count == 0 ? "Fans: none found" : "Fans:");
        foreach (var f in hw.Fans)
            Console.WriteLine($"  {f.Id}: {Fmt.Rpm(s.FanRpm.GetValueOrDefault(f.Id))}, {Fmt.Pct(s.FanDutyPct.GetValueOrDefault(f.Id))}, {(!f.Controllable ? "read only" : f.OnOff ? "full speed or automatic only" : "can be controlled")}");
        foreach (var d in hw.Diagnostics) Console.WriteLine("Note: " + d);
        if (new ProfileStore(Folder).LoadSettings().DryRun) Console.WriteLine("Dry run: on, so no fan is moved. Turn it off in Settings, then restart PC Monitor.");
        // It talks to one app at a time, so do not ask it while the app runs.
        if (Running() && File.Exists(HelperServer.SocketPath)) { Console.WriteLine("Helper: in use by the PC Monitor that is running now"); return 0; }
        using var helper = new HelperClient();
        Console.WriteLine(helper.Send("ping") is { } e ? "Helper: not reachable, so fan speeds cannot be set. " + e : "Helper: running");
        return 0;
    }

    static FileStream? TakeLock()
    {
        Directory.CreateDirectory(Folder);
        try { return new FileStream(Path.Combine(Folder, "app.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException) { return null; }
    }

    static bool Running() { using var l = TakeLock(); return l is null; }

    static string AppSocket => Path.Combine(Folder, "app.sock");

    /// <summary>Sends one command to the running copy and waits until it is done (for exit: until that copy has ended).</summary>
    static int Tell(string command)
    {
        try
        {
            using var s = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified) { ReceiveTimeout = 20_000 };
            s.Connect(new UnixDomainSocketEndPoint(AppSocket));
            s.Send(Encoding.UTF8.GetBytes(command));
            s.Shutdown(SocketShutdown.Send);
            s.Receive(new byte[16]);
            return 0;
        }
        catch (SocketException) { Console.Error.WriteLine("PC Monitor is not running."); return 1; }
    }

    static void Listen(Action<string> handle)
    {
        File.Delete(AppSocket); // left over from a crash; the lock says we are the only copy
        var listen = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        listen.Bind(new UnixDomainSocketEndPoint(AppSocket));
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(AppSocket, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        listen.Listen(4);
        new Thread(() =>
        {
            while (true)
            {
                var app = listen.Accept();
                try
                {
                    app.ReceiveTimeout = 2000;
                    var b = new byte[64];
                    var command = Encoding.UTF8.GetString(b, 0, app.Receive(b));
                    handle(command);
                    if (command == "exit") continue; // stays open until this process has ended
                }
                catch (SocketException) { }
                app.Dispose();
            }
        }) { IsBackground = true }.Start();
    }

    // --- the app ---

    static int RunApp(string how)
    {
        var window = how is "" or "--tray";
        if (window && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")) && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")))
        {
            Console.Error.WriteLine("No desktop here. Use --headless, or --help for the other commands.");
            return 1;
        }
        using var only = TakeLock();
        if (only is null) // two copies would fight over the fans
        {
            if (how == "") return Tell("open");
            Console.Error.WriteLine("PC Monitor is already running.");
            return how == "--tray" ? 0 : 1;
        }

        AppServices svc;
        try { svc = new AppServices(); }
        catch (Exception e) { Console.Error.WriteLine("PC Monitor could not open the hardware: " + e.Message); return 1; }
        AppDomain.CurrentDomain.UnhandledException += (_, a) => svc.Crash("Unhandled exception", a.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, a) => { svc.Log("Unobserved task exception: " + a.Exception); a.SetObserved(); };
        try { return window ? RunWindow(svc, how == "--tray") : RunHeadless(svc, how == "--autoconfig"); }
        catch (Exception e)
        {
            // Give the fans back if we can; the helper does it when we are gone.
            svc.Crash("Crashed", e);
            Console.Error.WriteLine(e);
            return 1;
        }
    }

    internal static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<Ui.App>().UsePlatformDetect().WithInterFont();

    static int RunWindow(AppServices svc, bool hidden)
    {
        Ui.App.Services = svc; Ui.App.StartHidden = hidden;
        static void OnUi(Action<Ui.App> run) => Dispatcher.UIThread.Post(() => { if (Application.Current is Ui.App a) run(a); });
        var app = BuildAvaloniaApp();
        Listen(c => { if (c == "exit") OnUi(a => a.Exit()); else if (c == "open") OnUi(a => a.Open("Dashboard")); else SetMode(svc, c); });
        using var signals = OnStop(() => OnUi(a => a.Exit()));
        var rc = app.StartWithClassicDesktopLifetime([]);
        svc.Shutdown(); // does nothing the second time
        return rc;
    }

    static void SetMode(AppServices svc, string command)
    {
        if (command.Split(' ') is not ["mode", var m] || !Enum.TryParse<FanMode>(m, out var mode)) return;
        svc.FanOverrides.Clear();
        svc.FanMode = mode;
    }

    static int RunHeadless(AppServices svc, bool autoconfig)
    {
        using var stop = new CancellationTokenSource();
        using var signals = OnStop(stop.Cancel);
        Listen(c => { if (c == "exit") stop.Cancel(); else SetMode(svc, c); });
        var rc = 0;
        Console.WriteLine(svc.RunningDryRun ? "Dry run is on: fan speeds are only logged, never set." : "Controlling the fans. Ctrl+C hands them back.");
        if (autoconfig) rc = AutoConfigure(svc, stop.Token);
        else stop.Token.WaitHandle.WaitOne();
        svc.Shutdown();
        return rc;
    }

    sealed class Print : IProgress<string> { public void Report(string m) => Console.WriteLine(m); }

    static int AutoConfigure(AppServices svc, CancellationToken ct)
    {
        try
        {
            var r = svc.RunAutoConfigAsync(new Print(), ct).GetAwaiter().GetResult();
            foreach (var n in r.Notes) Console.WriteLine(n);
            if (!r.Ok || r.Proposed is not { Fans.Count: > 0 } p) { Console.Error.WriteLine("Nothing saved. " + (r.Error ?? "No controllable fan received a curve.")); return 1; }
            foreach (var f in p.Fans) Console.WriteLine($"{f.FanId}: {string.Join(", ", f.Curve.Points.Select(q => $"{q.TempC:0} °C {q.DutyPct:0}%"))}");
            if (svc.RunningDryRun) { Console.WriteLine("Not saved, because a dry run measures nothing."); return 0; }
            svc.ApplyProfile(p);
            Console.WriteLine("Saved. Start PC Monitor to use it.");
            return 0;
        }
        catch (OperationCanceledException) { Console.WriteLine("Cancelled. The profile is unchanged."); return 1; }
    }
}
