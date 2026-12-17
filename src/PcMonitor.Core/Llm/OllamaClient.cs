using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace PcMonitor.Core.Llm;

public sealed class OllamaClient(HttpClient http, string baseUrl, string model)
{
    public async Task<string> GenerateAsync(string prompt, JsonElement schema, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(120));
        try
        {
            var body = new { model, prompt, stream = false, format = schema, options = new { temperature = 0.2 } };
            using var resp = await http.PostAsJsonAsync($"{baseUrl.TrimEnd('/')}/api/generate", body, timeout.Token);
            if (resp.StatusCode == HttpStatusCode.NotFound)
                throw new OllamaException($"Ollama model {model} not found at {baseUrl} — run `ollama pull {model}`.");
            if (!resp.IsSuccessStatusCode)
                throw new OllamaException($"Ollama at {baseUrl} (model {model}) returned HTTP {(int)resp.StatusCode}.");
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(timeout.Token));
            return doc.RootElement.GetProperty("response").GetString() ?? "";
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new OllamaException($"Ollama request for model {model} at {baseUrl} timed out after 120 s.");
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
