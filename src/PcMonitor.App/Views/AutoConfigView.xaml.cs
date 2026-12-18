using System.Collections.Specialized;
using System.Windows.Controls;
using PcMonitor.App.ViewModels;

namespace PcMonitor.App.Views;

public partial class AutoConfigView : UserControl
{
    public AutoConfigView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.NewValue is AutoConfigViewModel vm)
                vm.Log.CollectionChanged += (_, a) => { if (a.Action == NotifyCollectionChangedAction.Add) LogScroll.ScrollToEnd(); };
        };
    }
}
