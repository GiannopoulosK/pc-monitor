using PcMonitor.Core;

namespace PcMonitor.Core.Tests;

// Only the pure arg builders are tested. Install/Uninstall/IsInstalled change the system and are never called here.
public class AutostartTests
{
    [Fact]
    public void TaskXml_has_no_run_limit_and_escapes_the_path()
    {
        var doc = System.Xml.Linq.XDocument.Parse(Autostart.TaskXml(@"C:\A & B\PcMonitor.exe"));
        System.Xml.Linq.XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        Assert.Equal("PT0S", doc.Descendants(ns + "ExecutionTimeLimit").Single().Value);
        Assert.Equal("HighestAvailable", doc.Descendants(ns + "RunLevel").Single().Value);
        Assert.Equal(@"C:\A & B\PcMonitor.exe", doc.Descendants(ns + "Command").Single().Value);
        Assert.Equal("--tray", doc.Descendants(ns + "Arguments").Single().Value);
    }

    [Fact]
    public void TaskXml_rejects_path_containing_quote()
    {
        Assert.Throws<ArgumentException>(() => Autostart.TaskXml(@"C:\bad""path\PcMonitor.App.exe"));
    }

    [Fact]
    public void CreateArgs_points_at_the_xml()
    {
        Assert.Equal(@"/Create /TN ""PcMonitor"" /XML ""C:\t\x.xml"" /F", Autostart.CreateArgs(@"C:\t\x.xml"));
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
