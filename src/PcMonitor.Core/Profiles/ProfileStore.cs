using System.Text.Json;
using System.Text.Json.Serialization;

namespace PcMonitor.Core.Profiles;

public sealed class ProfileStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _folder;

    public ProfileStore(string folder) => _folder = folder;

    private string ProfilePath => Path.Combine(_folder, "profile.json");
    private string SettingsPath => Path.Combine(_folder, "settings.json");

    public Profile? Load() => Read<Profile>(ProfilePath);

    public void Save(Profile p) => Write(ProfilePath, p);

    public Settings LoadSettings()
    {
        var s = Read<Settings>(SettingsPath) ?? new Settings();
        double trigger = Math.Clamp(s.TriggerC, 40, 95);
        return s with { TriggerC = trigger, ReleaseC = Math.Clamp(s.ReleaseC, trigger - 10, trigger - 1) };
    }

    public void SaveSettings(Settings s) => Write(SettingsPath, s);

    private static T? Read<T>(string path) where T : class
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json) : null; }
        catch (Exception e) when (e is JsonException or IOException or ArgumentException or NotSupportedException) { return null; }
    }

    private void Write<T>(string path, T value)
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(path, JsonSerializer.Serialize(value, Json));
    }
}
