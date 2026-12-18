using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using PcMonitor.App.ViewModels;

namespace PcMonitor.App;

public partial class MainWindow : Window
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    public MainWindow(MainViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        // Dark title bar (DWMWA_USE_IMMERSIVE_DARK_MODE = 20).
        SourceInitialized += (_, _) => { var on = 1; DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref on, sizeof(int)); };
    }
}
