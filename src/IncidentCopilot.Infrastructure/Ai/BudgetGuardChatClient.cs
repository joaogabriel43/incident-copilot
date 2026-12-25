using IncidentCopilot.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace IncidentCopilot.Infrastructure.Ai;

public sealed class BudgetExceededException(string message) : InvalidOperationException(message);

public sealed record BudgetGuardOptions(
    string Provider,
    string Model,
    decimal BudgetUsd,
    decimal InputCostPerMillionTokens,
    decimal OutputCostPerMillionTokens);

public interface ILlmUsageLedger
{
    Task<decimal> GetTotalSpentUsdAsync(CancellationToken cancellationToken = default);
    Task RecordAsync(string provider, string model, int inputTokens, int outputTokens, decimal costUsd, CancellationToken cancellationToken = default);
}

public sealed class EfLlmUsageLedger(Func<CopilotDbContext> dbFactory) : ILlmUsageLedger
{
    public async Task<decimal> GetTotalSpentUsdAsync(CancellationToken cancellationToken = default)
    {
        await using var db = dbFactory();
        return await db.LlmUsage.SumAsync(u => (decimal?)u.EstimatedCostUsd, cancellationToken) ?? 0m;
    }

    public async Task RecordAsync(string provider, string model, int inputTokens, int outputTokens, decimal costUsd, CancellationToken cancellationToken = default)
    {
        await using var db = dbFactory();
        db.LlmUsage.Add(new LlmUsageEntity
        {
            RecordedAtUtc = DateTimeOffset.UtcNow,
            Provider = provider,
            Model = model,
            InputTokens = inputTokens,
            OutputTokens = outputTokens,
            EstimatedCostUsd = costUsd
        });
        await db.SaveChangesAsync(cancellationToken);
    }
}

public sealed class BudgetGuardChatClient(
    IChatClient innerClient,
    ILlmUsageLedger ledger,
    BudgetGuardOptions options) : DelegatingChatClient(innerClient)
{
    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? chatOptions = null,
        CancellationToken cancellationToken = default)
    {
        var messageList = messages.ToList();
        var estimatedInputTokens = EstimateInputTokens(messageList);
        var worstCaseOutputTokens = chatOptions?.MaxOutputTokens ?? 1024;
        var worstCaseCost = ComputeCost(estimatedInputTokens, worstCaseOutputTokens);

        var spent = await ledger.GetTotalSpentUsdAsync(cancellationToken);
        if (spent + worstCaseCost > options.BudgetUsd)
        {
            throw new BudgetExceededException(
                $"LLM call blocked by budget guard: spent ${spent:F6} + worst-case ${worstCaseCost:F6} exceeds cap ${options.BudgetUsd:F6}.");
        }

        var response = await base.GetResponseAsync(messageList, chatOptions, cancellationToken);

        var actualInput = (int)(response.Usage?.InputTokenCount ?? estimatedInputTokens);
        var actualOutput = (int)(response.Usage?.OutputTokenCount ?? 0);
        var actualCost = ComputeCost(actualInput, actualOutput);
        await ledger.RecordAsync(options.Provider, options.Model, actualInput, actualOutput, actualCost, cancellationToken);

        return response;
    }

    public decimal ComputeCost(int inputTokens, int outputTokens)
        => (inputTokens / 1_000_000m) * options.InputCostPerMillionTokens
         + (outputTokens / 1_000_000m) * options.OutputCostPerMillionTokens;

    private static int EstimateInputTokens(IReadOnlyList<ChatMessage> messages)
    {
        var totalChars = messages.Sum(m => m.Text?.Length ?? 0);
        return Math.Max(1, (totalChars + 3) / 4);
    }
}
