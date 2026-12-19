// Offscreen renders of the app UI over fake services. Never touches hardware: no backend, guard or control loop.
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PcMonitor.App;
using PcMonitor.App.Tests;
using PcMonitor.App.ViewModels;
using PcMonitor.Core.Calibration;
using PcMonitor.Core.Control;
using PcMonitor.Core.Curves;
using PcMonitor.Core.Hardware;
using PcMonitor.Core.Profiles;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        var dir = System.IO.Path.GetFullPath(args.Length > 0 ? args[0] : "shots");
        System.IO.Directory.CreateDirectory(dir);

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/PcMonitor;component/Theme.xaml", UriKind.Relative) });

        string[] names = ["Fan #1", "Fan #2", "Fan #3", "Fan #4", "Fan #5", "Fan #6", "GPU Fan 1", "GPU Fan 2"];
        double?[] rpm = [820, 1150, 0, 0, 790, 900, 0, 0];
        double?[] duty = [34, 41, null, null, 34, 38, 0, 0];
        var fans = names.Select((n, i) => new FanChannel($"f{i}", n, n.StartsWith("GPU") ? FanKind.Gpu : FanKind.Motherboard, i != 2 && i != 3)).ToArray();
        FanProfileEntry Entry(FanChannel f, string why) => new(f.Id,
            new FanCurve([new(30, 25), new(45, 38), new(55, 70), new(60, 100)]),
            f.Kind == FanKind.Gpu ? FanSource.Gpu : FanSource.MaxCpuGpu, 22, why);
        var controllable = fans.Where(f => f.Controllable).ToArray();
        var profile = new Profile(DateTime.UtcNow, "gemma4:12b",
            controllable.Select(f => Entry(f, "Quiet below 45 \u00b0C, ramps to full by 60 \u00b0C.")).ToList());

        var svc = new FakeServices
        {
            Settings = new Settings(Christmas: args.Contains("--xmas")), // the README shots stay plain in December too
            Fans = fans, Profile = profile, RunningDryRun = false,
            Result = new AutoConfigResult(true, profile,
                [], ["Fan #1: raised the first point from 18% to the 22% stall duty.",
                     "Fan #3 runs at a fixed speed; set that header to PWM or DC mode in BIOS to control it. It is not in the profile."], null),
        };
        var vm = new MainViewModel(svc);
        var win = new MainWindow(vm);
        var root = (FrameworkElement)win.Content;

        // Five minutes of believable history, then one live tick.
        var now = DateTime.UtcNow;
        var rnd = new Random(7);
        for (var s = 300; s > 0; s -= 3)
            vm.Dashboard.Chart.Add(now.AddSeconds(-s),
                45 + 4 * Math.Sin(s / 40.0) + rnd.NextDouble() * 2, 41 + 2 * Math.Sin(s / 70.0) + rnd.NextDouble());
        var snap = new SensorSnapshot(now, 47, 41, 18, 6, 4300, 300,
            fans.Select((f, i) => (f.Id, rpm[i])).ToDictionary(x => x.Id, x => x.Item2),
            fans.Select((f, i) => (f.Id, duty[i])).ToDictionary(x => x.Id, x => x.Item2), 37);
        vm.Dashboard.OnTick(snap, new Dictionary<string, double>());
        vm.Settings.GetType(); // touch so settings load before the first render

        if (args.Contains("--live")) // show the real window (glow, rounded corners, live charts) on a plain backdrop and photograph each page
        {
            const int M = 60; // backdrop margin around the window, in DIPs
            win.WindowStartupLocation = WindowStartupLocation.Manual; win.Left = 200; win.Top = 100; win.Width = 1100; win.Height = 820; win.Topmost = true;
            var back = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, Topmost = true, Background = new SolidColorBrush(Color.FromRgb(0x14, 0x16, 0x18)),
                Left = win.Left - M, Top = win.Top - M, Width = win.Width + 2 * M, Height = win.Height + 2 * M };
            back.Show(); win.Show();
            var pages = new (string Name, Action Prep)[]
            {
                ("dashboard", () => vm.Page = "Dashboard"),
                ("autoconfig", () => { vm.Page = "AutoConfig"; vm.AutoConfig.Show(svc.Result); }),
                ("settings", () => vm.Page = "Settings"),
            };
            var i = 0;
            var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
            pages[0].Prep();
            t.Tick += (_, _) =>
            {
                var k = VisualTreeHelper.GetDpi(win).DpiScaleX;
                int x = (int)((win.Left - M) * k), y = (int)((win.Top - M) * k), w = (int)((win.ActualWidth + 2 * M) * k), h = (int)((win.ActualHeight + 2 * M) * k);
                using (var bmp = new System.Drawing.Bitmap(w, h))
                {
                    using (var g = System.Drawing.Graphics.FromImage(bmp)) g.CopyFromScreen(x, y, 0, 0, new System.Drawing.Size(w, h));
                    bmp.Save(System.IO.Path.Combine(dir, $"{pages[i].Name}.png"));
                }
                if (++i == pages.Length) { t.Stop(); app.Shutdown(); return; }
                pages[i].Prep();
            };
            t.Start();
            app.Run();
            return;
        }

        void Mode(string m) { svc.ControlMode = m; svc.BoostText = ""; vm.Dashboard.Refresh(); }
        var shots = new (string Name, Action Prep, int H)[]
        {
            ("dashboard", () => vm.Page = "Dashboard", 780),
            ("dashboard-tall", () => vm.Page = "Dashboard", 1000),
            ("dashboard-boost", () => { vm.Page = "Dashboard"; Mode("Normal"); svc.BoostText = "Boost \u00b7 Cyberpunk 2077 \u00b7 GPU +100/+500 MHz, 212 W"; vm.Dashboard.Refresh(); }, 1000),
            ("dashboard-idle", () => { vm.Page = "Dashboard"; Mode("Idle"); }, 1000),
            ("dashboard-safety", () => { vm.Page = "Dashboard"; Mode("Safety 100%"); }, 1000),
            ("autoconfig-idle", () => { Mode("Normal"); vm.Page = "AutoConfig"; }, 780),
            ("autoconfig-result", () => { vm.Page = "AutoConfig"; vm.AutoConfig.Show(svc.Result); }, 780),
            ("settings", () => vm.Page = "Settings", 1100),
        };
        var n = 0;
        foreach (var (name, prep, h) in shots)
        {
            prep();
            var path = System.IO.Path.Combine(dir, $"{++n:00}-{name}.png");
            Render(root, path, h);
            Console.WriteLine(path);
        }
        app.Shutdown();
    }

    static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    static void Render(FrameworkElement root, string path, int H)
    {
        const int W = 1200;
        // Root stays inside its Window so the Window.Resources data templates still apply.
        root.Measure(new Size(W, H)); root.Arrange(new Rect(0, 0, W, H));
        root.UpdateLayout(); Pump(); root.UpdateLayout(); Pump();
        var bg = new DrawingVisual();
        using (var dc = bg.RenderOpen()) dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x1E, 0x21, 0x24)), null, new Rect(0, 0, W, H));
        var rtb = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(bg); rtb.Render(root);
        var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(rtb));
        using var f = System.IO.File.Create(path); enc.Save(f);
    }
}
