using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;

namespace IncidentCopilot.Infrastructure.Ai;

public sealed class OllamaTransportException(string message, Exception? innerException = null)
    : HttpRequestException(message, innerException);

public sealed class OllamaNonStreamingChatClient : IChatClient
{
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly Uri _chatEndpoint;
    private readonly string _model;

    public ChatClientMetadata Metadata { get; }

    public OllamaNonStreamingChatClient(Uri baseUri, string model, HttpClient? httpClient = null)
    {
        ArgumentNullException.ThrowIfNull(baseUri);
        ArgumentException.ThrowIfNullOrWhiteSpace(model);

        _model = model;
        _chatEndpoint = new Uri(baseUri.ToString().TrimEnd('/') + "/api/chat");
        if (httpClient is null)
        {
            _httpClient = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
            _ownsHttpClient = true;
        }
        else
        {
            _httpClient = httpClient;
            _ownsHttpClient = false;
        }

        Metadata = new ChatClientMetadata("ollama-non-streaming", baseUri, model);
    }

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);

        var payload = new Dictionary<string, object?>
        {
            ["model"] = options?.ModelId ?? _model,
            ["stream"] = false,
            ["messages"] = messages.Select(m => new
            {
                role = m.Role.Value,
                content = m.Text ?? string.Empty
            }).ToList()
        };

        if (options?.ResponseFormat is ChatResponseFormatJson)
        {
            payload["format"] = "json";
        }

        var ollamaOpts = new Dictionary<string, object?>();
        if (options?.Temperature.HasValue == true)
        {
            ollamaOpts["temperature"] = options.Temperature.Value;
        }
        if (options?.Seed.HasValue == true)
        {
            ollamaOpts["seed"] = options.Seed.Value;
        }
        if (options?.MaxOutputTokens.HasValue == true)
        {
            ollamaOpts["num_predict"] = options.MaxOutputTokens.Value;
        }
        if (ollamaOpts.Count > 0)
        {
            payload["options"] = ollamaOpts;
        }

        var jsonBody = JsonSerializer.Serialize(payload);
        using var request = new HttpRequestMessage(HttpMethod.Post, _chatEndpoint)
        {
            Content = new StringContent(jsonBody, Encoding.UTF8, "application/json")
        };

        using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken);
        var responseText = await response.Content.ReadAsStringAsync(cancellationToken);

        if ((int)response.StatusCode >= 500)
        {
            throw new OllamaTransportException(
                $"Ollama returned HTTP {(int)response.StatusCode} ({response.StatusCode}): {Truncate(responseText, 240)}");
        }

        if (response.StatusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests)
        {
            throw new OllamaTransportException(
                $"Ollama returned retryable HTTP {(int)response.StatusCode}: {Truncate(responseText, 240)}");
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"Ollama returned non-retryable HTTP {(int)response.StatusCode} ({response.StatusCode}): {Truncate(responseText, 240)}");
        }

        if (string.IsNullOrWhiteSpace(responseText))
        {
            throw new OllamaTransportException("Ollama returned an empty HTTP 200 response body.");
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(responseText);
        }
        catch (JsonException ex)
        {
            throw new OllamaTransportException($"Ollama returned a truncated or invalid envelope JSON: {ex.Message}", ex);
        }

        using (doc)
        {
            var root = doc.RootElement;
            var content = root.TryGetProperty("message", out var msgEl)
                && msgEl.TryGetProperty("content", out var contentEl)
                ? contentEl.GetString() ?? string.Empty
                : string.Empty;

            var inputTokens = root.TryGetProperty("prompt_eval_count", out var inEl) && inEl.TryGetInt64(out var inVal)
                ? inVal
                : (long?)null;
            var outputTokens = root.TryGetProperty("eval_count", out var outEl) && outEl.TryGetInt64(out var outVal)
                ? outVal
                : (long?)null;

            var doneReason = root.TryGetProperty("done_reason", out var reasonEl)
                ? reasonEl.GetString()
                : null;
            ChatFinishReason? finishReason = doneReason?.Trim().ToLowerInvariant() switch
            {
                "length" => ChatFinishReason.Length,
                "stop" => ChatFinishReason.Stop,
                _ => null
            };

            var chatResponse = new ChatResponse(new ChatMessage(ChatRole.Assistant, content))
            {
                ModelId = root.TryGetProperty("model", out var modelEl) ? modelEl.GetString() ?? _model : _model,
                FinishReason = finishReason,
                Usage = new UsageDetails
                {
                    InputTokenCount = inputTokens,
                    OutputTokenCount = outputTokens,
                    TotalTokenCount = inputTokens.HasValue || outputTokens.HasValue
                        ? (inputTokens ?? 0) + (outputTokens ?? 0)
                        : null
                }
            };

            return chatResponse;
        }
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
        => throw new NotSupportedException("Streaming is intentionally disabled for OllamaNonStreamingChatClient.");

    public object? GetService(Type serviceType, object? serviceKey = null)
        => serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }

    private static string Truncate(string s, int max)
        => s.Length <= max ? s : s[..max];
}
