using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace PcMonitor.App
{
    /// <summary>The same rule as in the Windows app's Xmas.cs.</summary>
    static class Xmas { public static bool IsOn(bool? choice, DateTime now) => choice ?? now.Month == 12; }
}

namespace PcMonitor.Linux.Ui
{
    /// <summary>The Christmas layer: snow on the cards, one Santa cap, frost and falling snow. Purely decorative, never takes a click.</summary>
    public sealed class Xmas
    {
        /// <summary>Set once on the window; every part inherits it.</summary>
        public static readonly AttachedProperty<bool> OnProperty = AvaloniaProperty.RegisterAttached<Xmas, Control, bool>("On", inherits: true);
        public static bool GetOn(Control c) => c.GetValue(OnProperty);
        public static void SetOn(Control c, bool v) => c.SetValue(OnProperty, v);
        internal static readonly IBrush Snow = Ink.Of("#F3F8FA"), Shade = Ink.Of("#C6D6DE");
    }

    /// <summary>Uneven snow lying on the top edge of the panel it covers, between the two round corners. Same width, same snow.</summary>
    public sealed class Ridge : Control
    {
        static Ridge() => AffectsRender<Ridge>(Xmas.OnProperty);
        public Ridge() { IsHitTestVisible = false; ClipToBounds = false; }

