using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;

namespace PcMonitor.App;

/// <summary>The Christmas layer: snow on the cards, one Santa cap, frost and falling snow over the window. Purely decorative, never takes a click.</summary>
public static class Xmas
{
    /// <summary>Without a choice in Settings the theme shows itself in December only.</summary>
    public static bool IsOn(bool? choice, DateTime now) => choice ?? now.Month == 12;

    /// <summary>Set once on the window; every card inherits it.</summary>
    public static readonly DependencyProperty OnProperty = DependencyProperty.RegisterAttached("On", typeof(bool), typeof(Xmas),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));
    public static bool GetOn(DependencyObject o) => (bool)o.GetValue(OnProperty);
    public static void SetOn(DependencyObject o, bool v) => o.SetValue(OnProperty, v);

    /// <summary>A ridge of snow along the top of this element while <see cref="OnProperty"/> is true.</summary>
    public static readonly DependencyProperty SnowProperty = DependencyProperty.RegisterAttached("Snow", typeof(bool), typeof(Xmas),
        new PropertyMetadata(false, (o, e) => { if (e.NewValue is true && o is FrameworkElement el) el.Loaded += (_, _) => Adorn(el, false); }));
    public static bool GetSnow(DependencyObject o) => (bool)o.GetValue(SnowProperty);
    public static void SetSnow(DependencyObject o, bool v) => o.SetValue(SnowProperty, v);

    /// <summary>A Santa cap on the top left corner of this element while <see cref="OnProperty"/> is true.</summary>
    public static readonly DependencyProperty CapProperty = DependencyProperty.RegisterAttached("Cap", typeof(bool), typeof(Xmas),
        new PropertyMetadata(false, (o, e) => { if (e.NewValue is true && o is FrameworkElement el) el.Loaded += (_, _) => Adorn(el, true); }));
    public static bool GetCap(DependencyObject o) => (bool)o.GetValue(CapProperty);
    public static void SetCap(DependencyObject o, bool v) => o.SetValue(CapProperty, v);

    static void Adorn(FrameworkElement el, bool cap)
    {
        // Loaded can fire again for the same element; the layer of a scroll viewer scrolls and clips with it.
        if (AdornerLayer.GetAdornerLayer(el) is { } layer && layer.GetAdorners(el)?.OfType<XmasAdorner>().Any() != true)
            layer.Add(new XmasAdorner(el, cap));
    }

    internal static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }
    internal static SolidColorBrush Ink(byte a, byte r, byte g, byte b) => Frozen(new SolidColorBrush(Color.FromArgb(a, r, g, b)));
}

sealed class XmasAdorner : Adorner, IMultiValueConverter
{
    static readonly Brush Red = Xmas.Ink(255, 0xD2, 0x3B, 0x42), Fold = Xmas.Ink(255, 0xA8, 0x2A, 0x33),
        Snow = Xmas.Ink(255, 0xF3, 0xF8, 0xFA), Shade = Xmas.Ink(255, 0xC6, 0xD6, 0xDE);
    static readonly Geometry Body = Xmas.Frozen(Geometry.Parse("M3,24 C4,12 10,-3 24,-5 C36,-6 43,4 43,15 C39,9 34,7 30,9 C32,14 32,19 32,24 Z"));
    static readonly Geometry Crease = Xmas.Frozen(Geometry.Parse("M30,9 C27,5 22,4 18,6 C24,9 27,15 27,24 L32,24 C32,19 32,14 30,9 Z"));

    readonly bool cap;

    public XmasAdorner(FrameworkElement card, bool cap) : base(card)
    {
        this.cap = cap;
        IsHitTestVisible = false;
        var b = new MultiBinding { Converter = this };
        b.Bindings.Add(new Binding { Source = card, Path = new PropertyPath(Xmas.OnProperty) });
        b.Bindings.Add(new Binding(nameof(IsVisible)) { Source = card }); // a layer keeps drawing for collapsed cards
        SetBinding(VisibilityProperty, b);
    }

    public object Convert(object[] v, Type t, object p, CultureInfo c) => v.All(x => x is true) ? Visibility.Visible : Visibility.Collapsed;
    public object[] ConvertBack(object v, Type[] t, object p, CultureInfo c) => throw new NotSupportedException();

