using PcMonitor.Core.Boost;
using PcMonitor.Core.Control;
using PcMonitor.Core.Hardware;
using PcMonitor.Core.Profiles;
using PcMonitor.Linux.Hw;

namespace PcMonitor.Linux.Tests;

/// <summary>A folder that looks like /sys and /proc of a desktop with a Nuvoton board chip, or of an ASUS laptop.</summary>
public sealed class FakePc : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "pcm-" + Guid.NewGuid().ToString("N")[..8]);
    public const string Asus = "sys/class/hwmon/hwmon1/";
    /// <param name="asusLaptop">Instead of the board chip, asus-wmi's two fans: a speed and an on/off switch each, no pwmN.</param>
    public FakePc(bool amdGpu = false, bool asusLaptop = false)
    {
        if (asusLaptop) { Laptop(); return; }
        Put("sys/class/hwmon/hwmon0/name", "coretemp");
        Put("sys/class/hwmon/hwmon0/temp1_input", "47000"); Put("sys/class/hwmon/hwmon0/temp1_label", "Package id 0");
        Put("sys/class/hwmon/hwmon0/temp2_input", "99000"); Put("sys/class/hwmon/hwmon0/temp2_label", "Core 0");
        Put("sys/class/hwmon/hwmon1/name", "nct6798");
        for (var n = 1; n <= 2; n++)
        {
            Put(Pwm(n), "102"); Put(Pwm(n) + "_enable", "5"); Put($"sys/class/hwmon/hwmon1/fan{n}_input", (900 * n).ToString());
        }
        Put("sys/class/hwmon/hwmon1/fan3_input", "0"); // speed only, no control
        Put("proc/stat", "cpu  100 0 100 800 0 0 0 0 0 0\n"); Put("proc/meminfo", "MemTotal: 1000 kB\nMemFree: 1 kB\nMemAvailable: 600 kB\n");
        Put("sys/devices/system/cpu/cpu0/cpufreq/scaling_cur_freq", "4200000");
        if (!amdGpu) return;
        Put("sys/class/hwmon/hwmon2/name", "amdgpu"); Put("sys/class/hwmon/hwmon2/temp1_input", "51000");
        Put("sys/class/hwmon/hwmon2/device/gpu_busy_percent", "12"); Put("sys/class/hwmon/hwmon2/freq1_input", "1500000000");
    }
    private void Laptop()
    {
        Put("sys/class/hwmon/hwmon0/name", "k10temp");
        Put("sys/class/hwmon/hwmon0/temp1_input", "47000"); Put("sys/class/hwmon/hwmon0/temp1_label", "Tctl");
        Put(Asus + "name", "asus");
        Put(Asus + "fan1_input", "0"); Put(Asus + "fan1_label", "cpu_fan"); Put(Asus + "pwm1_enable", "2");
        // asus-wmi reports 0 for the GPU fan until something is written, although it is automatic.
        Put(Asus + "fan2_input", "0"); Put(Asus + "fan2_label", "gpu_fan"); Put(Asus + "pwm2_enable", "0");
        Put("proc/stat", "cpu  100 0 100 800 0 0 0 0 0 0\n"); Put("proc/meminfo", "MemTotal: 1000 kB\nMemAvailable: 600 kB\n");
    }
    public static string Pwm(int n) => "sys/class/hwmon/hwmon1/pwm" + n;
    public void Put(string f, string v) { var p = Path.Combine(Root, f); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllText(p, v); }
    public string Get(string f) => File.ReadAllText(Path.Combine(Root, f));
    public void Dispose() { try { Directory.Delete(Root, true); } catch { } }
}

public class LinuxBackendTests
{
    const string Fan1 = "nct6798/fan1";

    [Fact]
    public void ReadsTheSensors()
    {
        using var pc = new FakePc(amdGpu: true);
        using var hw = new LinuxBackend(pc.Root, new Dictionary<string, string> { [Fan1] = "CPU cooler" });
        Assert.Null(hw.Read().CpuLoadPct); // needs two readings
        pc.Put("proc/stat", "cpu  150 0 100 850 0 0 0 0 0 0\n");
        var s = hw.Read();
        Assert.Equal((47, 51, 50, 12), (s.CpuTempC, s.GpuTempC, s.CpuLoadPct, s.GpuLoadPct));
        Assert.Equal((4200, 1500), (s.CpuClockMhz, s.GpuClockMhz));
        Assert.Equal(40, s.RamLoadPct!.Value, 3);
        Assert.Equal((900, 40), (s.FanRpm[Fan1], s.FanDutyPct[Fan1]));
        Assert.Equal([new(Fan1, "CPU cooler", FanKind.Motherboard, true), new("nct6798/fan2", "Fan #2", FanKind.Motherboard, true),
            new("nct6798/fan3", "Fan #3", FanKind.Motherboard, false)], hw.Fans);
        Assert.True(hw.HasGpu);
    }

