namespace PcMonitor.Linux.Hw;

/// <summary>A file in ~/.config/autostart; every Linux desktop starts those at login.</summary>
public static class LinuxAutostart
{
    private static string Entry => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "autostart", "pc-monitor.desktop");

    public static bool IsInstalled() => File.Exists(Entry);

    public static void Install(string exe)
    {
        var text = EntryText(exe);
        Directory.CreateDirectory(Path.GetDirectoryName(Entry)!);
        File.WriteAllText(Entry, text);
    }

    public static void Uninstall() => File.Delete(Entry);

    internal static string EntryText(string exe)
    {
        if (exe.Any(c => c is '"' or '`' or '$' or '\\' || char.IsControl(c)))
            throw new ArgumentException("The program's folder name has characters that autostart cannot hold.", nameof(exe));
        return $"[Desktop Entry]\nType=Application\nName=PC Monitor\nExec=\"{exe.Replace("%", "%%")}\" --tray\nX-GNOME-Autostart-enabled=true\n";
    }
}
