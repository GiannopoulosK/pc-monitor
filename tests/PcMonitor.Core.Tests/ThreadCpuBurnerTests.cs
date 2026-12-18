using System.Diagnostics;
using PcMonitor.Core.Calibration;

namespace PcMonitor.Core.Tests;

public class ThreadCpuBurnerTests
{
    [Fact]
    public void Start_then_Stop_terminates_quickly()
    {
        var b = new ThreadCpuBurner();
        var sw = Stopwatch.StartNew();
        b.Start();
        b.Stop();
        Assert.True(sw.ElapsedMilliseconds < 15000); // generous: real burner threads under a parallel suite
    }
}
