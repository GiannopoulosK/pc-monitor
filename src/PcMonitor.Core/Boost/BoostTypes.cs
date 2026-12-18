using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using PcMonitor.Core.Profiles;

namespace PcMonitor.Core.Boost;

public record ProcInfo(int Pid, int ParentPid, string Name, string? Path);

public enum BoostKind { Game, Llm }

public record BoostTarget(BoostKind Kind, string Name, IReadOnlyList<int> Pids);

/// <summary>NVML readings; offsets are 0 when the card does not report them. Powers are milliwatts.</summary>
public record GpuState(double TempC, int CoreMhz, int MemMhz, int CoreOffsetMhz, int MemOffsetMhz,
    int PowerLimitMw, int DefaultPowerMw, int MaxPowerMw);

public interface IBoostBackend
{
    /// <summary>Null when NVML is unavailable (logged once by the backend); boost then does plan + priority only.</summary>
    GpuState? ReadGpu();
    void SetGpu(int coreOffsetMhz, int memOffsetMhz, int powerLimitMw);
    string? GetPowerPlan();
    /// <summary>Throws when the plan does not exist (many laptops only have Balanced).</summary>
    void SetPowerPlan(string guid);
    /// <summary>The Windows "Power mode" (overlay) on top of the plan; null when unavailable.</summary>
    string? GetPowerMode();
    void SetPowerMode(string guid);
    /// <summary>Returns the previous class, or null when the process is gone or refuses.</summary>
    ProcessPriorityClass? SetPriority(int pid, ProcessPriorityClass cls);
    IReadOnlyList<ProcInfo> Processes();
    IReadOnlySet<int> GpuComputePids();
    /// <summary>Every existing <c>&lt;steam library&gt;\steamapps\common</c> folder.</summary>
    IReadOnlyList<string> SteamCommonFolders();
}

/// <summary>Power ≤ 0 means "use the card's maximum".</summary>
public record BoostPlan(bool HighPlan, ProcessPriorityClass Priority, int PowerW, int CoreMhz, int MemMhz)
{
    public const string HighPerformanceGuid = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
    /// <summary>Power mode "Best performance", the laptop fallback when there is no High performance plan.</summary>
    public const string BestPerformanceModeGuid = "ded574b5-45a0-4f42-8737-46345c09c238";
    public static readonly BoostPlan Default = new(true, ProcessPriorityClass.AboveNormal, 0, int.MaxValue, int.MaxValue);

    /// <summary>Offsets limited to the settings maxima, power to [default, max] of the card (0/0 when unknown).</summary>
    public BoostPlan Clamp(Settings s, int defaultW, int maxW) => this with
    {
        Priority = Priority == ProcessPriorityClass.High ? ProcessPriorityClass.High : ProcessPriorityClass.AboveNormal,
        CoreMhz = Math.Clamp(CoreMhz, 0, Math.Max(0, s.BoostMaxCoreMhz)),
        MemMhz = Math.Clamp(MemMhz, 0, Math.Max(0, s.BoostMaxMemMhz)),
        PowerW = maxW <= 0 ? 0 : Math.Clamp(PowerW <= 0 ? maxW : PowerW, Math.Min(defaultW, maxW), maxW),
    };
}

/// <summary>The originals, written before the first change so any later exit path can put them back.</summary>
public record BoostMarker(string? PowerPlan, int? CoreOffsetMhz, int? MemOffsetMhz, int? PowerLimitMw, string? PowerMode = null)
{
    public const string FileName = "boost-active.json";
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static string PathIn(string folder) => System.IO.Path.Combine(folder, FileName);

    public void Save(string path) { Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!); File.WriteAllText(path, JsonSerializer.Serialize(this, Json)); }

    public static BoostMarker? Load(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<BoostMarker>(File.ReadAllText(path), Json) : null; }
        catch { return null; }
    }

    /// <summary>Each part is best effort and independent; returns false if any part failed.</summary>
    public bool Restore(IBoostBackend hw, Action<string>? log)
    {
        var ok = true;
        try { if (PowerPlan is { } g && !string.Equals(hw.GetPowerPlan(), g, StringComparison.OrdinalIgnoreCase)) hw.SetPowerPlan(g); }
        catch (Exception e) { ok = false; log?.Invoke("Boost restore: power plan failed: " + e.Message); }
        try { if (PowerMode is { } m0 && !string.Equals(hw.GetPowerMode(), m0, StringComparison.OrdinalIgnoreCase)) hw.SetPowerMode(m0); }
        catch (Exception e) { ok = false; log?.Invoke("Boost restore: power mode failed: " + e.Message); }
        try { if (CoreOffsetMhz is { } c && MemOffsetMhz is { } m && PowerLimitMw is { } p) hw.SetGpu(c, m, p); }
        catch (Exception e) { ok = false; log?.Invoke("Boost restore: GPU failed: " + e.Message); }
        return ok;
    }
}

/// <summary>Per-game plans from the language model, cached in boost-profiles.json.</summary>
public sealed class BoostProfiles(string folder)
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    private string Path => System.IO.Path.Combine(folder, "boost-profiles.json");
    private Dictionary<string, BoostPlan> Read()
    {
        try { return File.Exists(Path) ? JsonSerializer.Deserialize<Dictionary<string, BoostPlan>>(File.ReadAllText(Path), Json) ?? new() : new(); }
        catch { return new(); }
    }
    public BoostPlan? Get(string game) => Read().GetValueOrDefault(game);
    public void Put(string game, BoostPlan plan)
    {
        var d = Read(); d[game] = plan;
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path, JsonSerializer.Serialize(d, Json));
    }
}
