using PcMonitor.Core;

namespace PcMonitor.Core.Tests;

// Only the pure arg builders are tested. Install/Uninstall/IsInstalled change the system and are never called here.
public class AutostartTests
{
    [Fact]
    public void CreateArgs_quotes_exe_path_with_spaces_inside_TR()
    {
        var args = Autostart.CreateArgs(@"C:\Program Files\PcMonitor\PcMonitor.App.exe");
        Assert.Equal(
            @"/Create /TN ""PcMonitor"" /TR ""\""C:\Program Files\PcMonitor\PcMonitor.App.exe\"" --tray"" /SC ONLOGON /RL HIGHEST /F",
            args);
    }

    [Fact]
    public void CreateArgs_rejects_path_containing_quote()
    {
        Assert.Throws<ArgumentException>(() => Autostart.CreateArgs(@"C:\bad""path\PcMonitor.App.exe"));
    }

    [Fact]
    public void DeleteArgs_matches_task_name()
    {
        Assert.Equal(@"/Delete /TN ""PcMonitor"" /F", Autostart.DeleteArgs());
    }

    [Fact]
    public void QueryArgs_matches_task_name()
    {
        Assert.Equal(@"/Query /TN ""PcMonitor""", Autostart.QueryArgs());
    }
}
