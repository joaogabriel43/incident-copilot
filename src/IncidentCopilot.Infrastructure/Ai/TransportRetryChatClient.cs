using System.Diagnostics;
using System.Net.Sockets;
using IncidentCopilot.Core.Analysis;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IncidentCopilot.Infrastructure.Ai;

public sealed class TransportRetryChatClient(
    IChatClient innerClient,
    int maxRetries = 1,
    ILogger? logger = null) : DelegatingChatClient(innerClient)
{
    public const int DefaultMaxRetries = 1;

    private readonly int _maxRetries = Math.Clamp(maxRetries, 0, 1);

    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var messageList = messages.ToList();
        var maxAttempts = 1 + _maxRetries;

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            var sw = Stopwatch.StartNew();
            var startedUtc = DateTimeOffset.UtcNow;
            try
            {
                var response = await base.GetResponseAsync(messageList, options, cancellationToken);
                sw.Stop();
                Record(startedUtc, attempt, sw.ElapsedMilliseconds, "ok", isRetry: attempt > 1, willRetry: false);
                return response;
            }
            catch (Exception ex) when (IsTransportFailure(ex, cancellationToken))
            {
                sw.Stop();
                var willRetry = attempt < maxAttempts;
                Record(
                    startedUtc,
                    attempt,
                    sw.ElapsedMilliseconds,
                    DescribeTransportError(ex),
                    isRetry: attempt > 1,
                    willRetry: willRetry);

                if (!willRetry)
                {
                    throw;
                }
            }
        }

        throw new InvalidOperationException("Unreachable transport retry state.");
    }

    private void Record(
        DateTimeOffset startedUtc,
        int attempt,
        long elapsedMs,
        string outcome,
        bool isRetry,
        bool willRetry)
    {
        var entry = $"{startedUtc:O} attempt={attempt} elapsedMs={elapsedMs} outcome={outcome} isRetry={isRetry} willRetry={willRetry}";
        TransportAttemptTracker.Record(entry, isRetry);
        if (willRetry)
        {
            logger?.LogWarning("LLM transport failure; retrying once. {Entry}", entry);
        }
        else if (outcome.StartsWith("transport_error:", StringComparison.Ordinal))
        {
            logger?.LogError("LLM transport failure exhausted retries. {Entry}", entry);
        }
        else
        {
            logger?.LogDebug("LLM call succeeded. {Entry}", entry);
        }
    }

    public static bool IsTransportFailure(Exception ex, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return false;
        }

        return ex is HttpRequestException
            or IOException
            or SocketException;
    }

    // The log is part of the API response, so it carries the error kind but not the message (it holds the address).
    private static string DescribeTransportError(Exception ex)
        => ex is HttpRequestException { HttpRequestError: not HttpRequestError.Unknown } http
            ? $"transport_error:{ex.GetType().Name}:{http.HttpRequestError}"
            : $"transport_error:{ex.GetType().Name}";
}
