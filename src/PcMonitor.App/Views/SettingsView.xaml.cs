using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PcMonitor.App.ViewModels;

namespace PcMonitor.App.Views;

public partial class SettingsView : UserControl
{
    public SettingsView() => InitializeComponent();

    private SettingsViewModel Vm => (SettingsViewModel)DataContext;

    private void Grip_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || ((FrameworkElement)sender).DataContext is not FanSourceRow row) return;
        DragDrop.DoDragDrop((DependencyObject)sender, row, DragDropEffects.Move);
        Vm.SaveOrder(); // drag finished (dropped or cancelled): keep the order shown
    }

    // Rows slide into place while dragging, like a playlist.
    private void Row_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(FanSourceRow)) is FanSourceRow row && ((FrameworkElement)sender).DataContext is FanSourceRow over)
            Vm.MoveFan(row, over);
        e.Effects = DragDropEffects.Move;
        e.Handled = true;
    }

    private void Row_Drop(object sender, DragEventArgs e) => e.Handled = true;
}
