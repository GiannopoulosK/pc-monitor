namespace PcMonitor.App.Tests;

public class TrayIconTests
{
    [Fact]
    public void MakeIcon_is_32x32()
    {
        System.Drawing.Icon? icon = null;
        var t = new Thread(() => icon = TrayIcon.MakeIcon());
        t.SetApartmentState(ApartmentState.STA);
        t.Start(); t.Join();
        Assert.NotNull(icon);
        Assert.Equal(32, icon!.Width);
        Assert.Equal(32, icon.Height);
    }
}
