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

    // Baseline for Decide. A failed/torn read keeps the last good value; a heartbeat older than the guard's own
    // start (left over from a previous run) is clamped to the start time.
    public static (DateTime Baseline, DateTime? LastGood) EffectiveHeartbeat(DateTime? read, DateTime? lastGood, DateTime started)
    {
        // Never regress: a truncated read of the tick string parses to a much smaller number.
        var good = read is { } r && (lastGood is null || r >= lastGood) ? r : lastGood;
        var baseline = good is { } g && g > started ? g : started;
        return (baseline, good);
    }
}
