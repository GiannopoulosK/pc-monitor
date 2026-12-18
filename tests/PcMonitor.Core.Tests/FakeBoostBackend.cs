using System.Diagnostics;
using PcMonitor.Core.Boost;

namespace PcMonitor.Core.Tests;

public sealed class FakeBoostBackend : IBoostBackend
{
    public GpuState? Gpu = new(50, 1800, 7000, 0, 0, 170_000, 170_000, 212_000);
    public string Plan = "381b4222-f694-41f0-9685-ff5bb260df2e";
    public List<string> Calls = [];
    public GpuState? ReadGpu() => Gpu;
    public void SetGpu(int c, int m, int p) { Calls.Add($"gpu {c}/{m}/{p}"); if (Gpu is not null) Gpu = Gpu with { CoreOffsetMhz = c, MemOffsetMhz = m, PowerLimitMw = p }; }
    public string? GetPowerPlan() => Plan;
    public void SetPowerPlan(string guid) { Calls.Add("plan " + guid); Plan = guid; }
    public ProcessPriorityClass? SetPriority(int pid, ProcessPriorityClass c) { Calls.Add($"prio {pid} {c}"); return ProcessPriorityClass.Normal; }
    public IReadOnlyList<ProcInfo> Processes() => [];
    public IReadOnlySet<int> GpuComputePids() => new HashSet<int>();
    public IReadOnlyList<string> SteamCommonFolders() => [];
}
