using System.Windows;
using System.Windows.Media;
using H.NotifyIcon;
using PcMonitor.App.ViewModels;

namespace PcMonitor.App;

public partial class App : Application
{
    private Mutex? _single;
    private AppServices? _svc;
    private MainWindow? _window;
    private TaskbarIcon? _tray;
    private bool _exiting;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        // "--exit" asks the running instance to exit the same way the tray Exit item does (for scripts and uninstall).
        var exitSignal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\PcMonitor.Exit");
        if (e.Args.Contains("--exit")) { exitSignal.Set(); Shutdown(); return; }
        _single = new Mutex(true, @"Local\PcMonitor.SingleInstance", out var first);
        if (!first) { Shutdown(); return; } // two instances would fight over the fans
        new Thread(() => { exitSignal.WaitOne(); Dispatcher.BeginInvoke(ExitApp); }) { IsBackground = true }.Start();

        SessionEnding += (_, _) => ExitApp();
        Exit += (_, _) => ExitApp();
        DispatcherUnhandledException += (_, a) => Die("Unhandled UI exception", a.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, a) => Die("Unhandled exception", a.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, a) => Die("Unobserved task exception", a.Exception);

        try { _svc = new AppServices(); }
        catch (Exception ex)
        {
            File.AppendAllText(Path.Combine(Path.GetTempPath(), "PcMonitor-startup.log"), $"{DateTime.Now:o} {ex}{Environment.NewLine}");
            MessageBox.Show("PC Monitor could not open the hardware:\n" + ex.Message, "PC Monitor", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        var vm = new MainViewModel(_svc);
        // Ticked fires under the control loop's lock, so only ever post to the UI thread.
        _svc.Loop.Ticked += (snap, duties) => { var w = _svc.Loop.Warnings; Dispatcher.BeginInvoke(() => vm.Dashboard.OnTick(snap, duties, w)); };
        _window = new MainWindow(vm) { Icon = TrayIcon.Make(64) };
        _window.Closing += (_, a) => { if (!_exiting) { a.Cancel = true; _window.Hide(); } };

        _tray = new TaskbarIcon { ToolTipText = "PC Monitor", Icon = TrayIcon.MakeIcon() };
        var menu = new System.Windows.Controls.ContextMenu();
        menu.Items.Add(Item("Open", () => ShowWindow(vm, "Dashboard")));
        menu.Items.Add(Item("Auto-configure", () => ShowWindow(vm, "AutoConfig")));
        menu.Items.Add(new System.Windows.Controls.Separator());
        menu.Items.Add(Item("Exit", ExitApp));
        _tray.ContextMenu = menu;
        _tray.TrayMouseDoubleClick += (_, _) => ShowWindow(vm, "Dashboard");
        _tray.ForceCreate();

        if (!e.Args.Contains("--tray")) ShowWindow(vm, "Dashboard");
    }

    private static System.Windows.Controls.MenuItem Item(string header, Action a)
    {
        var m = new System.Windows.Controls.MenuItem { Header = header };
        m.Click += (_, _) => a();
        return m;
    }

    private void ShowWindow(MainViewModel vm, string page)
    {
        vm.Page = page;
        _window!.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    private void ExitApp()
    {
        if (_exiting) return;
        _exiting = true;
        _tray?.Dispose();
        _svc?.Shutdown();
        try { _single?.ReleaseMutex(); } catch { }
        Shutdown();
    }

    // Crash path: give the fans back if we can, never write clean-exit, and leave so the guard sets 100%.
    private void Die(string what, Exception? e)
    {
        try { _svc?.Crash(what, e); } catch { }
        Environment.Exit(1);
    }
}
