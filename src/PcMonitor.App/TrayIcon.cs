using System.IO;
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

    /// <summary>The same glyph as a System.Drawing.Icon: H.NotifyIcon cannot take a RenderTargetBitmap as IconSource.</summary>
    public static System.Drawing.Icon MakeIcon()
    {
        var png = new MemoryStream();
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(Make()));
        enc.Save(png);
        var ico = new MemoryStream();
        var w = new BinaryWriter(ico);
        w.Write((short)0); w.Write((short)1); w.Write((short)1);          // ICONDIR: reserved, type=icon, count
        w.Write((byte)32); w.Write((byte)32); w.Write((byte)0); w.Write((byte)0); // 32x32, no palette
        w.Write((short)1); w.Write((short)32);                            // planes, bpp
        w.Write((int)png.Length); w.Write(22);                            // size, offset (6 + 16)
        w.Write(png.ToArray());
        w.Flush();
        ico.Position = 0;
        return new System.Drawing.Icon(ico);
    }
}