    protected override void OnRender(DrawingContext dc)
    {
        if (cap) { DrawCap(dc); return; }
        double w = AdornedElement.RenderSize.Width;
        if (w < 50) return;
        var ridge = Ridge(w);
        dc.PushTransform(new TranslateTransform(0, 1.5)); dc.DrawGeometry(Shade, null, ridge); dc.Pop();
        dc.DrawGeometry(Snow, null, ridge);
    }

    static void DrawCap(DrawingContext dc)
    {
        dc.PushTransform(new ScaleTransform(0.74, 0.74));
        dc.PushTransform(new TranslateTransform(-11, -17)); dc.PushTransform(new RotateTransform(-24, 18, 26));
        dc.DrawGeometry(Red, null, Body); dc.DrawGeometry(Fold, null, Crease);
        dc.DrawEllipse(Shade, null, new Point(43.5, 17.7), 4.6, 4.6); dc.DrawEllipse(Snow, null, new Point(43, 17), 4.4, 4.4);
        dc.DrawRoundedRectangle(Shade, null, new Rect(0, 22.5, 35, 8.5), 4.2, 4.2); dc.DrawRoundedRectangle(Snow, null, new Rect(0, 21.5, 35, 8.2), 4.1, 4.1);
        dc.Pop(); dc.Pop(); dc.Pop();
    }

    // Uneven snow lying on the top edge, between the two round corners. Same width, same snow.
    static Geometry Ridge(double w)
    {
        var rnd = new Random((int)w);
        double x0 = 16, x1 = w - 15, x = x0;
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(new Point(x0, 1.5), true, true);
            while (x < x1) // mounds
            {
                double s = Math.Min(x1 - x, 26 + rnd.NextDouble() * 46), h = s < 20 ? 1 : 2.5 + rnd.NextDouble() * 3;
                c.QuadraticBezierTo(new Point(x + s / 2, -h * 1.6), new Point(x + s, x + s >= x1 ? 1.5 : -1), true, true);
                x += s;
            }
            while (x > x0) // soft drips under the edge
            {
                double s = Math.Min(x - x0, 12 + rnd.NextDouble() * 26), h = s < 12 ? 1 : 2 + rnd.NextDouble() * 6;
                c.QuadraticBezierTo(new Point(x - s / 2, 1.5 + h), new Point(x - s, 1.5), true, true);
                x -= s;
            }
        }
        return Xmas.Frozen(g);
    }
}

/// <summary>Frost growing in from the window corners (drawn once per size) and falling snow (about 30 frames a second, only while visible).</summary>
public sealed class SnowOverlay : FrameworkElement
{
    sealed class Flake { public double X, Y, R, Speed, Phase; }

    static readonly Pen[] Ice = [.. Enumerable.Range(0, 4).Select(i => Xmas.Frozen(new Pen(Xmas.Ink((byte)(105 - 20 * i), 0xE4, 0xF3, 0xF8), 1.2 - 0.2 * i)
        { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }))];
    static readonly Brush Far = Xmas.Ink(120, 0xF3, 0xF8, 0xFA), Near = Xmas.Ink(215, 0xF3, 0xF8, 0xFA);
    static readonly Pen Arm = Xmas.Frozen(new Pen(Near, 1));

