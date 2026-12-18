using LibreHardwareMonitor.Hardware;
using PcMonitor.Hardware;

// Needs admin + PawnIO driver. Commands: list | backend-read | backend-set <fanId> <pct> | backend-restore [fanId]
if (args.Length == 0) { Console.WriteLine("usage: HwProbe list | boost-status | boost-test | backend-read | backend-set <fanId> <pct> | backend-restore [fanId]"); return 1; }

if (args[0] == "list")
{
    var c = new Computer { IsCpuEnabled = true, IsGpuEnabled = true, IsMotherboardEnabled = true, IsControllerEnabled = true };
    c.Open();
    void Dump(IHardware h, string indent)
    {
        h.Update();
        Console.WriteLine($"{indent}[{h.HardwareType}] {h.Name} {h.Identifier}");
        foreach (var s in h.Sensors)
            Console.WriteLine($"{indent}  {s.SensorType,-12} {s.Name,-28} {s.Identifier,-40} {s.Value,8:0.##} control={(s.Control != null)}");
        foreach (var sub in h.SubHardware) Dump(sub, indent + "    ");
    }
    foreach (var h in c.Hardware) Dump(h, "");
    c.Close();
    return 0;
}

if (args[0] is "boost-status" or "boost-test")
{
    // Needs admin for boost-test (NVML writes, powercfg). boost-test restores in finally and again via the marker path.
    var bb = new PcMonitor.Hardware.WindowsBoostBackend(Console.WriteLine);
    void Gpu(string tag)
    {
        var g = bb.ReadGpu();
        Console.WriteLine(g is null ? $"{tag}: GPU unavailable"
            : $"{tag}: {g.TempC:0} C, core {g.CoreMhz} MHz (offset {g.CoreOffsetMhz}), mem {g.MemMhz} MHz (offset {g.MemOffsetMhz}), power {g.PowerLimitMw / 1000} W (default {g.DefaultPowerMw / 1000}, max {g.MaxPowerMw / 1000}), plan {bb.GetPowerPlan()}");
    }
    if (args[0] == "boost-status")
    {
        var st = new PcMonitor.Core.Profiles.ProfileStore(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PcMonitor")).LoadSettings();
        var procs = bb.Processes();
        var loaded = new PcMonitor.Core.Llm.OllamaClient(new HttpClient(), st.OllamaUrl, st.Model).IsModelLoadedAsync(CancellationToken.None).GetAwaiter().GetResult();
        var t = PcMonitor.Core.Boost.WorkloadDetector.Detect(procs, bb.GpuComputePids(), bb.SteamCommonFolders(), loaded);
        Console.WriteLine($"processes {procs.Count}, gpu compute pids [{string.Join(",", bb.GpuComputePids())}], steam folders [{string.Join("; ", bb.SteamCommonFolders())}], ollama model loaded {loaded}");
        Console.WriteLine(t is null ? "target: none" : $"target: {t.Kind} {t.Name} pids [{string.Join(",", t.Pids)}]");
        Gpu("gpu");
        return 0;
    }
    var marker = new PcMonitor.Core.Boost.BoostMarker(bb.GetPowerPlan(), bb.ReadGpu()?.CoreOffsetMhz, bb.ReadGpu()?.MemOffsetMhz, bb.ReadGpu()?.PowerLimitMw);
    Gpu("before");
    try
    {
        var g = bb.ReadGpu();
        var plan = PcMonitor.Core.Boost.BoostPlan.Default.Clamp(new PcMonitor.Core.Profiles.Settings(), (g?.DefaultPowerMw ?? 0) / 1000, (g?.MaxPowerMw ?? 0) / 1000);
        bb.SetPowerPlan(PcMonitor.Core.Boost.BoostPlan.HighPerformanceGuid);
        if (g is not null) bb.SetGpu(plan.CoreMhz, plan.MemMhz, plan.PowerW * 1000);
        for (var i = 0; i < 4; i++) { Thread.Sleep(5000); Gpu($"boosted {(i + 1) * 5}s"); }
    }
    finally { marker.Restore(bb, Console.WriteLine); }
    Gpu("after");
    return 0;
}

var b = new LhmBackend(new PcMonitor.Core.Profiles.ProfileStore(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PcMonitor")).LoadSettings().FanNames);
// Ctrl+C / window close must hand fans back (Dispose is idempotent).
Console.CancelKeyPress += (_, e) => { e.Cancel = true; b.Dispose(); Environment.Exit(130); };
AppDomain.CurrentDomain.ProcessExit += (_, _) => b.Dispose();
foreach (var d in b.Diagnostics) Console.WriteLine("DIAG: " + d);
foreach (var f in b.Fans) Console.WriteLine($"FAN {f.Id} \"{f.Name}\" {f.Kind} controllable={f.Controllable}");

switch (args[0])
{
    case "backend-read":
        for (var i = 0; i < 10; i++)
        {
            var s = b.Read();
            Console.WriteLine($"{s.At:HH:mm:ss} cpu={s.CpuTempC} gpu={s.GpuTempC} cpuLoad={s.CpuLoadPct:0} gpuLoad={s.GpuLoadPct:0} clk={s.CpuClockMhz:0}/{s.GpuClockMhz:0}");
            foreach (var f in b.Fans) Console.WriteLine($"   {f.Name,-14} rpm={s.FanRpm.GetValueOrDefault(f.Id)} duty={s.FanDutyPct.GetValueOrDefault(f.Id)}");
            Thread.Sleep(1000);
        }
        return 0;
    case "backend-set" when args.Length == 3:
        b.SetDuty(args[1], double.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture));
        Console.WriteLine("set. Press Enter to restore defaults and exit.");
        Console.ReadLine();
        return 0; // Dispose restores all fans
    case "autostart" when args.Length == 2: // needs admin
        PcMonitor.Core.Autostart.Install(args[1]);
        Console.WriteLine("autostart task installed for " + args[1]);
        return 0;
    case "autoconfig":
    case "autoconfig-from" when args.Length == 2:
    {
        // autoconfig-from <log>: reuse the TEST lines an earlier autoconfig printed, skip the fan tests.
        var known = args[0] == "autoconfig-from"
            ? File.ReadAllLines(args[1]).Where(l => l.StartsWith("TEST ")).Select(l => System.Text.Json.JsonSerializer.Deserialize<PcMonitor.Core.Calibration.FanTestResult>(l[5..])!).ToList()
            : null;
        // Same path as the app's Auto-configure + Apply. Close the app first: one fan writer at a time.
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PcMonitor");
        var store = new PcMonitor.Core.Profiles.ProfileStore(dir, Console.WriteLine);
        var s = store.LoadSettings();
        var cfg = new PcMonitor.Core.Calibration.AutoConfigurator(b, new PcMonitor.Core.Calibration.FanTest(triggerC: s.TriggerC),
            new PcMonitor.Core.Calibration.LoadTest(), new PcMonitor.Core.Calibration.ThreadCpuBurner(),
            new PcMonitor.Core.Llm.OllamaClient(new HttpClient(), s.OllamaUrl, s.Model).GenerateAsync, s);
        var r = cfg.RunAsync(new Progress<string>(m => Console.WriteLine($"{DateTime.Now:HH:mm:ss} {m}")), CancellationToken.None, known).GetAwaiter().GetResult();
        foreach (var t in r.FanTests) Console.WriteLine("TEST " + System.Text.Json.JsonSerializer.Serialize(t));
        foreach (var n in r.Notes) Console.WriteLine("NOTE " + n);
        if (!r.Ok || r.Proposed is null) { Console.WriteLine("FAILED: " + r.Error); return 2; }
        Console.WriteLine("PROFILE " + System.Text.Json.JsonSerializer.Serialize(r.Proposed));
        store.Save(r.Proposed);
        Console.WriteLine("saved " + Path.Combine(dir, "profile.json"));
        return 0;
    }
    case "identify":
    {
        // Spins one /lpc/ fan at a time so you can see which is which. Fans are restored in finally.
        var lpc = b.Fans.Where(f => f.Controllable && f.Id.StartsWith("/lpc/")).ToList();
        try
        {
            foreach (var f in lpc)
            {
                foreach (var o in lpc) b.SetDuty(o.Id, 30);
                b.SetDuty(f.Id, 100);
                Console.WriteLine($"{DateTime.Now:HH:mm:ss} NOW SPINNING: {f.Id} \"{f.Name}\"");
                Console.Out.Flush();
                Thread.Sleep(15000);
            }
            foreach (var o in lpc) b.SetDuty(o.Id, 30);
            Console.WriteLine($"{DateTime.Now:HH:mm:ss} NOW SPINNING: none (all 30%)");
            Console.Out.Flush();
            Thread.Sleep(10000);
        }
        finally { foreach (var f in b.Fans.Where(f => f.Controllable)) b.RestoreDefault(f.Id); }
        Console.WriteLine("restored.");
        return 0;
    }
    case "backend-restore":
        foreach (var f in b.Fans.Where(f => f.Controllable && (args.Length < 2 || f.Id == args[1]))) b.RestoreDefault(f.Id);
        Console.WriteLine("restored.");
        return 0;
    default:
        Console.WriteLine("bad command"); return 1;
}
