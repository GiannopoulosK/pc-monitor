using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PcMonitor.App.ViewModels;
using PcMonitor.Core.Control;
using PcMonitor.Core.Hardware;

namespace PcMonitor.App.Tests;

/// <summary>Renders each view of MainWindow at 1280x800 with fake data. Needs a desktop session, no admin, no hardware.</summary>
public class SnapshotTests
{
    private const string Out = @"C:\dev\pc monitor\.taste-skill\app\shots";

    [Fact]
    public void Render_views() => Sta(() =>
    {
        if (Environment.GetEnvironmentVariable("PCMON_SNAPSHOT") != "1") return; // needs a desktop; skipped unless PCMON_SNAPSHOT=1
        Directory.CreateDirectory(Out);
        var svc = new FakeServices { Profile = new(DateTime.UtcNow, "gemma4:12b", [FakeServices.Entry("cpu"), FakeServices.Entry("aio")]) };
        var vm = new MainViewModel(svc);
        var rnd = new Random(7);
        var now = DateTime.UtcNow;
        for (var s = 300; s > 0; s--)
            vm.Dashboard.Chart.Add(now.AddSeconds(-s), 44 + 5 * Math.Sin(s / 40.0) + rnd.NextDouble() * 1.5, 40 + 2 * Math.Cos(s / 55.0) + rnd.NextDouble());
        var d = new Dictionary<string, double?> { ["cpu"] = 1180, ["sys1"] = 920, ["aio"] = 2310, ["sys2"] = 880, ["gpu"] = 0, ["sys3"] = 1010 };
        var duties = new Dictionary<string, double> { ["cpu"] = 40, ["sys1"] = 35, ["aio"] = 55, ["sys2"] = 35, ["gpu"] = 30 };
        vm.Dashboard.OnTick(new SensorSnapshot(now, 47, 41, 12, 3, 4610, 210, d, new Dictionary<string, double?>()), duties);

        var ac = vm.AutoConfig;
        svc.Result = FakeServices.SampleResult();
        ac.Log.Add("Testing CPU_FAN: 100% = 1450 rpm, stall at 25% duty");
        ac.Log.Add("Testing AIO_PUMP (case fan): 100% = 2400 rpm, stall at 25% duty");
        ac.Log.Add("Load test: CPU at 100% for 2 minutes, peak 71 \u00b0C");
        ac.Log.Add("Asking gemma4:12b...");
        ac.Show(svc.Result);

        var w = new MainWindow(vm) { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Left = -3000, Top = 0, Width = 1280, Height = 800, ShowInTaskbar = false };
        w.Show();
        foreach (var (page, file) in new[] { ("Dashboard", "dashboard.png"), ("AutoConfig", "autoconfig.png"), ("Settings", "settings.png") })
        {
            vm.Page = page;
            Pump();
            if (page == "Dashboard") vm.Dashboard.OnTick(new SensorSnapshot(now, 47, 41, 12, 3, 4610, 210, d, new Dictionary<string, double?>()), duties);
            Pump();
            Save(w, Path.Combine(Out, file));
        }
        w.Close();
        Assert.True(File.Exists(Path.Combine(Out, "settings.png")));
    });

    private static void Pump()
    {
        var f = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => f.Continue = false);
        Dispatcher.PushFrame(f);
        Thread.Sleep(150);
        f = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => f.Continue = false);
        Dispatcher.PushFrame(f);
    }

    private static void Save(FrameworkElement w, string path)
    {
        var bmp = new RenderTargetBitmap(1280, 800, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(w);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    private static void Sta(Action a)
    {
        Exception? err = null;
        var t = new Thread(() => { try { a(); } catch (Exception e) { err = e; } });
        t.SetApartmentState(ApartmentState.STA);
        t.Start(); t.Join();
        if (err is not null) throw new Exception("Snapshot failed", err);
    }
}
