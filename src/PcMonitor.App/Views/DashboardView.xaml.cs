using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using PcMonitor.Core.Control;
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
            SlideMode(false);
        };
        Loaded += (_, _) => { Redraw(); SlideMode(false); };
    }

    private void OnChanged(object? s, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DashboardViewModel.ChartVersion)) Redraw();
        else if (e.PropertyName == nameof(DashboardViewModel.Mode)) SlideMode(true);
    }

    private void SlideMode(bool animate)
    {
        if (DataContext is not DashboardViewModel vm) return;
        double x = vm.Mode switch { FanMode.Silent => 0, FanMode.Full => 228, _ => 114 };
        if (!animate) { ModeSlide.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, null); ModeSlide.X = x; return; }
        ModeSlide.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, new DoubleAnimation(x, TimeSpan.FromMilliseconds(320))
            { EasingFunction = new BackEase { Amplitude = 0.35, EasingMode = EasingMode.EaseOut } }); // a little bounce
    }

    public void Redraw()
    {
        if (DataContext is DashboardViewModel vm) Plot.Redraw(vm.Chart, vm.TriggerC);
    }
}
