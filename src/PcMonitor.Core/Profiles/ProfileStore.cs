using System.Text.Json;
using System.Text.Json.Serialization;
using PcMonitor.Core.Curves;

namespace PcMonitor.Core.Profiles;

public sealed class ProfileStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _folder;

    private readonly Action<string>? _log;

    public ProfileStore(string folder, Action<string>? log = null) => (_folder, _log) = (folder, log);

    private string ProfilePath => Path.Combine(_folder, "profile.json");
    private string SettingsPath => Path.Combine(_folder, "settings.json");

    /// <summary>With triggerC, every curve is re-validated (stall floor, rising, 100% by triggerC) before use.</summary>
    public Profile? Load(double? triggerC = null)
    {
        var p = Read<Profile>(ProfilePath);
        if (p is null || triggerC is not { } t) return p;
        try
        {
            return p with { Fans = p.Fans.Select(e => e with { Curve = CurveValidator.Fix(e.Curve, new FanLimits(e.StallDutyPct, t)).Curve }).ToList() };
        }
        catch (Exception e) { _log?.Invoke("Profile failed validation, ignoring it: " + e.Message); return null; }
    }

    public void Save(Profile p) => Write(ProfilePath, p);

    public Settings LoadSettings()
    {
        var s = Read<Settings>(SettingsPath) ?? new Settings();
        double trigger = Math.Clamp(s.TriggerC, 40, 95);
        return s with { TriggerC = trigger, ReleaseC = Math.Clamp(s.ReleaseC, trigger - 10, trigger - 1) };
    }

    public void SaveSettings(Settings s) => Write(SettingsPath, s);

    private T? Read<T>(string path) where T : class
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json) : null; }
        catch (Exception e) { _log?.Invoke($"Could not read {Path.GetFileName(path)}: {e.Message}"); return null; }
    }

    private void Write<T>(string path, T value)
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(path, JsonSerializer.Serialize(value, Json));
    }
}
