using PcMonitor.Core.Hardware;

namespace PcMonitor.Core.Tests;

public sealed class FakeBackend : IHardwareBackend
{
    public FakeBackend(IReadOnlyList<FanChannel> fans) => Fans = fans;

    public IReadOnlyList<FanChannel> Fans { get; }

    public SensorSnapshot Snapshot { get; set; } = new(
        DateTime.UtcNow, null, null, null, null, null, null,
        new Dictionary<string, double?>(), new Dictionary<string, double?>());

    public List<(string FanId, double Pct)> SetDutyCalls { get; } = new();

    public List<string> RestoreDefaultCalls { get; } = new();

    /// <summary>Optional: RPM as a function of (fanId, current duty); overrides Snapshot.FanRpm.</summary>
    public Func<string, double, double?>? RpmForDuty { get; set; }

    /// <summary>Optional: full control of each Read(), given the 0-based read index.</summary>
    public Func<int, SensorSnapshot>? ReadFn { get; set; }

    public Dictionary<string, double> CurrentDuty { get; } = new();

    private int _reads;

    public SensorSnapshot Read()
    {
        if (ReadFn is not null) return ReadFn(_reads++);
        if (RpmForDuty is null) return Snapshot;
        var rpm = Fans.ToDictionary(f => f.Id, f => RpmForDuty(f.Id, CurrentDuty.GetValueOrDefault(f.Id, 100)));
        return Snapshot with { FanRpm = rpm };
    }

    public void SetDuty(string fanId, double pct)
    {
        SetDutyCalls.Add((fanId, pct));
        CurrentDuty[fanId] = pct;
    }

    public void RestoreDefault(string fanId) => RestoreDefaultCalls.Add(fanId);

    public void Dispose() { }
}
