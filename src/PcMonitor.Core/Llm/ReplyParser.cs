using System.Text.Json;
using PcMonitor.Core.Curves;
using PcMonitor.Core.Hardware;

namespace PcMonitor.Core.Llm;

public static class ReplyParser
{
    public static JsonElement Schema { get; } = JsonDocument.Parse(
        """{"type":"object","properties":{"curves":{"type":"array","items":{"type":"object","properties":{"fanId":{"type":"string"},"points":{"type":"array","items":{"type":"object","properties":{"tempC":{"type":"number"},"dutyPct":{"type":"number"}},"required":["tempC","dutyPct"]}},"reason":{"type":"string"}},"required":["fanId","points","reason"]}}},"required":["curves"]}""").RootElement.Clone();

    static ParseOutcome Reject(string why) => new(null, new[] { why });

    public static ParseOutcome Parse(string json, IReadOnlyList<FanChannel> fans)
    {
        var raw = new List<(string Id, List<CurvePoint> Pts, string Reason)>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            foreach (var c in doc.RootElement.GetProperty("curves").EnumerateArray())
            {
                var pts = c.GetProperty("points").EnumerateArray()
                    .Select(p => new CurvePoint(p.GetProperty("tempC").GetDouble(), p.GetProperty("dutyPct").GetDouble())).ToList();
                raw.Add((c.GetProperty("fanId").GetString() ?? "", pts,
                    c.TryGetProperty("reason", out var r) ? r.GetString() ?? "" : ""));
            }
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return Reject("Reply is not valid curve JSON: " + e.Message);
        }

        var all = raw.SelectMany(c => c.Pts).ToList();
        if (all.Any(p => p.DutyPct > 100 || p.DutyPct < 0)) return Reject("Rejected: a duty is outside 0–100 %.");
        if (all.Any(p => p.TempC < 20 || p.TempC > 100)) return Reject("Rejected: a temperature is outside 20–100 °C (wrong unit?).");
        if (all.Count > 0 && all.All(p => p.DutyPct <= 1)) return Reject("Rejected: all duties are ≤ 1, looks like a 0–1 scale instead of percent.");

        var errors = new List<string>();
        var ids = fans.Select(f => f.Id).ToHashSet();
        var kept = new List<FanCurveSuggestion>();
        foreach (var (id, pts, reason) in raw)
        {
            if (!ids.Contains(id)) { errors.Add($"Ignored curve for unknown fan id \"{id}\"."); continue; }
            if (pts.Count < 2) { errors.Add($"Ignored curve for \"{id}\": fewer than 2 points."); continue; }
            kept.Add(new FanCurveSuggestion(id, new FanCurve(pts), reason));
        }
        return new ParseOutcome(new AutoConfigReply(kept), errors);
    }
}
