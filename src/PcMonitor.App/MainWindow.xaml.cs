using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using PcMonitor.App.ViewModels;

namespace PcMonitor.App;

public partial class MainWindow : Window
{
    [StructLayout(LayoutKind.Sequential)] struct Accent { public int State, Flags, Color, AnimationId; }
    [StructLayout(LayoutKind.Sequential)] struct WinCompAttr { public int Attr; public IntPtr Data; public int Size; }
    [DllImport("user32.dll")] static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WinCompAttr data);

    public MainWindow(MainViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        SourceInitialized += (_, _) => { EnableBlur(); Round(); };
        StateChanged += (_, _) => OnState();
        glow = new GlowWindow(this);
        Closed += (_, _) => glow.Close();
    }

    readonly GlowWindow glow;
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int v, int size);
    void Round() { var v = 2; DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 33, ref v, 4); } // DWMWA_WINDOW_CORNER_PREFERENCE = round

    // Frost: acrylic (4), else plain blur (3), else solid anthracite so text stays readable.
    void EnableBlur()
    {
        var h = new WindowInteropHelper(this).Handle;
        foreach (var state in new[] { 4, 3 })
            if (TrySetAccent(h, state)) return;
        Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x1E, 0x21, 0x24));
    }

    static bool TrySetAccent(IntPtr h, int state)
    {
        var a = new Accent { State = state, Flags = 2, Color = unchecked((int)0xB324211E) }; // AABBGGRR = #1E2124 @ 70%
        var size = Marshal.SizeOf<Accent>();
        var p = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(a, p, false);
            var d = new WinCompAttr { Attr = 19, Data = p, Size = size }; // WCA_ACCENT_POLICY
            return SetWindowCompositionAttribute(h, ref d) != 0;
        }
        catch { return false; }
        finally { Marshal.FreeHGlobal(p); }
    }

    // A maximized borderless WPF window overflows the screen by the resize border; inset it.
    void OnState()
    {
        var max = WindowState == WindowState.Maximized;
        Frame.Margin = new Thickness(max ? 7 : 0);
        MaxBtn.Content = max ? "\uE923" : "\uE922";
    }

    void Min_Click(object s, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void Max_Click(object s, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    void Close_Click(object s, RoutedEventArgs e) => Close();
}
