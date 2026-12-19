namespace PcMonitor.Core.Boost;

public static class WorkloadDetector
{
    private static readonly string[] Inference =
        ["ollama", "ollama_llama_server", "llama-server", "llama-cli", "koboldcpp", "lm studio", "vllm"];
    private static readonly string[] Terminals = ["claude", "antigravity"];

    static string Stem(string name) => name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;

    /// <summary>Games win over LLMs. Null when nothing qualifies.</summary>
    public static BoostTarget? Detect(IReadOnlyList<ProcInfo> procs, IReadOnlySet<int> gpuPids,
        IReadOnlyList<string> steamCommon, bool ollamaLoaded)
    {
        var games = new Dictionary<string, List<ProcInfo>>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in procs)
        {
            if (p.Path is null) continue;
            foreach (var root in steamCommon)
            {
                var prefix = root.TrimEnd('\\', '/') + (root.StartsWith('/') ? "/" : "\\"); // Linux or Windows folder
                if (!p.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                var folder = p.Path[prefix.Length..].Split('\\', '/')[0];
                if (folder.Length == 0 || p.Path.Length == prefix.Length + folder.Length) continue; // a file directly in common
                if (!games.TryGetValue(folder, out var l)) games[folder] = l = [];
                l.Add(p);
                break;
            }
        }
        if (games.Count > 0)
        {
            var best = games.OrderByDescending(g => g.Value.Any(p => gpuPids.Contains(p.Pid))).First();
            return new BoostTarget(BoostKind.Game, best.Key, best.Value.Select(p => p.Pid).ToList());
        }

        var infer = procs.Where(p => Inference.Contains(Stem(p.Name), StringComparer.OrdinalIgnoreCase)).ToList();
        var active = infer.Where(p => gpuPids.Contains(p.Pid)).ToList();
        if (active.Count > 0 || ollamaLoaded)
        {
            var use = active.Count > 0 ? active : infer.Where(p => Stem(p.Name).StartsWith("ollama", StringComparison.OrdinalIgnoreCase)).ToList();
            return new BoostTarget(BoostKind.Llm, Stem((active.Count > 0 ? active[0] : null)?.Name ?? "Ollama"), use.Select(p => p.Pid).ToList());
        }

        var byPid = procs.GroupBy(p => p.Pid).ToDictionary(g => g.Key, g => g.First());
        foreach (var pid in gpuPids)
        {
            if (!byPid.TryGetValue(pid, out var p)) continue;
            var cur = p;
            for (var depth = 0; depth < 20 && byPid.TryGetValue(cur.ParentPid, out var parent) && parent.Pid != cur.Pid; depth++, cur = parent)
                if (Terminals.Any(t => Stem(parent.Name).Contains(t, StringComparison.OrdinalIgnoreCase)))
                    return new BoostTarget(BoostKind.Llm, Stem(p.Name), [p.Pid]);
        }
        return null;
    }
}
