using PcMonitor.Core.Control;

namespace PcMonitor.Core.Profiles;

public record Settings(double TriggerC = 60, double ReleaseC = 57, string OllamaUrl = "http://localhost:11434",
    string Model = "gemma4:12b", bool DryRun = true, IReadOnlyDictionary<string, FanSource>? SourceOverrides = null,
    IReadOnlyDictionary<string, string>? FanNames = null,
    bool QuietIdle = true, double IdleLoadPct = 40, double IdleTempC = 45, double IdleExitTempC = 48, int IdleHoldSeconds = 60,
    bool Boost = true, bool BoostGpuOverclock = true, double BoostGpuTempLimitC = 75, int BoostMaxCoreMhz = 100, int BoostMaxMemMhz = 500,
    IReadOnlyList<string>? FanOrder = null, bool UseLlm = true, bool BoostCpu = true,
    IReadOnlyList<string>? HiddenFans = null, // only hidden on the dashboard; still controlled
    bool? Christmas = null); // null: on in December only