    [Fact]
    public void SaysWhichDriverMakesMsiFansReadOnly()
    {
        using var pc = new FakePc();
        using (var ok = new LinuxBackend(pc.Root)) Assert.DoesNotContain(ok.Diagnostics, d => d.Contains("nct6687d"));
        pc.Put("sys/class/hwmon/hwmon1/name", "nct6683"); // fan3 has no control
        using var hw = new LinuxBackend(pc.Root);
        Assert.Contains(hw.Diagnostics, d => d.Contains("nct6687d"));
    }

    [Fact]
    public void SetsAndGivesBack()
    {
        using var pc = new FakePc();
        using var hw = new LinuxBackend(pc.Root);
        hw.SetDuty(Fan1, 100);
        Assert.Equal(("1", "255"), (pc.Get(FakePc.Pwm(1) + "_enable"), pc.Get(FakePc.Pwm(1))));
        pc.Put(FakePc.Pwm(1) + "_enable", "5"); // woke from sleep in automatic
        hw.SetDuty(Fan1, 40);
        Assert.Equal(("1", "102"), (pc.Get(FakePc.Pwm(1) + "_enable"), pc.Get(FakePc.Pwm(1))));
        hw.RestoreDefault(Fan1);
        Assert.Equal("5", pc.Get(FakePc.Pwm(1) + "_enable"));
        Assert.Throws<ArgumentException>(() => hw.SetDuty("nct6798/fan3", 50));
        Assert.Throws<ArgumentException>(() => hw.SetDuty("../../etc/passwd", 50));
        Assert.Throws<ArgumentOutOfRangeException>(() => hw.SetDuty(Fan1, double.NaN));
    }

    [Fact]
    public void AFanThatWasManualGoesToFullSpeedWhenTheAppVanishes()
    {
        using var pc = new FakePc();
        pc.Put(FakePc.Pwm(1) + "_enable", "1");
        using var hw = new LinuxBackend(pc.Root);
        hw.SetDuty(Fan1, 10);
        hw.FailSafe();
        Assert.Equal("255", pc.Get(FakePc.Pwm(1)));
    }

    [Fact]
    public void AKilledHelperPutsFansBackOnItsNextStart()
    {
        using var pc = new FakePc();
        var state = Path.Combine(pc.Root, "state");
        new LinuxBackend(pc.Root, state: state).SetDuty(Fan1, 10); // never disposed: killed
        using var again = new LinuxBackend(pc.Root, state: state);
        Assert.Equal("5", pc.Get(FakePc.Pwm(1) + "_enable"));
        Assert.False(again.Holding);
    }

    [Fact]
    public void AFanThatRefusesIsLeftAutomaticAfterThreeTries()
    {
        using var pc = new FakePc();
        var sent = new List<string>();
        using var hw = new LinuxBackend(pc.Root, remote: l => { sent.Add(l); return l.StartsWith("duty") ? "Operation not permitted" : null; });
        Assert.Throws<IOException>(() => hw.SetDuty(Fan1, 50));
        Assert.Throws<IOException>(() => hw.SetDuty(Fan1, 50));
        hw.SetDuty(Fan1, 50);
        Assert.Equal("auto " + Fan1, sent[^1]);
        Assert.False(hw.Fans[0].Controllable);
        Assert.Contains(hw.Diagnostics, d => d.Contains("Fan #1 refuses"));
    }

    [Fact]
    public void ALostHelperIsNotARefusingFan()
    {
        using var pc = new FakePc();
        using var hw = new LinuxBackend(pc.Root, remote: _ => HelperClient.Lost + ": x");
        for (var i = 0; i < 5; i++) Assert.Throws<IOException>(() => hw.SetDuty(Fan1, 50));
        Assert.True(hw.Fans[0].Controllable);
    }

    [Theory]
    [InlineData("47000", "Normal", "102")]      // no GPU in this PC must not force 100 %
    [InlineData("60000", "Safety 100%", "255")]
    public void TheLoopRunsOnAPcWithoutAGpu(string cpu, string mode, string pwm)
    {
        using var pc = new FakePc();
        pc.Put("sys/class/hwmon/hwmon0/temp1_input", cpu);
        using var hw = new LinuxBackend(pc.Root);
        var clock = new Clock();
        using var loop = new ControlLoop(hw, () => null, () => new Settings(), Path.Combine(pc.Root, "hb"), clock);
        for (var i = 0; i < 8; i++) { loop.TickOnce(); clock.Now += TimeSpan.FromSeconds(1); }
        Assert.Equal(mode, loop.Mode);
        if (mode != "Normal") Assert.Equal(pwm, pc.Get(FakePc.Pwm(1))); else Assert.NotEqual("255", pc.Get(FakePc.Pwm(1)));
    }

