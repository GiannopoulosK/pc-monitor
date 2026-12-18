using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PcMonitor.App;

/// <summary>A small fan glyph drawn in code, so there is no icon file to ship.</summary>
static class TrayIcon
{
    /// <summary>A mint five-blade fan on an anthracite bubble; the same look as the dashboard's spinning fans.</summary>
    public static BitmapSource Make(int size = 32)
    {
        double k = size / 32.0;
        var mint = new SolidColorBrush(Color.FromRgb(0x3D, 0xDC, 0x97));
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(k, k));
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0x23, 0x28, 0x2C)), null, new Rect(0, 0, 32, 32), 9, 9);
            for (int i = 0; i < 5; i++)
            {
                dc.PushTransform(new RotateTransform(i * 72, 16, 16));
                dc.DrawEllipse(mint, null, new Point(19.2, 9.2), 3.6, 6.6);
                dc.Pop();
            }
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0x23, 0x28, 0x2C)), null, new Point(16, 16), 3, 3);
            dc.Pop();
        }
        var bmp = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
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