    readonly DrawingVisual frost = new() { CacheMode = new BitmapCache() }, snow = new();
    readonly DispatcherTimer timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(33) };
    readonly System.Diagnostics.Stopwatch clock = new();
    readonly Random rnd = new();
    readonly List<Flake> flakes = [];

    public SnowOverlay()
    {
        IsHitTestVisible = false;
        AddVisualChild(frost); AddVisualChild(snow);
        timer.Tick += (_, _) => Fall();
        IsVisibleChanged += (_, _) =>
        {
            // Windows' "animation effects" switch off means no moving snow.
            if (IsVisible && SystemParameters.ClientAreaAnimation) { clock.Restart(); timer.Start(); } else timer.Stop();
        };
        SizeChanged += (_, _) => { DrawFrost(); Scatter(); };
    }

    protected override int VisualChildrenCount => 2;
    protected override Visual GetVisualChild(int i) => i == 0 ? frost : snow;

    void Scatter()
    {
        int n = (int)Math.Clamp(ActualWidth * ActualHeight / 14000, 30, 140);
        while (flakes.Count > n) flakes.RemoveAt(flakes.Count - 1);
        while (flakes.Count < n)
        {
            double r = 0.9 + Math.Pow(rnd.NextDouble(), 2.2) * 3.6;
            flakes.Add(new Flake { X = rnd.NextDouble(), Y = rnd.NextDouble() * ActualHeight, R = r, Speed = 12 + r * 11, Phase = rnd.NextDouble() * 7 });
        }
        DrawSnow();
    }

    void Fall()
    {
        double dt = Math.Min(0.1, clock.Elapsed.TotalSeconds); clock.Restart();
        if (Window.GetWindow(this)?.WindowState == WindowState.Minimized) return;
        foreach (var f in flakes)
        {
            f.Y += f.Speed * dt; f.Phase += dt * 0.8;
            if (f.Y > ActualHeight + 6) { f.Y = -6; f.X = rnd.NextDouble(); }
        }
        DrawSnow();
    }

    void DrawSnow()
    {
        using var dc = snow.RenderOpen();
        foreach (var f in flakes)
        {
            var p = new Point(f.X * ActualWidth + Math.Sin(f.Phase) * 9, f.Y);
            if (f.R < 3) { dc.DrawEllipse(f.R < 1.7 ? Far : Near, null, p, f.R, f.R); continue; }
            for (int i = 0; i < 3; i++) // the big ones are six-armed crystals, slowly turning
            {
                var v = new Vector(Math.Cos(f.Phase * 0.5 + i * Math.PI / 3), Math.Sin(f.Phase * 0.5 + i * Math.PI / 3)) * f.R * 1.3;
                dc.DrawLine(Arm, p - v, p + v);
            }
        }
    }

    void DrawFrost()
    {
        double w = ActualWidth, h = ActualHeight;
        var r = new Random(12); // the same frost every time
        using var dc = frost.RenderOpen();
        foreach (var (x, y, inward) in new[] { (0.0, 0.0, 45.0), (w, 0, 135), (w, h, 225), (0, h, 315) })
        {
            double size = x > 0 && y == 0 ? 0.6 : 1; // smaller behind the window buttons
            var mist = new RadialGradientBrush(Color.FromArgb(70, 0xDC, 0xEE, 0xF5), Color.FromArgb(0, 0xDC, 0xEE, 0xF5))
                { MappingMode = BrushMappingMode.Absolute, Center = new(x, y), GradientOrigin = new(x, y), RadiusX = 190 * size, RadiusY = 150 * size };
            dc.DrawRectangle(Xmas.Frozen(mist), null, new Rect(0, 0, w, h));
            for (int i = -5; i <= 5; i++) // long along the edges, short into the page
                Fern(dc, r, new Point(x, y), inward + i * 8.6 + r.NextDouble() * 4, (34 + i * i * 4.6 + r.NextDouble() * 22) * size, 0);
        }
        // Rime: short crystals all along the rim, thinning out towards the middle of each side.
        foreach (var (from, along, deg, len) in new[] { (new Point(0, 0), new Vector(1, 0), 90.0, w), (new Point(w, 0), new Vector(0, 1), 180, h), (new Point(0, h), new Vector(1, 0), 270, w), (new Point(0, 0), new Vector(0, 1), 0, h) })
            for (double t = 8; t < len; t += 5 + r.NextDouble() * 7)
            {
                double edge = Math.Abs(t / len - 0.5) * 2; // 0 in the middle, 1 at the corner
                if (r.NextDouble() < 0.25 + edge) Fern(dc, r, from + along * t, deg + (r.NextDouble() - 0.5) * 70, 4 + edge * edge * 20 * r.NextDouble() + 5 * r.NextDouble(), 1);
            }
    }

    // An ice fern: a stem with side needles at 60 degrees that shorten towards the tip.
    static void Fern(DrawingContext dc, Random r, Point p, double deg, double len, int depth)
    {
        var d = new Vector(Math.Cos(deg * Math.PI / 180), Math.Sin(deg * Math.PI / 180));
        dc.DrawLine(Ice[depth], p, p + d * len);
        if (depth == 3 || len < 5) return;
        double step = depth == 0 ? 7 : 4.5;
        for (double t = step * 1.5; t < len; t += step * (0.8 + r.NextDouble() * 0.4))
            foreach (var side in new[] { -60, 60 })
                Fern(dc, r, p + d * t, deg + side, (len - t) * (depth == 0 ? 0.3 : 0.4) * (0.6 + r.NextDouble() * 0.6), depth + 1);
    }
}
