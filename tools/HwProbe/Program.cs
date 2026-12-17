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

var b = new LhmBackend();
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
    case "backend-restore":
        foreach (var f in b.Fans.Where(f => f.Controllable && (args.Length < 2 || f.Id == args[1]))) b.RestoreDefault(f.Id);
        Console.WriteLine("restored.");
        return 0;
    default:
        Console.WriteLine("bad command"); return 1;
}
