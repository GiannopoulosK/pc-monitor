using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace PcMonitor.App;

/// <summary>Click-through ring behind the main window: a thin mint rim whose light radiates outward only (eclipse corona).</summary>
public sealed class GlowWindow : Window
{
    const int Pad = 20, GWL_EXSTYLE = -20, TRANSPARENT = 0x20, LAYERED = 0x80000, TOOLWINDOW = 0x80, NOACTIVATE = 0x08000000;
    const uint SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOACTIVATE = 0x10;
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint f);

    readonly Window main;
    static readonly Color Mint = Color.FromRgb(0x3D, 0xDC, 0x97);

    public GlowWindow(Window main)
    {
        this.main = main;
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        ShowInTaskbar = false; ShowActivated = false; Focusable = false; ResizeMode = ResizeMode.NoResize;
        Owner = main;
        var grid = new Grid();
        grid.Children.Add(Ring(1.5, 22, 0.9));
        grid.Children.Add(Ring(1.5, 40, 0.35)); // wider, fainter halo
        Content = grid;
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            SetWindowLong(h, GWL_EXSTYLE, GetWindowLong(h, GWL_EXSTYLE) | TRANSPARENT | LAYERED | TOOLWINDOW | NOACTIVATE);
        };
        main.LocationChanged += (_, _) => Sync();
        main.SizeChanged += (_, _) => Sync();
        main.StateChanged += (_, _) => Sync();
        main.IsVisibleChanged += (_, _) => Sync();
        main.Activated += (_, _) => Sync();
        Sync();
    }

    static Border Ring(double thick, double blur, double opacity) => new()
    {
        Margin = new Thickness(Pad), CornerRadius = new CornerRadius(8),
        BorderBrush = new SolidColorBrush(Mint), BorderThickness = new Thickness(thick),
        Effect = new DropShadowEffect { Color = Mint, ShadowDepth = 0, BlurRadius = blur, Opacity = opacity },
    };

    void Sync()
    {
        if (!main.IsVisible || main.WindowState != WindowState.Normal) { if (IsVisible) Hide(); return; }
        Left = main.Left - Pad; Top = main.Top - Pad; Width = main.ActualWidth + 2 * Pad; Height = main.ActualHeight + 2 * Pad;
        if (!IsVisible) Show();
        var h = new WindowInteropHelper(this).Handle;
        var m = new WindowInteropHelper(main).Handle;
        if (h != IntPtr.Zero && m != IntPtr.Zero) SetWindowPos(h, m, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE); // glow directly below main in z
    }
}
