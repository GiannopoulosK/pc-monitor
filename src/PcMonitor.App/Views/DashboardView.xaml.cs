using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using PcMonitor.App.ViewModels;

namespace PcMonitor.App.Views;

public partial class DashboardView : UserControl
{
    public DashboardView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is INotifyPropertyChanged o) o.PropertyChanged -= OnChanged;
            if (e.NewValue is INotifyPropertyChanged n) n.PropertyChanged += OnChanged;
        };
        Loaded += (_, _) => Redraw();
    }

    private void OnChanged(object? s, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DashboardViewModel.ChartVersion)) Redraw();
    }

    public void Redraw()
    {
        if (DataContext is DashboardViewModel vm) Plot.Redraw(vm.Chart, vm.TriggerC);
    }
}
