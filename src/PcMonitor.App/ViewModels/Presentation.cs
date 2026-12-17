using System.Globalization;
using PcMonitor.Core.Control;

namespace PcMonitor.App.ViewModels;

/// <summary>Pure display formatting. Figures always carry their unit; a missing value is an em dash.</summary>
public static class Fmt
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    public const string Dash = "\u2014";

    private static bool Ok(double? v) => v.HasValue && double.IsFinite(v.Value);

    public static string Temp(double? c) => Ok(c) ? $"{c!.Value.ToString("0", Inv)} \u00b0C" : Dash;
    public static string Pct(double? p) => Ok(p) ? $"{p!.Value.ToString("0", Inv)}%" : Dash;
    public static string Rpm(double? r) => Ok(r) ? $"{r!.Value.ToString("0", Inv)} rpm" : Dash;
    public static string Clock(double? mhz) =>
        !Ok(mhz) ? Dash : mhz!.Value >= 1000 ? $"{(mhz.Value / 1000).ToString("0.00", Inv)} GHz" : $"{mhz.Value.ToString("0", Inv)} MHz";

    public static string Source(FanSource s) => s switch
    {
        FanSource.Cpu => "CPU temperature",
        FanSource.Gpu => "GPU temperature",
        _ => "Hotter of CPU and GPU",
    };
}

/// <summary>Rolling temperature history; keeps only the last five minutes.</summary>
public sealed class ChartWindow
{
    public static readonly TimeSpan Span = TimeSpan.FromMinutes(5);
    private readonly List<(DateTime At, double Cpu, double Gpu)> _pts = new();

    public int Count => _pts.Count;

    public void Add(DateTime at, double? cpu, double? gpu)
    {
        _pts.Add((at, cpu ?? double.NaN, gpu ?? double.NaN));
        _pts.RemoveAll(p => at - p.At > Span);
    }

    /// <summary>X is minutes before <paramref name="now"/> (negative or zero); gaps stay NaN.</summary>
    public (double[] X, double[] Cpu, double[] Gpu) Series(DateTime now) =>
        (_pts.Select(p => (p.At - now).TotalMinutes).ToArray(),
         _pts.Select(p => p.Cpu).ToArray(), _pts.Select(p => p.Gpu).ToArray());
}

public static class StatusPill
{
    public const string Override = "Safety override: fans 100%", DryRun = "Dry run", Active = "Control active", MonitorOnly = "Monitor only";

    public static string Choose(bool overrideActive, bool dryRun, bool hasProfileFans) =>
        overrideActive ? Override : dryRun ? DryRun : hasProfileFans ? Active : MonitorOnly;
}