        public override void Render(DrawingContext dc)
        {
            double w = Bounds.Width;
            if (!Xmas.GetOn(this) || w < 50) return;
            var rnd = new Random((int)w);
            double x0 = 16, x1 = w - 15, x = x0;
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(new Point(x0, 1.5), true);
                while (x < x1) // mounds
                {
                    double s = Math.Min(x1 - x, 26 + rnd.NextDouble() * 46), h = s < 20 ? 1 : 2.5 + rnd.NextDouble() * 3;
                    c.QuadraticBezierTo(new Point(x + s / 2, -h * 1.6), new Point(x + s, x + s >= x1 ? 1.5 : -1));
                    x += s;
                }
                while (x > x0) // soft drips under the edge
                {
                    double s = Math.Min(x - x0, 12 + rnd.NextDouble() * 26), h = s < 12 ? 1 : 2 + rnd.NextDouble() * 6;
                    c.QuadraticBezierTo(new Point(x - s / 2, 1.5 + h), new Point(x - s, 1.5));
                    x -= s;
                }
                c.EndFigure(true);
            }
            using (dc.PushTransform(Matrix.CreateTranslation(0, 1.5))) dc.DrawGeometry(Xmas.Shade, null, g);
            dc.DrawGeometry(Xmas.Snow, null, g);
        }
    }

    /// <summary>A Santa cap on the top left corner of the panel it covers.</summary>
    public sealed class SantaCap : Control
    {
        static readonly IBrush Red = Ink.Of("#D23B42"), Fold = Ink.Of("#A82A33");
        static readonly Geometry Body = Geometry.Parse("M3,24 C4,12 10,-3 24,-5 C36,-6 43,4 43,15 C39,9 34,7 30,9 C32,14 32,19 32,24 Z"),
            Crease = Geometry.Parse("M30,9 C27,5 22,4 18,6 C24,9 27,15 27,24 L32,24 C32,19 32,14 30,9 Z");
        static SantaCap() => AffectsRender<SantaCap>(Xmas.OnProperty);
        public SantaCap() { IsHitTestVisible = false; ClipToBounds = false; }

        public override void Render(DrawingContext dc)
        {
            if (!Xmas.GetOn(this)) return;
            using var _ = dc.PushTransform(Matrix.CreateTranslation(-18, -26) * Matrix.CreateRotation(-24 * Math.PI / 180) * Matrix.CreateTranslation(18 - 11, 26 - 17) * Matrix.CreateScale(0.74, 0.74));
            dc.DrawGeometry(Red, null, Body); dc.DrawGeometry(Fold, null, Crease);
            dc.DrawEllipse(Xmas.Shade, null, new Point(43.5, 17.7), 4.6, 4.6); dc.DrawEllipse(Xmas.Snow, null, new Point(43, 17), 4.4, 4.4);
            dc.DrawRectangle(Xmas.Shade, null, new Rect(0, 22.5, 35, 8.5), 4.2, 4.2); dc.DrawRectangle(Xmas.Snow, null, new Rect(0, 21.5, 35, 8.2), 4.1, 4.1);
        }
    }

    /// <summary>Falling snow, only while visible.</summary>
    public sealed class Snowfall : Animated
    {
        sealed class Flake { public double X, Y, R, Speed, Phase; }
        static readonly IBrush Far = Ink.Of("#78F3F8FA"), Near = Ink.Of("#D7F3F8FA");
        static readonly IPen Arm = new Pen(Near, 1);
        readonly Random rnd = new();
        readonly List<Flake> flakes = [];

        static Snowfall() => Xmas.OnProperty.Changed.AddClassHandler<Snowfall>((s, _) => s.Sync());
        public Snowfall() => IsHitTestVisible = false;

        protected override bool Wants => Xmas.GetOn(this);

        protected override void OnSizeChanged(SizeChangedEventArgs e)
        {
            base.OnSizeChanged(e);
            int n = (int)Math.Clamp(e.NewSize.Width * e.NewSize.Height / 14000, 30, 140);
            while (flakes.Count > n) flakes.RemoveAt(flakes.Count - 1);
            while (flakes.Count < n)
            {
                double r = 0.9 + Math.Pow(rnd.NextDouble(), 2.2) * 3.6;
                flakes.Add(new Flake { X = rnd.NextDouble(), Y = rnd.NextDouble() * e.NewSize.Height, R = r, Speed = 12 + r * 11, Phase = rnd.NextDouble() * 7 });
            }
            Sync();
        }

        protected override void Step(double dt)
        {
            foreach (var f in flakes)
            {
                f.Y += f.Speed * dt; f.Phase += dt * 0.8;
                if (f.Y > Bounds.Height + 6) { f.Y = -6; f.X = rnd.NextDouble(); }
            }
            InvalidateVisual();
        }

        public override void Render(DrawingContext dc)
        {
            foreach (var f in flakes)
            {
                var p = new Point(f.X * Bounds.Width + Math.Sin(f.Phase) * 9, f.Y);
                if (f.R < 3) { dc.DrawEllipse(f.R < 1.7 ? Far : Near, null, p, f.R, f.R); continue; }
                for (int i = 0; i < 3; i++) // the big ones are six-armed crystals, slowly turning
                {
                    var v = new Vector(Math.Cos(f.Phase * 0.5 + i * Math.PI / 3), Math.Sin(f.Phase * 0.5 + i * Math.PI / 3)) * f.R * 1.3;
                    dc.DrawLine(Arm, p - v, p + v);
                }
            }
        }
    }

    /// <summary>Frost growing in from the window corners; thousands of lines, so drawn once per size into a picture.</summary>
    public sealed class Frost : Control
    {
        static readonly IPen[] Ice = [.. Enumerable.Range(0, 4).Select(i => new Pen(new SolidColorBrush(Color.FromArgb((byte)(105 - 20 * i), 0xE4, 0xF3, 0xF8)), 1.2 - 0.2 * i, lineCap: PenLineCap.Round))];
        RenderTargetBitmap? _pic;
        public Frost() => IsHitTestVisible = false;

        protected override void OnSizeChanged(SizeChangedEventArgs e) { base.OnSizeChanged(e); _pic?.Dispose(); _pic = null; }
        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { base.OnDetachedFromVisualTree(e); _pic?.Dispose(); _pic = null; }

        public override void Render(DrawingContext dc)
        {
            if (Bounds.Width < 1 || Bounds.Height < 1) return;
            if (_pic is null)
            {
                var k = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
                _pic = new RenderTargetBitmap(PixelSize.FromSize(Bounds.Size, k), new Vector(96 * k, 96 * k));
                using var d = _pic.CreateDrawingContext();
                Paint(d, Bounds.Width, Bounds.Height);
            }
            dc.DrawImage(_pic, new Rect(Bounds.Size));
        }

        static void Paint(DrawingContext dc, double w, double h)
        {
            var r = new Random(12); // the same frost every time
            foreach (var (x, y, inward) in new[] { (0.0, 0.0, 45.0), (w, 0, 135), (w, h, 225), (0, h, 315) })
            {
                double size = x > 0 && y == 0 ? 0.6 : 1; // smaller behind the window buttons
                var at = new RelativePoint(x, y, RelativeUnit.Absolute);
                dc.DrawRectangle(new RadialGradientBrush
                {
                    Center = at, GradientOrigin = at, RadiusX = new RelativeScalar(190 * size, RelativeUnit.Absolute), RadiusY = new RelativeScalar(150 * size, RelativeUnit.Absolute),
                    GradientStops = { new GradientStop(Color.Parse("#46DCEEF5"), 0), new GradientStop(Color.Parse("#00DCEEF5"), 1) },
                }, null, new Rect(0, 0, w, h));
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
}