    [Fact]
    public void AnAsusLaptopsFansSwitchBetweenFullSpeedAndAutomatic()
    {
        using var pc = new FakePc(asusLaptop: true);
        using var hw = new LinuxBackend(pc.Root);
        Assert.All(hw.Fans, f => Assert.True(f.Controllable && f.OnOff));
        Assert.Equal(["asus/fan1", "asus/fan2"], hw.Fans.Select(f => f.Id));
        Assert.Contains(hw.Diagnostics, d => d.Contains("full speed and automatic"));
        Assert.DoesNotContain(hw.Diagnostics, d => d.Contains("does not let programs"));
        Assert.Null(hw.Read().FanDutyPct["asus/fan1"]);

        hw.SetDuty("asus/fan1", 100);
        Assert.Equal("0", pc.Get(FakePc.Asus + "pwm1_enable"));
        hw.SetDuty("asus/fan1", 99);
        Assert.Equal("2", pc.Get(FakePc.Asus + "pwm1_enable"));
        hw.SetDuty("asus/fan2", 100);
        hw.RestoreDefault("asus/fan2");
        Assert.Equal("2", pc.Get(FakePc.Asus + "pwm2_enable")); // automatic, not the 0 it reported at first
    }

    [Fact]
    public void AnAsusFanLeftAtFullSpeedByAKilledHelperGoesBackToAutomatic()
    {
        using var pc = new FakePc(asusLaptop: true);
        var state = Path.Combine(pc.Root, "state");
        new LinuxBackend(pc.Root, state: state).SetDuty("asus/fan1", 100); // never disposed: killed
        Assert.Equal("0", pc.Get(FakePc.Asus + "pwm1_enable"));
        using var again = new LinuxBackend(pc.Root, state: state);
        Assert.Equal("2", pc.Get(FakePc.Asus + "pwm1_enable"));
        Assert.False(again.Holding);
    }

    [Fact]
    public void AnAsusFanWhoseSwitchFailsIsGivenUpAndTheOtherStaysAutomatic()
    {
        // Seen on a Zenbook 14: pwm2_enable reads 0 but every write fails with an I/O error.
        using var pc = new FakePc(asusLaptop: true);
        using var root = new LinuxBackend(pc.Root);
        var helper = new HelperServer(root, () => null, (_, _, _) => { }, (_, _) => null);
        using var app = new LinuxBackend(pc.Root, remote: helper.Handle);
        var sw = new FileInfo(Path.Combine(pc.Root, FakePc.Asus + "pwm2_enable")) { IsReadOnly = true };
        var clock = new Clock();
        using var loop = new ControlLoop(app, () => null, () => new Settings(), Path.Combine(pc.Root, "hb"), clock);
        for (var i = 0; i < 8; i++) { loop.TickOnce(); clock.Now += TimeSpan.FromSeconds(1); }
        Assert.False(app.Fans.Single(f => f.Id == "asus/fan2").Controllable);
        Assert.Contains(app.Diagnostics, d => d.Contains("gpu_fan refuses"));
        Assert.Equal("Normal", loop.Mode);
        Assert.Equal("2", pc.Get(FakePc.Asus + "pwm1_enable")); // not held at full speed by the failing fan
        root.FailSafe();
        Assert.False(root.Holding); // a switch that never took has nothing to put back
        sw.IsReadOnly = false; // Windows cannot delete the folder otherwise
    }

    [Theory]
    [InlineData("47000", "Normal", "2")]
    [InlineData("60000", "Safety 100%", "0")]
    public void TheLoopRunsAnAsusLaptopsFans(string cpu, string mode, string enable)
    {
        using var pc = new FakePc(asusLaptop: true);
        pc.Put("sys/class/hwmon/hwmon0/temp1_input", cpu);
        using var hw = new LinuxBackend(pc.Root);
        var clock = new Clock();
        using var loop = new ControlLoop(hw, () => null, () => new Settings(), Path.Combine(pc.Root, "hb"), clock);
        for (var i = 0; i < 8; i++) { loop.TickOnce(); clock.Now += TimeSpan.FromSeconds(1); }
        Assert.Equal(mode, loop.Mode);
        Assert.Empty(loop.Warnings);
        Assert.Equal(enable, pc.Get(FakePc.Asus + "pwm1_enable"));
        Assert.Equal(enable, pc.Get(FakePc.Asus + "pwm2_enable"));
    }

    sealed class Clock : TimeProvider { public DateTimeOffset Now = DateTimeOffset.UnixEpoch; public override DateTimeOffset GetUtcNow() => Now; }
}

public class HelperTests
{
    static async Task Until(Func<bool> ok) { for (var i = 0; i < 100 && !ok(); i++) await Task.Delay(50); Assert.True(ok()); }

