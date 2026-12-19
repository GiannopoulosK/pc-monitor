using System.Diagnostics;
using PcMonitor.Core.Boost;

namespace PcMonitor.Hardware;

/// <summary>Reads pass through; every write is logged instead of done.</summary>
public sealed class DryRunBoostBackend(IBoostBackend inner, Action<string> log) : IBoostBackend
{
    public GpuState? ReadGpu() => inner.ReadGpu();
    public void SetGpu(int c, int m, int p) => log($"[dry-run] SetGpu core +{c} mem +{m} power {p / 1000} W");
    public string? GetPowerPlan() => inner.GetPowerPlan();
    public void SetPowerPlan(string guid) => log("[dry-run] SetPowerPlan " + guid);
    public string? GetPowerMode() => inner.GetPowerMode();
    public void SetPowerMode(string guid) => log("[dry-run] SetPowerMode " + guid);
    public ProcessPriorityClass? SetPriority(int pid, ProcessPriorityClass cls) { log($"[dry-run] SetPriority {pid} {cls}"); return ProcessPriorityClass.Normal; }
    public IReadOnlyList<ProcInfo> Processes() => inner.Processes();
    public IReadOnlySet<int> GpuComputePids() => inner.GpuComputePids();
    public IReadOnlyList<string> SteamCommonFolders() => inner.SteamCommonFolders();
}
