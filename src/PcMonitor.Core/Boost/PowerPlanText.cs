using System.Text.RegularExpressions;

namespace PcMonitor.Core.Boost;

public static partial class PowerPlanText
{
    [GeneratedRegex(@"[0-9a-fA-F]{8}-(?:[0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}")]
    private static partial Regex Guid();

    /// <summary>The GUID in `powercfg /getactivescheme` output, or null.</summary>
    public static string? Parse(string output) => Guid().Match(output) is { Success: true } m ? m.Value.ToLowerInvariant() : null;
}
