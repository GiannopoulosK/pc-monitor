using PcMonitor.Core.Control;
using PcMonitor.Core.Curves;

namespace PcMonitor.Core.Profiles;

public record FanProfileEntry(string FanId, FanCurve Curve, FanSource Source, double StallDutyPct, string Reason);

public record Profile(DateTime CreatedAt, string Model, IReadOnlyList<FanProfileEntry> Fans);
