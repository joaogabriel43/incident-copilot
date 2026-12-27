using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using OllamaSharp;

namespace IncidentCopilot.Infrastructure.Ai;

public sealed record AiSettings(
    string Provider,
    string OllamaUrl,
    string OllamaChatModel,
    string OllamaEmbedModel,
    bool PaidEnabled,
    decimal PaidBudgetUsd,
    string OpenAiModel,
    decimal OpenAiInputCostPerMillion,
    decimal OpenAiOutputCostPerMillion);

public static class AiProviderRegistration
{
    public static AiSettings ReadSettings(IConfiguration configuration)
        => new(
            Provider: configuration["Ai:Provider"] ?? "Ollama",
            OllamaUrl: configuration["Ai:Ollama:Url"] ?? "http://127.0.0.1:11434/",
            OllamaChatModel: configuration["Ai:Ollama:ChatModel"] ?? "gemma3:12b",
            OllamaEmbedModel: configuration["Ai:Ollama:EmbedModel"] ?? "nomic-embed-text",
            PaidEnabled: bool.TryParse(configuration["Ai:Paid:Enabled"], out var enabled) && enabled,
            PaidBudgetUsd: decimal.TryParse(
                configuration["Ai:Paid:BudgetUsd"],
                System.Globalization.NumberStyles.Number,
                System.Globalization.CultureInfo.InvariantCulture,
                out var budget) ? budget : 0m,
            OpenAiModel: configuration["Ai:OpenAI:Model"] ?? "gpt-4o-mini",
            OpenAiInputCostPerMillion: decimal.TryParse(
                configuration["Ai:OpenAI:InputCostPerMillion"],
                System.Globalization.NumberStyles.Number,
                System.Globalization.CultureInfo.InvariantCulture,
                out var inCost) ? inCost : 0m,
            OpenAiOutputCostPerMillion: decimal.TryParse(
                configuration["Ai:OpenAI:OutputCostPerMillion"],
                System.Globalization.NumberStyles.Number,
                System.Globalization.CultureInfo.InvariantCulture,
                out var outCost) ? outCost : 0m);

    public static IChatClient CreateChatClient(
        AiSettings settings,
        IConfiguration configuration,
        ILlmUsageLedger usageLedger)
    {
        var provider = settings.Provider.Trim();
        if (string.Equals(provider, "Ollama", StringComparison.OrdinalIgnoreCase))
        {
            var inner = new OllamaNonStreamingChatClient(new Uri(settings.OllamaUrl), settings.OllamaChatModel);
            return new TransportRetryChatClient(inner, maxRetries: TransportRetryChatClient.DefaultMaxRetries);
        }

        if (string.Equals(provider, "OpenAI", StringComparison.OrdinalIgnoreCase))
        {
            if (!settings.PaidEnabled)
            {
                throw new InvalidOperationException(
                    "Paid OpenAI provider is disabled by default. Set Ai:Paid:Enabled=true only after explicit approval.");
            }

            if (settings.PaidBudgetUsd <= 0m)
            {
                throw new InvalidOperationException(
                    "Paid OpenAI provider requires Ai:Paid:BudgetUsd > 0.");
            }

            var apiKey = configuration["OpenAI:ApiKey"] ?? Environment.GetEnvironmentVariable("OPENAI_API_KEY");
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                throw new InvalidOperationException(
                    "Paid OpenAI provider requires an API key via user-secrets or OPENAI_API_KEY environment variable.");
            }

            IChatClient inner = new OpenAI.Chat.ChatClient(settings.OpenAiModel, apiKey).AsIChatClient();
            return new BudgetGuardChatClient(
                inner,
                usageLedger,
                new BudgetGuardOptions(
                    Provider: "OpenAI",
                    Model: settings.OpenAiModel,
                    BudgetUsd: settings.PaidBudgetUsd,
                    InputCostPerMillionTokens: settings.OpenAiInputCostPerMillion,
                    OutputCostPerMillionTokens: settings.OpenAiOutputCostPerMillion));
        }

        throw new InvalidOperationException($"Unsupported AI provider '{settings.Provider}'. Use Ollama or OpenAI.");
    }

    public static IEmbeddingGenerator<string, Embedding<float>> CreateOllamaEmbeddingGenerator(AiSettings settings)
        => new OllamaApiClient(new Uri(settings.OllamaUrl), settings.OllamaEmbedModel);
}
