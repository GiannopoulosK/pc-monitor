using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace PcMonitor.Core.Llm;

public sealed class OllamaClient
{
    readonly HttpClient http;
    readonly string baseUrl, model;
    readonly TimeSpan timeout;

    // The client's own linked CTS enforces the timeout, so HttpClient's default 100 s must not cut in first.
    public OllamaClient(HttpClient http, string baseUrl, string model, TimeSpan? timeout = null)
    {
        this.http = http; this.baseUrl = baseUrl; this.model = model;
        this.timeout = timeout ?? TimeSpan.FromSeconds(120);
        // A shared HttpClient throws if Timeout is set after its first request, so set it once.
        if (http.Timeout != Timeout.InfiniteTimeSpan) http.Timeout = Timeout.InfiniteTimeSpan;
    }

    public Task<string> GenerateAsync(string prompt, JsonElement schema, CancellationToken ct) =>
        GenerateAsync(prompt, schema, PromptBuilder.SystemPrompt, ct);

    /// <summary>True when GET /api/ps lists a loaded model; any failure counts as no.</summary>
    public async Task<bool> IsModelLoadedAsync(CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(2));
            using var doc = JsonDocument.Parse(await http.GetStringAsync($"{baseUrl.TrimEnd('/')}/api/ps", cts.Token));
            return doc.RootElement.TryGetProperty("models", out var m) && m.ValueKind == JsonValueKind.Array && m.GetArrayLength() > 0;
        }
        catch { return false; }
    }

    public async Task<string> GenerateAsync(string prompt, JsonElement schema, string system, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            var body = new { model, system, prompt, stream = false, think = false, format = schema, options = new { temperature = 0.2 } };
            using var resp = await http.PostAsJsonAsync($"{baseUrl.TrimEnd('/')}/api/generate", body, cts.Token);
            if (resp.StatusCode == HttpStatusCode.NotFound)
                throw new OllamaException($"Ollama model {model} not found at {baseUrl} — run `ollama pull {model}`.");
            if (!resp.IsSuccessStatusCode)
                throw new OllamaException($"Ollama at {baseUrl} (model {model}) returned HTTP {(int)resp.StatusCode}.");
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
            return doc.RootElement.GetProperty("response").GetString() ?? "";
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new OllamaException($"Ollama request for model {model} at {baseUrl} timed out after {timeout.TotalSeconds:0.##} s.");
        }
        catch (HttpRequestException e)
        {
            throw new OllamaException($"Ollama not reachable at {baseUrl} (model {model}): {e.Message}", e);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException)
        {
            throw new OllamaException($"Ollama at {baseUrl} (model {model}) sent an unreadable reply.", e);
        }
    }
}
