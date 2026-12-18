using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using PcMonitor.Core.Profiles;

namespace PcMonitor.Core.Boost;

/// <summary>Asks the language model for a per-game plan; any bad reply gives the fallback.</summary>
public static class BoostPlanAi
{
    public const string System =
        "You tune a modest GPU boost for one specific Windows PC. Stay inside the limits given. Answer only with the requested JSON.";

    public static JsonElement Schema { get; } = JsonDocument.Parse(
        """{"type":"object","properties":{"coreOffsetMhz":{"type":"number"},"memOffsetMhz":{"type":"number"},"powerPct":{"type":"number"},"priority":{"type":"string"},"reason":{"type":"string"}},"required":["coreOffsetMhz","memOffsetMhz","powerPct","priority","reason"]}""").RootElement.Clone();

    public static string Prompt(string game, string hardware, Settings s) =>
        string.Create(CultureInfo.InvariantCulture,
            $"Game: {game}\nThis PC: {hardware}\nLimits: core clock offset 0 to {s.BoostMaxCoreMhz} MHz, memory clock offset 0 to {s.BoostMaxMemMhz} MHz, power 0 to 100 percent of the card's maximum power limit, priority AboveNormal or High.\nPick a boost plan for this game. Reply as JSON: coreOffsetMhz, memOffsetMhz, powerPct, priority, reason.");

    public static BoostPlan Parse(string json, BoostPlan fallback, Settings s, int defaultW, int maxW)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            var pct = r.GetProperty("powerPct").GetDouble();
            var pri = r.TryGetProperty("priority", out var p) ? p.GetString() : null;
            var plan = new BoostPlan(true,
                string.Equals(pri, "High", StringComparison.OrdinalIgnoreCase) ? ProcessPriorityClass.High : ProcessPriorityClass.AboveNormal,
                (int)Math.Round(maxW * Math.Clamp(pct, 0, 100) / 100.0),
                (int)Math.Round(r.GetProperty("coreOffsetMhz").GetDouble()), (int)Math.Round(r.GetProperty("memOffsetMhz").GetDouble()));
            return plan.Clamp(s, defaultW, maxW);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or OverflowException)
        {
            return fallback;
        }
    }
}
