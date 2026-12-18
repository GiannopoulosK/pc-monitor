using System.Windows;
using System.Windows.Media;

namespace PcMonitor.App;

static class GaugeInk
{
    public static readonly Brush Mint = Freeze(new SolidColorBrush(Color.FromRgb(0x3D, 0xDC, 0x97)));
    public static readonly Brush Warm = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0xC4, 0x6B)));
    public static readonly Brush Hot = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0x7B, 0x72)));
    public static readonly Brush Track = Freeze(new SolidColorBrush(Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF)));
    static Brush Freeze(Brush b) { b.Freeze(); return b; }

    /// <summary>Mint until 80% of the limit, warm until 95%, then hot.</summary>
    public static Brush For(double fraction) => fraction >= 0.95 ? Hot : fraction >= 0.8 ? Warm : Mint;
}

/// <summary>Round gauge that fills clockwise from the top toward <see cref="Max"/> (the trigger temperature).</summary>
public sealed class Ring : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double?), typeof(Ring),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty MaxProperty = DependencyProperty.Register(nameof(Max), typeof(double), typeof(Ring),
        new FrameworkPropertyMetadata(60.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public double? Value { get => (double?)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double Max { get => (double)GetValue(MaxProperty); set => SetValue(MaxProperty, value); }
    public double Thickness { get; set; } = 10;

    protected override void OnRender(DrawingContext dc)
    {
        var r = Math.Min(ActualWidth, ActualHeight) / 2 - Thickness / 2;
        if (r <= 0) return;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        dc.DrawEllipse(null, new Pen(GaugeInk.Track, Thickness), c, r, r);
        if (Value is not { } v || !double.IsFinite(v) || Max <= 0) return;
        var f = Math.Clamp(v / Max, 0, 1);
        var pen = new Pen(GaugeInk.For(f), Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (f >= 0.999) { dc.DrawEllipse(null, pen, c, r, r); return; }
        if (f <= 0.001) return;
        var a = f * 2 * Math.PI;
        var start = new Point(c.X, c.Y - r);
        var end = new Point(c.X + r * Math.Sin(a), c.Y - r * Math.Cos(a));
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(start, false, false);
            ctx.ArcTo(end, new Size(r, r), 0, f > 0.5, SweepDirection.Clockwise, true, false);
        }
        g.Freeze();
        dc.DrawGeometry(null, pen, g);
    }
}

/// <summary>Rounded 0-100% bar.</summary>
public sealed class Bar : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double?), typeof(Bar),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public double? Value { get => (double?)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        var h = ActualHeight; var rad = h / 2;
        dc.DrawRoundedRectangle(GaugeInk.Track, null, new Rect(0, 0, ActualWidth, h), rad, rad);
        if (Value is not { } v || !double.IsFinite(v) || v <= 0) return;
        var w = Math.Max(h, ActualWidth * Math.Clamp(v / 100, 0, 1));
        dc.DrawRoundedRectangle(GaugeInk.For(v / 100), null, new Rect(0, 0, w, h), rad, rad);
    }
}

/// <summary>Little fan that spins at a speed that follows the real fan's rpm; still at 0 rpm or when not shown.</summary>
public sealed class FanSpinner : FrameworkElement
{
    public static readonly DependencyProperty RpmProperty = DependencyProperty.Register(nameof(Rpm), typeof(double?), typeof(FanSpinner),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((FanSpinner)d).Sync()));
    public double? Rpm { get => (double?)GetValue(RpmProperty); set => SetValue(RpmProperty, value); }

    private readonly RotateTransform _spin = new();
    private TimeSpan _last;
    private bool _hooked;

    public FanSpinner()
    {
        RenderTransform = _spin; RenderTransformOrigin = new Point(0.5, 0.5);
        IsVisibleChanged += (_, _) => Sync();
        Unloaded += (_, _) => Sync();
    }

    private bool Spinning => IsVisible && IsLoaded && Rpm is > 0;

    // Hooked to the render clock only while it is on screen and turning: no work while the window sits in the tray.
    private void Sync()
    {
        if (Spinning && !_hooked) { _last = TimeSpan.Zero; CompositionTarget.Rendering += Tick; _hooked = true; }
        else if (!Spinning && _hooked) { CompositionTarget.Rendering -= Tick; _hooked = false; }
    }

    private void Tick(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (_last != TimeSpan.Zero) _spin.Angle = (_spin.Angle + (now - _last).TotalSeconds * (Rpm ?? 0) * 0.3) % 360; // 1000 rpm -> 300 deg/s
        _last = now;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var s = Math.Min(ActualWidth, ActualHeight); if (s <= 0) return;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        var ink = Rpm is > 0 ? GaugeInk.Mint : GaugeInk.Track;
        for (int i = 0; i < 5; i++)
        {
            dc.PushTransform(new RotateTransform(i * 72, c.X, c.Y));
            dc.DrawEllipse(ink, null, new Point(c.X + s * 0.13, c.Y - s * 0.24), s * 0.13, s * 0.25); // a tilted, bubbly blade
            dc.Pop();
        }
        dc.DrawEllipse(Brushes.Transparent, new Pen(ink, 0), c, s * 0.1, s * 0.1);
        dc.DrawEllipse(GaugeInk.Track, null, c, s * 0.09, s * 0.09);
    }
}

/// <summary>Visible when the bound count is above zero.</summary>
public sealed class NonZeroToVisible : System.Windows.Data.IValueConverter
{
    public object Convert(object v, Type t, object p, System.Globalization.CultureInfo c) => v is int n && n > 0 ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object v, Type t, object p, System.Globalization.CultureInfo c) => throw new NotSupportedException();
}
