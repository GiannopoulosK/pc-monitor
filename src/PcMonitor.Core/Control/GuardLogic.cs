namespace PcMonitor.Core.Control;

public enum GuardAction { Wait, Restore, Exit }

public static class GuardLogic
{
    public static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(10);

    // Dead app: clean-exit marker wins, otherwise restore. Alive: restore only if heartbeat is older than 10 s.
    // A null heartbeat while alive means "no baseline yet"; the caller substitutes its own start time.
    public static GuardAction Decide(bool appProcessAlive, DateTime? lastHeartbeatUtc, DateTime nowUtc, bool appExitedCleanly)
    {
        if (!appProcessAlive) return appExitedCleanly ? GuardAction.Exit : GuardAction.Restore;
        return lastHeartbeatUtc is { } hb && nowUtc - hb > StaleAfter ? GuardAction.Restore : GuardAction.Wait;
    }
}
