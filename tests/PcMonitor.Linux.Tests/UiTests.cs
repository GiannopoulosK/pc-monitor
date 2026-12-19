using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Logging;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PcMonitor.App.Tests;
using PcMonitor.App.ViewModels;
using PcMonitor.Core.Calibration;
using PcMonitor.Core.Control;
using PcMonitor.Core.Curves;
using PcMonitor.Core.Hardware;
using PcMonitor.Core.Profiles;
using PcMonitor.Linux.Ui;

namespace PcMonitor.Linux.Tests;

/// <summary>The real window over made-up data, drawn without a screen. Set PCMONITOR_SHOTS to a folder to keep the pictures.</summary>
public class UiTests
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<Ui.App>().UseSkia().WithInterFont()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    sealed class Problems : ILogSink
    {
        public readonly List<string> Seen = [];
        public bool IsEnabled(LogEventLevel level, string area) => level >= LogEventLevel.Warning && area is LogArea.Binding or LogArea.Property;
        public void Log(LogEventLevel level, string area, object? source, string text) => Seen.Add($"{source}: {text}");
        public void Log(LogEventLevel level, string area, object? source, string text, params object?[] values)
        {
            if (source is CurvePlot && values is [.., "Value is null."]) return; // its page has just been closed
            Seen.Add($"{source}: {text} [{string.Join(" | ", values)}]");
        }
    }

    static (FakeServices, MainViewModel) Sample(bool xmas)
    {
        string[] names = ["Front 1", "Front 2", "Header 3", "Header 4", "Back fan", "CPU fan", "GPU Fan 1", "GPU Fan 2"];
        double?[] rpm = [820, 1150, 0, 0, 790, 900, 0, 0], duty = [34, 41, null, null, 34, 38, 0, 0];
        var fans = names.Select((n, i) => new FanChannel($"f{i}", n, n.StartsWith("GPU") ? FanKind.Gpu : FanKind.Motherboard, i is not (2 or 3))).ToArray();
        var profile = new Profile(DateTime.UtcNow, "gemma4:12b", [.. fans.Where(f => f.Controllable).Select(f => new FanProfileEntry(f.Id,
            new FanCurve([new(30, 25), new(45, 38), new(55, 70), new(60, 100)]), f.Kind == FanKind.Gpu ? FanSource.Gpu : FanSource.MaxCpuGpu, 22,
            "Quiet below 45 \u00b0C, ramps to full by 60 \u00b0C."))]);
        var svc = new FakeServices
        {
            Settings = new Settings(Christmas: xmas), Fans = fans, Profile = profile, RunningDryRun = false,
            Result = new AutoConfigResult(true, profile, [], ["Front 1: raised the first point from 18% to the 22% stall duty.", "Header 3 runs at a fixed speed."], null),
        };
        var vm = new MainViewModel(svc);
        var now = DateTime.UtcNow;
        var rnd = new Random(7);
        for (var s = 300; s > 0; s -= 3)
            vm.Dashboard.Chart.Add(now.AddSeconds(-s), 45 + 4 * Math.Sin(s / 40.0) + rnd.NextDouble() * 2, 41 + 2 * Math.Sin(s / 70.0) + rnd.NextDouble());
        vm.Dashboard.OnTick(new SensorSnapshot(now, 47, 41, 18, 6, 4300, 300, fans.Select((f, i) => (f.Id, rpm[i])).ToDictionary(x => x.Id, x => x.Item2),
            fans.Select((f, i) => (f.Id, duty[i])).ToDictionary(x => x.Id, x => x.Item2), 37), new Dictionary<string, double>());
        return (svc, vm);
    }

    static void Shot(Window w, string name)
    {
        for (var i = 0; i < 40; i++) { AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); } // let slides finish
        using var frame = w.CaptureRenderedFrame()!;
        if (Environment.GetEnvironmentVariable("PCMONITOR_SHOTS") is { Length: > 0 } dir) frame.Save(Path.Combine(dir, name + ".png"), new PngBitmapEncoderOptions());
    }

    [Fact]
    public async Task EveryPageDrawsAndTheControlsWork()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(UiTests));
        await session.Dispatch(() =>
        {
            var problems = new Problems();
            Logger.Sink = problems;
            var (svc, vm) = Sample(false);
            var w = new MainWindow(vm) { Width = 1140, Height = 1000 };
            w.Show();
            Shot(w, "dashboard");

            vm.Dashboard.SetMode.Execute("Full");
            Shot(w, "dashboard-full");
            Assert.Equal(FanMode.Full, svc.FanMode);
            vm.Dashboard.SetMode.Execute("Standard");

            vm.Page = "AutoConfig"; vm.AutoConfig.Show(svc.Result);
            Shot(w, "autoconfig");

            vm.Page = "Settings"; w.Height = 840;
            Shot(w, "settings");
            var rows = w.GetVisualDescendants().OfType<ItemsControl>().Single(i => i.Name == "Rows");
            w.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Extent.Height > 1000).ScrollToEnd();
            Shot(w, "settings-end");

            // Drag the first fan by its grip onto the third row.
            var first = vm.Settings.Sources[0];
            Point Row(double n) => rows.TranslatePoint(new Point(8, (n + 0.5) * rows.Bounds.Height / vm.Settings.Sources.Count), w)!.Value;
            w.MouseDown(Row(0), MouseButton.Left); w.MouseMove(Row(1)); w.MouseMove(Row(2)); w.MouseUp(Row(2), MouseButton.Left);
            Assert.Equal(2, vm.Settings.Sources.IndexOf(first));
            Assert.Equal(first.FanId, svc.Settings.FanOrder![2]);
            Shot(w, "settings-dragged");
            Assert.All(vm.Settings.Sources, s => Assert.NotNull(s.Selected)); // moving a row must not clear its choice

            w.Close();
            var (_, xmas) = Sample(true);
            var x = new MainWindow(xmas) { Width = 1140, Height = 1000 };
            x.Show();
            Shot(x, "xmas");
            x.Close();
            Assert.True(problems.Seen.Count == 0, string.Join("\n", problems.Seen.Distinct()));
        }, CancellationToken.None);
    }
}
