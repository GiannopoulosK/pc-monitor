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

    public SensorSnapshot Read() => Snapshot;

    public void SetDuty(string fanId, double pct) => SetDutyCalls.Add((fanId, pct));

    public void RestoreDefault(string fanId) => RestoreDefaultCalls.Add(fanId);

    public void Dispose() { }
}
