using System.Net;
using System.Text;
using System.Text.Json;
using IncidentCopilot.Core.Analysis;
using IncidentCopilot.Infrastructure.Ai;
using Microsoft.Extensions.AI;
using Xunit;

namespace IncidentCopilot.UnitTests;

public class OllamaTransportUnitTests
{
    private sealed class SequenceHttpMessageHandler(Func<HttpRequestMessage, int, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        private int _calls;
        public List<string> CapturedBodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            CapturedBodies.Add(body);
            var callNumber = Interlocked.Increment(ref _calls);
            return await handler(request, callNumber);
        }
    }

    private sealed class FaultingChatClient(Func<int, Task<ChatResponse>> handler) : IChatClient
    {
        private int _calls;
        public int Calls => _calls;
        public ChatClientMetadata Metadata { get; } = new("faulting-fake");

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
            => handler(Interlocked.Increment(ref _calls));

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    [Fact]
    public async Task OllamaNonStreaming_maps_done_reason_length_to_FinishReason_Length()
    {
        var ct = TestContext.Current.CancellationToken;
        var handler = new SequenceHttpMessageHandler((_, _) =>
        {
            const string json = """
                {"model":"gemma3:12b","done_reason":"length","message":{"role":"assistant","content":"{\"partial\":"},"prompt_eval_count":50,"eval_count":2048}
                """;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        });

        using var http = new HttpClient(handler);
        using var client = new OllamaNonStreamingChatClient(new Uri("http://127.0.0.1:11434/"), "gemma3:12b", http);
        var response = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "hi")], cancellationToken: ct);
        Assert.Equal(ChatFinishReason.Length, response.FinishReason);
    }

    [Fact]
    public async Task OllamaNonStreaming_sends_stream_false_and_parses_usage()
    {
        var ct = TestContext.Current.CancellationToken;
        var handler = new SequenceHttpMessageHandler((_, _) =>
        {
            const string json = """
                {"model":"gemma3:12b","message":{"role":"assistant","content":"{\"ok\":true}"},"prompt_eval_count":42,"eval_count":17}
                """;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        });

        using var http = new HttpClient(handler);
        using var client = new OllamaNonStreamingChatClient(new Uri("http://127.0.0.1:11434/"), "gemma3:12b", http);

        var response = await client.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "hello")],
            new ChatOptions { Temperature = 0f, Seed = 42, MaxOutputTokens = 256, ResponseFormat = ChatResponseFormat.Json },
            ct);

        Assert.Equal("{\"ok\":true}", response.Text);
        Assert.Equal(42, response.Usage?.InputTokenCount);
        Assert.Equal(17, response.Usage?.OutputTokenCount);

        using var reqDoc = JsonDocument.Parse(handler.CapturedBodies[0]);
        Assert.False(reqDoc.RootElement.GetProperty("stream").GetBoolean());
        Assert.Equal("json", reqDoc.RootElement.GetProperty("format").GetString());
        Assert.Equal(256, reqDoc.RootElement.GetProperty("options").GetProperty("num_predict").GetInt32());
    }

    [Fact]
    public async Task TransportRetry_retries_once_on_transport_error_and_logs_both_attempts()
    {
        var ct = TestContext.Current.CancellationToken;
        var inner = new FaultingChatClient(call =>
        {
            if (call == 1)
            {
                throw new HttpRequestException("simulated socket reset");
            }
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "{}")));
        });

        using var retry = new TransportRetryChatClient(inner, maxRetries: 1);
        using var scope = TransportAttemptTracker.BeginScope();

        var response = await retry.GetResponseAsync([new ChatMessage(ChatRole.User, "hi")], cancellationToken: ct);
        var snap = TransportAttemptTracker.Snapshot();

        Assert.Equal("{}", response.Text);
        Assert.Equal(2, inner.Calls);
        Assert.Equal(2, snap.Attempts);
        Assert.Equal(1, snap.Retries);
        Assert.Equal(2, snap.Log.Count);
        Assert.Contains("transport_error:HttpRequestException", snap.Log[0], StringComparison.Ordinal);
        Assert.Contains("outcome=ok", snap.Log[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task TransportRetry_stops_after_two_attempts_on_persistent_transport_error()
    {
        var ct = TestContext.Current.CancellationToken;
        var inner = new FaultingChatClient(_ => throw new HttpRequestException("down"));

        using var retry = new TransportRetryChatClient(inner, maxRetries: 1);
        using var scope = TransportAttemptTracker.BeginScope();

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            retry.GetResponseAsync([new ChatMessage(ChatRole.User, "hi")], cancellationToken: ct));

        var snap = TransportAttemptTracker.Snapshot();
        Assert.Equal(2, inner.Calls);
        Assert.Equal(2, snap.Attempts);
        Assert.Equal(1, snap.Retries);
    }

    [Fact]
    public async Task TransportRetry_never_retries_on_bad_content_or_cancellation()
    {
        var ct = TestContext.Current.CancellationToken;
        var badContent = new FaultingChatClient(_ =>
            Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "not valid json {{{"))));

        using var retryContent = new TransportRetryChatClient(badContent, maxRetries: 1);
        using (TransportAttemptTracker.BeginScope())
        {
            var resp = await retryContent.GetResponseAsync([new ChatMessage(ChatRole.User, "hi")], cancellationToken: ct);
            Assert.Equal("not valid json {{{", resp.Text);
            Assert.Equal(1, badContent.Calls);
            Assert.Equal(0, TransportAttemptTracker.Snapshot().Retries);
        }

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var cancelled = new FaultingChatClient(_ => throw new OperationCanceledException(cts.Token));
        using var retryCancel = new TransportRetryChatClient(cancelled, maxRetries: 1);
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            retryCancel.GetResponseAsync([new ChatMessage(ChatRole.User, "hi")], cancellationToken: cts.Token));
        Assert.Equal(1, cancelled.Calls);
    }
}
