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
        SourceInitialized += (_, _) => { EnableBlur(); Round(); RoundCorners(); };
        SizeChanged += (_, _) => RoundCorners();
        StateChanged += (_, _) => OnState();
        glow = new GlowWindow(this);
        Closed += (_, _) => glow.Close();
    }

    readonly GlowWindow glow;
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int v, int size);
    // Windows' own 8px corner and grey border would sit outside our 22 DIP region and misalign the glow, so turn both off.
    void Round() { var h = new WindowInteropHelper(this).Handle; int square = 1, none = unchecked((int)0xFFFFFFFE); DwmSetWindowAttribute(h, 33, ref square, 4); DwmSetWindowAttribute(h, 34, ref none, 4); }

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
        // Flags: 2 = tint with Color, 16 = clip the blur to the window region; without 16 it fills the square corners outside the glow.
        var a = new Accent { State = state, Flags = 2 | 16, Color = unchecked((int)0xB324211E) }; // AABBGGRR = #1E2124 @ 70%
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
        Rim.Visibility = max ? Visibility.Collapsed : Visibility.Visible;
        MaxGlyph.Visibility = max ? Visibility.Collapsed : Visibility.Visible;
        RestoreGlyph.Visibility = max ? Visibility.Visible : Visibility.Collapsed;
        RoundCorners();
    }

    bool menuOpen = true;
    // Slides the side menu between full width and an icon strip, with a soft overshoot.
    void Menu_Click(object s, RoutedEventArgs e)
    {
        menuOpen = !menuOpen;
        Nav.BeginAnimation(WidthProperty, new System.Windows.Media.Animation.DoubleAnimation(menuOpen ? 232 : 60, TimeSpan.FromMilliseconds(300))
            { EasingFunction = new System.Windows.Media.Animation.BackEase { Amplitude = 0.25, EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut } });
        NavTip.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(menuOpen ? 1 : 0, TimeSpan.FromMilliseconds(180)));
    }

    // Big rounded corners: clip the window to a round rect (DWM only rounds 8 px). Off when maximized.
    [DllImport("gdi32.dll")] static extern IntPtr CreateRoundRectRgn(int x1, int y1, int x2, int y2, int w, int h);
    [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr h, IntPtr rgn, bool redraw);
    public const double CornerDip = 22;
    void RoundCorners()
    {
        var h = new WindowInteropHelper(this).Handle;
        if (h == IntPtr.Zero) return;
        if (WindowState == WindowState.Maximized) { SetWindowRgn(h, IntPtr.Zero, true); return; }
        var dpi = VisualTreeHelper.GetDpi(this);
        int w = (int)Math.Round(ActualWidth * dpi.DpiScaleX), hh = (int)Math.Round(ActualHeight * dpi.DpiScaleY), d = (int)Math.Round(2 * CornerDip * dpi.DpiScaleX);
        SetWindowRgn(h, CreateRoundRectRgn(0, 0, w + 1, hh + 1, d, d), true); // the window owns the region; no DeleteObject
    }

    void Min_Click(object s, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void Max_Click(object s, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    void Close_Click(object s, RoutedEventArgs e) => Close();
}
