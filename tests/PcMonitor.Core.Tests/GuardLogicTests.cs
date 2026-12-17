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
}
