using PcMonitor.Core.Control;

namespace PcMonitor.Core.Tests;

public class GuardLogicTests
{
    static readonly DateTime Now = new(2026, 12, 17, 12, 0, 0, DateTimeKind.Utc);

    [Fact] public void DeadNotClean_Restores() =>
        Assert.Equal(GuardAction.Restore, GuardLogic.Decide(false, Now, Now, false));

    [Fact] public void DeadClean_Exits() =>
        Assert.Equal(GuardAction.Exit, GuardLogic.Decide(false, Now.AddSeconds(-60), Now, true));

    [Fact] public void AliveFreshHeartbeat_Waits() =>
        Assert.Equal(GuardAction.Wait, GuardLogic.Decide(true, Now.AddSeconds(-2), Now, false));

    [Fact] public void AliveHeartbeatExactly10s_Waits() =>
        Assert.Equal(GuardAction.Wait, GuardLogic.Decide(true, Now.AddSeconds(-10), Now, false));

    [Fact] public void AliveHeartbeatOlderThan10s_Restores() =>
        Assert.Equal(GuardAction.Restore, GuardLogic.Decide(true, Now.AddSeconds(-10).AddTicks(-1), Now, false));

    [Fact] public void AliveNoHeartbeat_Waits() =>
        Assert.Equal(GuardAction.Wait, GuardLogic.Decide(true, null, Now, false));

    [Fact] public void DeadNoHeartbeatNotClean_Restores() =>
        Assert.Equal(GuardAction.Restore, GuardLogic.Decide(false, null, Now, false));

    [Fact] public void Effective_NoReadNoLastGood_UsesStart()
    {
        var (b, g) = GuardLogic.EffectiveHeartbeat(null, null, Now);
        Assert.Equal(Now, b); Assert.Null(g);
    }

    [Fact] public void Effective_TornRead_KeepsLastGood()
    {
        var good = Now.AddSeconds(30);
        var (b, g) = GuardLogic.EffectiveHeartbeat(null, good, Now);
        Assert.Equal(good, b); Assert.Equal(good, g);
    }

    [Fact] public void Effective_StaleFileFromPreviousRun_ClampedToStart()
    {
        var (b, _) = GuardLogic.EffectiveHeartbeat(Now.AddHours(-1), null, Now);
        Assert.Equal(Now, b);
    }

    [Fact] public void Effective_FreshRead_Wins()
    {
        var fresh = Now.AddSeconds(5);
        var (b, g) = GuardLogic.EffectiveHeartbeat(fresh, Now.AddSeconds(3), Now);
        Assert.Equal(fresh, b); Assert.Equal(fresh, g);
    }

    [Fact] public void Effective_SmallerRead_NeverRegresses()
    {
        var good = Now.AddSeconds(30);
        var (b, g) = GuardLogic.EffectiveHeartbeat(Now.AddSeconds(-500), good, Now);
        Assert.Equal(good, b); Assert.Equal(good, g);
    }
}
