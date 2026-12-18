using LibreHardwareMonitor.Hardware;
using PcMonitor.Hardware;

// Needs admin + PawnIO driver. Commands: list | backend-read | backend-set <fanId> <pct> | backend-restore [fanId]
if (args.Length == 0) { Console.WriteLine("usage: HwProbe list | backend-read | backend-set <fanId> <pct> | backend-restore [fanId]"); return 1; }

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
    case "autoconfig":
    {
        // Same path as the app's Auto-configure + Apply. Close the app first: one fan writer at a time.
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PcMonitor");
        var store = new PcMonitor.Core.Profiles.ProfileStore(dir, Console.WriteLine);
        var s = store.LoadSettings();
        var cfg = new PcMonitor.Core.Calibration.AutoConfigurator(b, new PcMonitor.Core.Calibration.FanTest(triggerC: s.TriggerC),
            new PcMonitor.Core.Calibration.LoadTest(), new PcMonitor.Core.Calibration.ThreadCpuBurner(),
            new PcMonitor.Core.Llm.OllamaClient(new HttpClient(), s.OllamaUrl, s.Model).GenerateAsync, s);
        var r = cfg.RunAsync(new Progress<string>(m => Console.WriteLine($"{DateTime.Now:HH:mm:ss} {m}")), CancellationToken.None).GetAwaiter().GetResult();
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
