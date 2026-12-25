using Microsoft.Extensions.AI;

namespace IncidentCopilot.UnitTests;

public sealed class FakeChatClient : IChatClient
{
    private readonly Queue<Func<CancellationToken, Task<ChatResponse>>> _handlers = new();

    public List<(string SystemPrompt, string UserPrompt)> CapturedPrompts { get; } = [];
    public ChatClientMetadata Metadata { get; } = new("fake-scripted");

    public FakeChatClient EnqueueJson(string json, int inputTokens = 100, int outputTokens = 50)
    {
        _handlers.Enqueue(_ => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, json))
        {
            Usage = new UsageDetails { InputTokenCount = inputTokens, OutputTokenCount = outputTokens }
        }));
        return this;
    }

    public FakeChatClient EnqueueException(Exception exception)
    {
        _handlers.Enqueue(_ => Task.FromException<ChatResponse>(exception));
        return this;
    }

    public FakeChatClient EnqueueDelay(TimeSpan delay)
    {
        _handlers.Enqueue(async ct =>
        {
            await Task.Delay(delay, ct);
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, "{}"));
        });
        return this;
    }

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var list = messages.ToList();
        var sys = list.FirstOrDefault(m => m.Role == ChatRole.System)?.Text ?? string.Empty;
        var usr = list.FirstOrDefault(m => m.Role == ChatRole.User)?.Text ?? string.Empty;
        CapturedPrompts.Add((sys, usr));

        if (_handlers.Count == 0)
        {
            throw new InvalidOperationException("FakeChatClient has no scripted response left.");
        }

        return _handlers.Dequeue()(cancellationToken);
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}
