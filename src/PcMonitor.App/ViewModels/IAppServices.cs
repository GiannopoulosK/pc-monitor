using PcMonitor.Core.Calibration;
using PcMonitor.Core.Hardware;
using PcMonitor.Core.Profiles;

namespace PcMonitor.App.ViewModels;

/// <summary>Everything the view models need from the running app; faked in tests and snapshots.</summary>
public interface IAppServices
{
    Settings Settings { get; }
    /// <summary>Whether the backend in use is the dry-run wrapper; fixed for the process lifetime.</summary>
    bool RunningDryRun { get; }
    /// <summary>The active profile with settings source overrides applied.</summary>
    Profile? Profile { get; }
    /// <summary>The control loop's current mode: "Normal", "Idle" or "Safety 100%".</summary>
    string ControlMode { get; }
    /// <summary>The dashboard's Silent / Standard / Full choice; the loop may return it to Standard by itself.</summary>
    PcMonitor.Core.Control.FanMode FanMode { get; set; }
    /// <summary>Per-fan modes from the dashboard I / II / III buttons; the control loop clears them by itself.</summary>
    IDictionary<string, PcMonitor.Core.Control.FanMode> FanOverrides { get; }
    /// <summary>E.g. "Boost · Cyberpunk 2077 · GPU +100/+500 MHz, 212 W"; empty when no boost is active.</summary>
    string BoostText { get; }
    IReadOnlyList<FanChannel> Fans { get; }
    IReadOnlyList<string> Diagnostics { get; }
    void SaveSettings(Settings s);
    void ApplyProfile(Profile p);
    Task<AutoConfigResult> RunAutoConfigAsync(IProgress<string> progress, CancellationToken ct);
    /// <summary>May throw when schtasks cannot be queried.</summary>
    bool IsAutostartInstalled();
    void SetAutostart(bool on);
    /// <summary>Manual spin test: this fan at 100% (other motherboard fans at 30%) for a few seconds. Returns the outcome text; never throws for a safety stop.</summary>
    Task<string> TestFanAsync(string fanId, CancellationToken ct);
}