    static (HelperServer S, string Path, CancellationTokenSource Stop, Task Run) Start(LinuxBackend hw, List<string> gpu, double silence = 10)
    {
        var s = new HelperServer(hw, () => new GpuState(50, 0, 0, 0, 0, 170_000, 170_000, 200_000), (c, m, p) => gpu.Add($"{c}/{m}/{p}"),
            (_, n) => n < 0 ? null : "no") { Silence = TimeSpan.FromSeconds(silence) };
        var path = Path.Combine(Path.GetTempPath(), "pcm" + Guid.NewGuid().ToString("N")[..8]);
        var cts = new CancellationTokenSource();
        var run = Task.Run(() => s.Run(path, null, cts.Token));
        SpinWait.SpinUntil(() => File.Exists(path), 3000);
        return (s, path, cts, run);
    }

    [Fact]
    public async Task AppSetsFansAndACrashGivesThemBack()
    {
        using var pc = new FakePc(); var gpu = new List<string>();
        using var root = new LinuxBackend(pc.Root);
        var h = Start(root, gpu);
        using (var c = new HelperClient(h.Path))
        {
            using var app = new LinuxBackend(pc.Root, remote: c.Send);
            app.SetDuty("nct6798/fan1", 60);
            Assert.Equal("153", pc.Get(FakePc.Pwm(1)));
            Assert.Null(c.Send("gpu 9999 500 212000"));
            Assert.Equal("200/500/212000", gpu[0]); // capped
            Assert.NotNull(c.Send("rm -rf /"));
            Assert.NotNull(c.Send("duty nope 5"));
        } // connection drops without "auto", as in a crash
        await Until(() => pc.Get(FakePc.Pwm(1) + "_enable") == "5" && gpu.Count == 2);
        Assert.Equal("0/0/170000", gpu[1]);
        h.Stop.Cancel(); await h.Run.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task AFrozenAppLosesTheFansAndGetsThemBackWhenItWakes()
    {
        using var pc = new FakePc();
        using var root = new LinuxBackend(pc.Root);
        var h = Start(root, [], silence: 0.5);
        using var c = new HelperClient(h.Path);
        Assert.Null(c.Send("duty nct6798/fan1 20"));
        Assert.Equal("1", pc.Get(FakePc.Pwm(1) + "_enable"));
        await Until(() => pc.Get(FakePc.Pwm(1) + "_enable") == "5");
        Assert.Null(c.Send("duty nct6798/fan1 20"));
        Assert.Equal("1", pc.Get(FakePc.Pwm(1) + "_enable"));
        h.Stop.Cancel(); await h.Run.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("5", pc.Get(FakePc.Pwm(1) + "_enable")); // a stopped helper leaves nothing manual
    }
}

public class BoostTests
{
    [Fact]
    public void FindsProtonAndNativeGamesButNotSteamsTools()
    {
        string[] lib = ["/home/a/.local/share/Steam/steamapps/common"];
        Assert.Equal(lib[0] + "/Hades/x64/Hades.exe", LinuxBoostBackend.GamePath(@"Z:\home\a\.local\share\Steam\steamapps\common\Hades\x64\Hades.exe", lib));
        Assert.Null(LinuxBoostBackend.GamePath("/home/a/.local/share/Steam/steamapps/common/Proton 9.0/proton", lib));
        Assert.Null(LinuxBoostBackend.GamePath("/usr/bin/bash", lib));
        var t = WorkloadDetector.Detect([new ProcInfo(5, 1, "Hades.exe", lib[0] + "/Hades/x64/Hades.exe")], new HashSet<int>(), lib, false);
        Assert.Equal((BoostKind.Game, "Hades"), (t!.Kind, t.Name));
    }

    [Fact]
    public void ReadsProcessesWithBracketsInTheirName()
    {
        using var pc = new FakePc();
        pc.Put("proc/42/stat", "42 (a (b) c) S 7 1 1 0 -1 0 0 0 0 0 0 0 0 0 20 -5 1 0 0 0");
        var p = Assert.Single(new LinuxBoostBackend(_ => null, pc.Root).Processes());
        Assert.Equal((42, 7, "a (b) c"), (p.Pid, p.ParentPid, p.Name));
        Assert.Equal(System.Diagnostics.ProcessPriorityClass.AboveNormal, new LinuxBoostBackend(_ => null, pc.Root).SetPriority(42, System.Diagnostics.ProcessPriorityClass.High));
    }

    [Fact]
    public void AutostartEntryRefusesQuotes()
    {
        Assert.Contains("Exec=\"/opt/pc-monitor/pc-monitor\" --tray", LinuxAutostart.EntryText("/opt/pc-monitor/pc-monitor"));
        Assert.Throws<ArgumentException>(() => LinuxAutostart.EntryText("/x\"; rm"));
    }
}
