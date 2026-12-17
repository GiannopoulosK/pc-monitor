using PcMonitor.Core.Hardware;

namespace PcMonitor.Core.Calibration;

public record RpmStep(double DutyPct, double Rpm);

public record FanTestResult(string FanId, double StallDutyPct, double MaxRpm, bool FixedSpeed, IReadOnlyList<RpmStep> Steps);

public record LoadTestResult(TimeSpan Duration, bool Aborted, string? AbortReason, IReadOnlyList<SensorSnapshot> Samples);
