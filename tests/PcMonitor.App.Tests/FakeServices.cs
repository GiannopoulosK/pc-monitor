using PcMonitor.App.ViewModels;
using PcMonitor.Core.Calibration;
using PcMonitor.Core.Control;
using PcMonitor.Core.Curves;
using PcMonitor.Core.Hardware;
using PcMonitor.Core.Profiles;

namespace PcMonitor.App.Tests;

public sealed class FakeServices : IAppServices
{
    public static readonly FanChannel[] SixFans =
    [
        new("cpu", "CPU_FAN", FanKind.Motherboard, true),
        new("sys1", "SYS_FAN1", FanKind.Motherboard, true),
        new("aio", "AIO_PUMP (case fan)", FanKind.Motherboard, true),
        new("sys2", "SYS_FAN2", FanKind.Motherboard, true),
        new("gpu", "GPU fan", FanKind.Gpu, true),
        new("sys3", "SYS_FAN3", FanKind.Motherboard, false),
    ];

    public Settings Settings { get; set; } = new();
    public bool RunningDryRun { get; set; } = true;
    public string ControlMode { get; set; } = "Normal";
    public PcMonitor.Core.Control.FanMode FanMode { get; set; }
    public IDictionary<string, PcMonitor.Core.Control.FanMode> FanOverrides { get; } = new Dictionary<string, PcMonitor.Core.Control.FanMode>();
    public Profile? Profile { get; set; }
    public IReadOnlyList<FanChannel> Fans { get; set; } = SixFans;
    public IReadOnlyList<string> Diagnostics { get; set; } = [];
    public string BoostText { get; set; } = "";
    public Settings? Saved;
    public Profile? Applied;
    public AutoConfigResult Result = new(false, null, [], [], "not set");
    public Exception? ApplyThrows, RunThrows, AutostartReadThrows, AutostartWriteThrows;
    public bool Autostart;

    public void SaveSettings(Settings s) { Saved = s; Settings = s; }
    public void ApplyProfile(Profile p) { if (ApplyThrows is not null) throw ApplyThrows; Applied = p; Profile = p; }

    public Task<AutoConfigResult> RunAutoConfigAsync(IProgress<string> progress, CancellationToken ct)
    {
        if (RunThrows is not null) throw RunThrows;
        progress.Report("Testing CPU_FAN");
        return Task.FromResult(Result);
    }

    public List<string> Tested = [];
    public TaskCompletionSource<string>? TestGate;
    public Task<string> TestFanAsync(string fanId, CancellationToken ct) { Tested.Add(fanId); return TestGate?.Task ?? Task.FromResult("done"); }

    public bool IsAutostartInstalled() => AutostartReadThrows is null ? Autostart : throw AutostartReadThrows;
    public void SetAutostart(bool on) { if (AutostartWriteThrows is not null) throw AutostartWriteThrows; Autostart = on; }

    public static FanProfileEntry Entry(string id, string reason = "Quiet below 45 °C, ramps to full by 60 °C.") =>
        new(id, new FanCurve([new(30, 25), new(45, 40), new(55, 75), new(60, 100)]), FanSource.MaxCpuGpu, 25, reason);

    public static AutoConfigResult SampleResult() => new(true,
        new Profile(DateTime.UtcNow, "gemma4:12b", [Entry("cpu"), Entry("aio", "Pump-style header: keeps a steady floor, then follows the hotter of CPU and GPU.")]),
        [], ["CPU_FAN: raised the first point from 18% to the 25% stall duty.",
             "SYS_FAN3 runs at a fixed speed; set that header to PWM or DC mode in BIOS to control it. It is not in the profile."], null);
}
