using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using PcMonitor.App;
using PcMonitor.App.ViewModels;

namespace PcMonitor.Linux.Ui;

public partial class App : Application
{
    /// <summary>Set before start; null only in tests.</summary>
    internal static AppServices? Services;
    internal static bool StartHidden;

    MainWindow? _window;
    MainViewModel? _vm;
    bool _exiting;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop && Services is { } svc)
        {
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _vm = new MainViewModel(svc);
            // Ticked fires under the control loop's lock, so only ever post to the UI thread.
            svc.Loop.Ticked += (snap, duties) => { var w = svc.Loop.Warnings; Dispatcher.UIThread.Post(() => _vm.Dashboard.OnTick(snap, duties, w)); };
            _window = new MainWindow(_vm);
            _window.Closing += (_, e) => { if (!_exiting) { e.Cancel = true; _window.Hide(); } };
            var menu = new NativeMenu { Item("Open", () => Open("Dashboard")), Item("Auto-configure", () => Open("AutoConfig")), new NativeMenuItemSeparator(), Item("Exit", Exit) };
            var tray = new TrayIcon { ToolTipText = "PC Monitor", Icon = FanIcon.Window(), Menu = menu };
            tray.Clicked += (_, _) => Open("Dashboard");
            TrayIcon.SetIcons(this, [tray]);
            if (!StartHidden) Open("Dashboard");
        }
        base.OnFrameworkInitializationCompleted();
    }

    static NativeMenuItem Item(string text, Action run)
    {
        var i = new NativeMenuItem(text);
        i.Click += (_, _) => run();
        return i;
    }

    internal void Open(string page)
    {
        if (_window is null || _exiting) return;
        _vm!.Page = page;
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    internal void Exit()
    {
        if (_exiting) return;
        _exiting = true;
        Services?.Shutdown();
        (ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
    }
}
