using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PcMonitor.App;

/// <summary>A small fan glyph drawn in code, so there is no icon file to ship.</summary>
static class TrayIcon
{
    public static BitmapSource Make()
    {
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0x14, 0x14, 0x14)), null, new Point(16, 16), 15, 15);
            dc.DrawEllipse(null, new Pen(Brushes.White, 2.5), new Point(16, 16), 8, 8);
            dc.DrawEllipse(Brushes.White, null, new Point(16, 16), 2.5, 2.5);
        }
        var bmp = new RenderTargetBitmap(32, 32, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(dv);
        bmp.Freeze();
        return bmp;
    }
}
