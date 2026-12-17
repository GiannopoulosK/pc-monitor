using System.Windows;
using PcMonitor.App.ViewModels;

namespace PcMonitor.App;

public partial class MainWindow : Window
{
    public MainWindow(MainViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
    }
}
