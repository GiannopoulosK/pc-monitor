using System.Collections.Specialized;
using Avalonia.Controls;
using Avalonia.Input;
using PcMonitor.App.ViewModels;

namespace PcMonitor.Linux.Ui;

public partial class DashboardView : UserControl { public DashboardView() => InitializeComponent(); }

public partial class AutoConfigView : UserControl
{
    private AutoConfigViewModel? _vm;

    public AutoConfigView()
    {
        InitializeComponent();
        AttachedToVisualTree += (_, _) => { _vm = DataContext as AutoConfigViewModel; if (_vm is not null) _vm.Log.CollectionChanged += OnLog; };
        DetachedFromVisualTree += (_, _) => { if (_vm is not null) _vm.Log.CollectionChanged -= OnLog; };
    }

    private void OnLog(object? s, NotifyCollectionChangedEventArgs e) { if (e.Action == NotifyCollectionChangedAction.Add) LogScroll.ScrollToEnd(); }
}

public partial class SettingsView : UserControl
{
    private FanSourceRow? _drag;

    public SettingsView()
    {
        InitializeComponent();
        // The list holds the pointer, not the row: a row is rebuilt each time it moves.
        Rows.PointerMoved += (_, e) =>
        {
            if (_drag is null || DataContext is not SettingsViewModel vm) return;
            var i = (int)(e.GetPosition(Rows).Y / Rows.Bounds.Height * vm.Sources.Count);
            vm.MoveFan(_drag, vm.Sources[Math.Clamp(i, 0, vm.Sources.Count - 1)]);
        };
        Rows.PointerReleased += (_, e) => e.Pointer.Capture(null);
        Rows.PointerCaptureLost += (_, _) => { if (_drag is null) return; _drag = null; (DataContext as SettingsViewModel)?.SaveOrder(); };
    }

    private void Grip_Pressed(object? sender, PointerPressedEventArgs e)
    {
        _drag = (sender as Control)?.DataContext as FanSourceRow;
        e.Pointer.Capture(Rows);
        e.Handled = true;
    }
}
