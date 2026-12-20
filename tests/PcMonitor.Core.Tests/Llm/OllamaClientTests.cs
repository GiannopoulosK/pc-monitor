using System.Net;
using System.Text.Json;
using PcMonitor.Core.Llm;

namespace PcMonitor.Core.Tests.Llm;

public class OllamaClientTests
{
    sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> f) : HttpMessageHandler
    {
        public string? Body;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            if (r.Content != null) Body = await r.Content.ReadAsStringAsync(ct);
            return await f(r, ct);
        }
    }

    static OllamaClient Client(Handler h) => new(new HttpClient(h), "http://localhost:11434", "gemma4:12b");

    [Fact]
    public async Task SharedHttpClientCanBackManyClients()
    {
        var http = new HttpClient(new Handler((r, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new StringContent("""{"response":"x","models":[]}""") })));
        await new OllamaClient(http, "http://localhost:11434", "m").GenerateAsync("p", ReplyParser.Schema, default);
        Assert.Equal("x", await new OllamaClient(http, "http://localhost:11434", "m").GenerateAsync("p", ReplyParser.Schema, default));
    }

    [Fact]
    public async Task PostsRequestAndReadsResponseField()
    {
        var h = new Handler((r, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new StringContent("""{"response":"hello"}""") }));
        var text = await Client(h).GenerateAsync("p", ReplyParser.Schema, default);
        Assert.Equal("hello", text);
        using var doc = JsonDocument.Parse(h.Body!);
        Assert.Equal("gemma4:12b", doc.RootElement.GetProperty("model").GetString());
        Assert.False(doc.RootElement.GetProperty("stream").GetBoolean());
        Assert.False(doc.RootElement.GetProperty("think").GetBoolean()); // thinking models (gemma4) leave "response" empty with a schema
        Assert.Equal("object", doc.RootElement.GetProperty("format").GetProperty("type").GetString());
    }

    [Fact]
    public async Task Http404MentionsModelAndPull()
    {
        var h = new Handler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)));
        var ex = await Assert.ThrowsAsync<OllamaException>(() => Client(h).GenerateAsync("p", ReplyParser.Schema, default));
        Assert.Contains("gemma4:12b", ex.Message);
        Assert.Contains("ollama pull gemma4:12b", ex.Message);
    }

    [Fact]
    public async Task AsksLlamaCppWhenTheServerHasNoOllamaAddress()
    {
        var h = new Handler((r, _) => Task.FromResult(r.RequestUri!.AbsolutePath == "/v1/chat/completions"
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"choices":[{"message":{"content":"hello"}}]}""") }
            : new HttpResponseMessage(HttpStatusCode.NotFound)));
        Assert.Equal("hello", await Client(h).GenerateAsync("p", ReplyParser.Schema, "sys", default));
        using var doc = JsonDocument.Parse(h.Body!);
        var root = doc.RootElement;
        Assert.Equal(["sys", "p"], root.GetProperty("messages").EnumerateArray().Select(m => m.GetProperty("content").GetString()));
        Assert.Equal("object", root.GetProperty("response_format").GetProperty("schema").GetProperty("type").GetString());
        Assert.False(root.GetProperty("chat_template_kwargs").GetProperty("enable_thinking").GetBoolean());
    }

    [Theory]
    [InlineData("""{"choices":[]}""")]
    [InlineData("""{"choices":[{"message":{"content":null}}]}""")]
    public async Task AnEmptyLlamaCppReplyIsAReadableError(string reply)
    {
        var h = new Handler((r, _) => Task.FromResult(r.RequestUri!.AbsolutePath.StartsWith("/v1/")
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(reply) }
            : new HttpResponseMessage(HttpStatusCode.NotFound)));
        await Assert.ThrowsAsync<OllamaException>(() => Client(h).GenerateAsync("p", ReplyParser.Schema, default));
    }

    [Fact]
    public async Task ConnectionRefusedMentionsUrl()
    {
        var h = new Handler((_, _) => throw new HttpRequestException("refused"));
        var ex = await Assert.ThrowsAsync<OllamaException>(() => Client(h).GenerateAsync("p", ReplyParser.Schema, default));
        Assert.Contains("Ollama not reachable at http://localhost:11434", ex.Message);
    }

    [Fact]
    public void DisablesHttpClientOwnTimeout()
    {
        var http = new HttpClient();
        _ = new OllamaClient(http, "http://localhost:11434", "m");
        Assert.Equal(Timeout.InfiniteTimeSpan, http.Timeout);
    }

    [Fact]
    public async Task ConfiguredTimeoutFires()
    {
        var h = new Handler(async (_, ct) => { await Task.Delay(Timeout.Infinite, ct); return new HttpResponseMessage(); });
        var c = new OllamaClient(new HttpClient(h), "http://localhost:11434", "m", TimeSpan.FromMilliseconds(50));
        var ex = await Assert.ThrowsAsync<OllamaException>(() => c.GenerateAsync("p", ReplyParser.Schema, default));
        Assert.Contains("timed out after 0.05 s", ex.Message);
    }

    [Fact]
    public async Task TimeoutMentionsModel()
    {
        var h = new Handler((_, ct) => throw new TaskCanceledException("t"));
        var ex = await Assert.ThrowsAsync<OllamaException>(() => Client(h).GenerateAsync("p", ReplyParser.Schema, default));
        Assert.Contains("timed out after 120 s", ex.Message);
        Assert.Contains("gemma4:12b", ex.Message);
    }

    [Fact]
    public async Task CallerCancellationPropagates()
    {
        var cts = new CancellationTokenSource(); cts.Cancel();
        var h = new Handler((_, ct) => { ct.ThrowIfCancellationRequested(); return Task.FromResult(new HttpResponseMessage()); });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Client(h).GenerateAsync("p", ReplyParser.Schema, cts.Token));
    }
}
