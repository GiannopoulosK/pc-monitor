using PcMonitor.Core.Curves;

namespace PcMonitor.Core.Llm;

public record FanCurveSuggestion(string FanId, FanCurve Curve, string Reason);

public record AutoConfigReply(IReadOnlyList<FanCurveSuggestion> Curves);

public record ParseOutcome(AutoConfigReply? Reply, IReadOnlyList<string> Errors);

public sealed class OllamaException(string message, Exception? inner = null) : Exception(message, inner);
