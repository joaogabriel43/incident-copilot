using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using IncidentCopilot.Core.Abstractions;
using IncidentCopilot.Core.Contracts;
using IncidentCopilot.Core.Diagnostics;
using IncidentCopilot.Core.Domain;
using IncidentCopilot.Core.Observability;
using IncidentCopilot.Core.Retrieval;
using Microsoft.Extensions.AI;

namespace IncidentCopilot.Core.Analysis;

public interface IIncidentDetailsProvider
{
    Task<IReadOnlyList<IncidentRecord>> GetByIdsAsync(
        IReadOnlyList<string> ids,
        CancellationToken cancellationToken = default);
}

public sealed record AnalysisPipelineOptions(
    string SearchMode = "vector",
    int TopIncidents = 5,
    int MaxDiagnostics = 4,
    int MaxHypotheses = 3,
    int LlmTimeoutSeconds = 60,
    int DiagnosticTimeoutSeconds = 5,
    string ModelName = "configured-model",
    float Temperature = 0f,
    long Seed = 42,
    int MaxOutputTokens = 2048,
    bool TextSearchFallback = false);

public sealed class AnalysisPipeline(
    IIncidentSearch incidentSearch,
    IIncidentDetailsProvider incidentDetails,
    IDiagnosticRunner diagnosticRunner,
    IChatClient chatClient,
    IAnalysisStore? analysisStore = null,
    AnalysisPipelineOptions? options = null)
{
    public const int MinDescriptionLength = 20;
    public const int MaxDescriptionLength = 4000;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly AnalysisPipelineOptions _options = options ?? new AnalysisPipelineOptions();

    public async Task<AnalysisResponse> AnalyzeAsync(
        AnalysisRequest request,
        AnalysisMode mode = AnalysisMode.Full,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var description = (request.Description ?? string.Empty).Trim();
        if (description.Length < MinDescriptionLength || description.Length > MaxDescriptionLength)
        {
            throw new ArgumentException(
                $"Description length must be between {MinDescriptionLength} and {MaxDescriptionLength} characters.",
                nameof(request));
        }

        var totalSw = Stopwatch.StartNew();
        var analysisId = Guid.NewGuid();
        var warnings = new List<string>();
        var droppedDiagnostics = new List<DroppedDiagnostic>();
        var inputTokens = 0;
        var outputTokens = 0;
        var outputTokenLimitHit = false;
        using var transportScope = TransportAttemptTracker.BeginScope();

        // Step 2: retrieve similar incidents (Modes B and C).
        IReadOnlyList<SimilarIncidentResult> similarIncidents = [];
        IReadOnlyList<IncidentRecord> retrievedRecords = [];
        if (mode is AnalysisMode.WithIncidents or AnalysisMode.Full)
        {
            using var searchSpan = IncidentCopilotTelemetry.ActivitySource.StartActivity("analysis.search");
            searchSpan?.SetTag("analysis.mode", mode.ToString());

            try
            {
                similarIncidents = await incidentSearch.SearchAsync(
                    description,
                    _options.SearchMode,
                    _options.TopIncidents,
                    cancellationToken);
            }
            catch (EmbeddingUnavailableException ex)
            {
                if (!_options.TextSearchFallback)
                {
                    ExceptionDispatchInfo.Throw(ex.InnerException!);
                }

                searchSpan?.SetTag("search.fallback", "text");
                warnings.Add("Semantic search failed because the embedding service is unavailable; similar incidents come from text search and may be less relevant.");
                similarIncidents = await incidentSearch.SearchAsync(
                    description,
                    "text",
                    _options.TopIncidents,
                    cancellationToken);
            }

            var ids = similarIncidents.Select(s => s.Id).ToList();
            retrievedRecords = await incidentDetails.GetByIdsAsync(ids, cancellationToken);
            searchSpan?.SetTag("search.count", similarIncidents.Count);
        }

        // Steps 3-5: plan, validate, and execute diagnostics (Mode C only).
        var executedDiagnostics = new List<DiagnosticExecutionResult>();
        if (mode == AnalysisMode.Full)
        {
            List<(string Id, IReadOnlyDictionary<string, object?> Parameters)> planned;
            using (var planSpan = IncidentCopilotTelemetry.ActivitySource.StartActivity("analysis.plan"))
            {
                planSpan?.SetTag("analysis.mode", mode.ToString());
                var usedFallback = false;
                planned = await PlanDiagnosticsAsync(
                    description,
                    similarIncidents,
                    retrievedRecords,
                    droppedDiagnostics,
                    warnings,
                    (inTok, outTok) =>
                    {
                        inputTokens += inTok;
                        outputTokens += outTok;
                    },
                    () => usedFallback = true,
                    () => outputTokenLimitHit = true,
                    cancellationToken);
                planSpan?.SetTag("plan.selected_count", planned.Count);
                planSpan?.SetTag("plan.dropped_count", droppedDiagnostics.Count);
                planSpan?.SetTag("plan.fallback", usedFallback);
                planSpan?.SetTag("llm.output_token_limit_hit", outputTokenLimitHit);
            }

            foreach (var choice in planned)
            {
                using var diagSpan = IncidentCopilotTelemetry.ActivitySource.StartActivity("analysis.diagnostic");
                diagSpan?.SetTag("diagnostic.id", choice.Id);
                var result = await diagnosticRunner.RunAsync(
                    choice.Id,
                    choice.Parameters,
                    _options.DiagnosticTimeoutSeconds,
                    analysisId,
                    cancellationToken);
                diagSpan?.SetTag("diagnostic.status", result.Status.ToString());
                diagSpan?.SetTag("diagnostic.row_count", result.RowCount);
                diagSpan?.SetTag("diagnostic.truncated", result.Truncated);
                executedDiagnostics.Add(result);
            }
        }

        // Step 6: generate hypotheses (or explicit unknown).
        var (hypSystem, hypUser) = PromptBuilder.BuildHypothesisMessages(
            mode,
            description,
            retrievedRecords,
            executedDiagnostics,
            _options.MaxHypotheses);

        HypothesisLlmResponse? llmHypotheses = null;
        string? hypError = null;
        using (var hypSpan = IncidentCopilotTelemetry.ActivitySource.StartActivity("analysis.hypothesize"))
        {
            hypSpan?.SetTag("analysis.mode", mode.ToString());
            try
            {
                var response = await CallChatAsync(hypSystem, hypUser, cancellationToken);
                inputTokens += (int)(response.Usage?.InputTokenCount ?? 0);
                outputTokens += (int)(response.Usage?.OutputTokenCount ?? 0);
                if (response.FinishReason == ChatFinishReason.Length)
                {
                    outputTokenLimitHit = true;
                    hypSpan?.SetTag("llm.output_token_limit_hit", true);
                    warnings.Add($"LLM output reached maxOutputTokens limit ({_options.MaxOutputTokens}); response may be truncated.");
                }

                var json = PromptBuilder.StripMarkdownCodeFences(response.Text);
                llmHypotheses = JsonSerializer.Deserialize<HypothesisLlmResponse>(json, JsonOptions)
                    ?? throw new JsonException("Hypothesis JSON deserialized to null.");
                hypSpan?.SetTag("hypotheses.raw_count", llmHypotheses.Hypotheses?.Count ?? 0);
                hypSpan?.SetTag("hypotheses.llm_status", llmHypotheses.Status ?? "unknown");
            }
            catch (Exception ex)
            {
                hypError = DescribeAiFailure(ex);
                hypSpan?.SetTag("hypotheses.failed", true);
            }
        }

        totalSw.Stop();
        var transportSnapshot = TransportAttemptTracker.Snapshot();
        var usage = new AnalysisUsage(
            Model: _options.ModelName,
            InputTokens: inputTokens,
            OutputTokens: outputTokens,
            EstimatedCostUsd: 0m,
            LatencyMs: totalSw.ElapsedMilliseconds,
            TransportAttempts: transportSnapshot.Attempts,
            TransportRetries: transportSnapshot.Retries,
            TransportLog: transportSnapshot.Log,
            OutputTokenLimitHit: outputTokenLimitHit);

        AnalysisResponse finalResponse;
        if (llmHypotheses is null)
        {
            warnings.Add($"AI hypothesis generation failed: {hypError}");
            finalResponse = new AnalysisResponse(
                AnalysisId: analysisId,
                Status: AnalysisStatus.AiUnavailable,
                Warning: string.Join(" | ", warnings),
                SimilarIncidents: similarIncidents,
                Diagnostics: executedDiagnostics,
                Hypotheses: [],
                Unknown: null,
                RejectedCitations: [],
                DroppedDiagnostics: droppedDiagnostics,
                Usage: usage,
                RawRankedCauseCodes: [],
                ModelDeclaredStatus: ModelDeclaredStatus.AiUnavailable);
        }
        else
        {
            var rawDrafts = llmHypotheses.Hypotheses ?? [];
            var rawCauseCodes = rawDrafts
                .Select(h => CauseCodeExtensions.TryParseSnakeCase(h.CauseCode, out var c) ? c.ToSnakeCase() : CauseCode.Other.ToSnakeCase())
                .Take(_options.MaxHypotheses)
                .ToList();

            var allowedIds = new HashSet<string>(StringComparer.Ordinal);
            var healthyDiagnosticIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var inc in similarIncidents)
            {
                allowedIds.Add(inc.Id);
            }
            foreach (var diag in executedDiagnostics)
            {
                if (diag.Status is DiagnosticRunStatus.Ok or DiagnosticRunStatus.RowLimit)
                {
                    if (diag.Finding.Severity == FindingSeverity.None)
                    {
                        // Healthy diagnostic NEVER counts as supporting evidence,
                        // and contradicts hypotheses mapped to this diagnostic.
                        healthyDiagnosticIds.Add(diag.Id);
                    }
                    else
                    {
                        allowedIds.Add(diag.Id);
                    }
                }
                // Unexecuted or failed (Timeout/Error) diagnostics neither prove nor contradict.
            }

            CitationValidationResult validation;
            using (var valSpan = IncidentCopilotTelemetry.ActivitySource.StartActivity("analysis.validate"))
            {
                validation = CitationValidator.Validate(rawDrafts, allowedIds, _options.MaxHypotheses, healthyDiagnosticIds);
                valSpan?.SetTag("hypotheses.count", validation.Hypotheses.Count);
                valSpan?.SetTag("citations.rejected_count", validation.RejectedCitations.Count);
                valSpan?.SetTag("hypotheses.contradicted_count", validation.ContradictedHypotheses.Count);
            }
            var explicitlyUnknown = string.Equals(
                llmHypotheses.Status,
                "insufficient_evidence",
                StringComparison.OrdinalIgnoreCase);
            var modelDeclaredStatus = explicitlyUnknown
                ? ModelDeclaredStatus.InsufficientEvidence
                : ModelDeclaredStatus.Hypotheses;

            if (explicitlyUnknown || validation.Hypotheses.Count == 0)
            {
                var reason = llmHypotheses.Unknown?.Reason;
                if (string.IsNullOrWhiteSpace(reason))
                {
                    reason = validation.Hypotheses.Count == 0 && rawDrafts.Count > 0
                        ? "All candidate hypotheses were dropped because they lacked valid evidence citations from this analysis."
                        : "Available evidence is insufficient to determine a root cause.";
                }

                var missing = llmHypotheses.Unknown?.Missing ?? ["Additional telemetry, logs, or confirming diagnostic signals."];

                finalResponse = new AnalysisResponse(
                    AnalysisId: analysisId,
                    Status: AnalysisStatus.InsufficientEvidence,
                    Warning: warnings.Count > 0 ? string.Join(" | ", warnings) : null,
                    SimilarIncidents: similarIncidents,
                    Diagnostics: executedDiagnostics,
                    Hypotheses: [],
                    Unknown: new UnknownReason(reason, missing),
                    RejectedCitations: validation.RejectedCitations,
                    DroppedDiagnostics: droppedDiagnostics,
                    Usage: usage,
                    RawRankedCauseCodes: rawCauseCodes,
                    ModelDeclaredStatus: modelDeclaredStatus,
                    ContradictedHypotheses: validation.ContradictedHypotheses);
            }
            else
            {
                finalResponse = new AnalysisResponse(
                    AnalysisId: analysisId,
                    Status: AnalysisStatus.Hypotheses,
                    Warning: warnings.Count > 0 ? string.Join(" | ", warnings) : null,
                    SimilarIncidents: similarIncidents,
                    Diagnostics: executedDiagnostics,
                    Hypotheses: validation.Hypotheses,
                    Unknown: null,
                    RejectedCitations: validation.RejectedCitations,
                    DroppedDiagnostics: droppedDiagnostics,
                    Usage: usage,
                    RawRankedCauseCodes: rawCauseCodes,
                    ModelDeclaredStatus: modelDeclaredStatus,
                    ContradictedHypotheses: validation.ContradictedHypotheses);
            }
        }

        if (analysisStore is not null && mode == AnalysisMode.Full)
        {
            await analysisStore.SaveAsync(finalResponse, request, cancellationToken);
        }

        return finalResponse;
    }

    private async Task<List<(string Id, IReadOnlyDictionary<string, object?> Parameters)>> PlanDiagnosticsAsync(
        string description,
        IReadOnlyList<SimilarIncidentResult> similarIncidents,
        IReadOnlyList<IncidentRecord> retrievedRecords,
        List<DroppedDiagnostic> dropped,
        List<string> warnings,
        Action<int, int> addUsage,
        Action markFallback,
        Action markTokenLimitHit,
        CancellationToken cancellationToken)
    {
        var (planSystem, planUser) = PromptBuilder.BuildPlannerMessages(description, similarIncidents, _options.MaxDiagnostics);

        PlannerLlmResponse? planned = null;
        try
        {
            var response = await CallChatAsync(planSystem, planUser, cancellationToken);
            addUsage((int)(response.Usage?.InputTokenCount ?? 0), (int)(response.Usage?.OutputTokenCount ?? 0));
            if (response.FinishReason == ChatFinishReason.Length)
            {
                markTokenLimitHit();
                warnings.Add($"Diagnostic planner output reached maxOutputTokens limit ({_options.MaxOutputTokens}); response may be truncated.");
            }

            var json = PromptBuilder.StripMarkdownCodeFences(response.Text);
            planned = JsonSerializer.Deserialize<PlannerLlmResponse>(json, JsonOptions)
                ?? throw new JsonException("Planner JSON deserialized to null.");
        }
        catch (Exception ex)
        {
            markFallback();
            warnings.Add($"Diagnostic planner failed ({DescribeAiFailure(ex)}); falling back to relatedDiagnostics from similar incidents.");
            return BuildFallbackDiagnostics(retrievedRecords);
        }

        var selected = new List<(string Id, IReadOnlyDictionary<string, object?> Parameters)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var item in planned.Diagnostics ?? [])
        {
            var requestedId = (item.Id ?? string.Empty).Trim();
            if (!DiagnosticCatalog.TryGet(requestedId, out var definition))
            {
                dropped.Add(new DroppedDiagnostic(requestedId, "Diagnostic ID is not in the closed catalog."));
                continue;
            }

            if (!seen.Add(requestedId))
            {
                continue;
            }

            var paramValidation = DiagnosticParameters.Validate(definition.Metadata, item.Parameters);
            if (!paramValidation.IsValid)
            {
                dropped.Add(new DroppedDiagnostic(requestedId, $"Invalid parameters: {string.Join("; ", paramValidation.Errors)}"));
                continue;
            }

            selected.Add((requestedId, paramValidation.Values));
            if (selected.Count >= _options.MaxDiagnostics)
            {
                break;
            }
        }

        return selected;
    }

    private List<(string Id, IReadOnlyDictionary<string, object?> Parameters)> BuildFallbackDiagnostics(
        IReadOnlyList<IncidentRecord> retrievedRecords)
    {
        var fallback = new List<(string Id, IReadOnlyDictionary<string, object?> Parameters)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var rec in retrievedRecords)
        {
            foreach (var diagId in rec.RelatedDiagnostics)
            {
                if (!seen.Add(diagId) || !DiagnosticCatalog.TryGet(diagId, out var def))
                {
                    continue;
                }

                var defaults = DiagnosticParameters.Validate(def.Metadata, null);
                if (defaults.IsValid)
                {
                    fallback.Add((diagId, defaults.Values));
                }

                if (fallback.Count >= _options.MaxDiagnostics)
                {
                    return fallback;
                }
            }
        }

        return fallback;
    }

    // Warnings reach the user, so they never carry exception text (it may hold addresses or incident data).
    private static string DescribeAiFailure(Exception ex) => ex switch
    {
        OperationCanceledException => "the AI model timed out",
        JsonException => "the AI model returned invalid JSON",
        _ => "the AI model is unavailable"
    };

    private async Task<ChatResponse> CallChatAsync(string systemPrompt, string userPrompt, CancellationToken cancellationToken)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(_options.LlmTimeoutSeconds));

        ChatMessage[] messages =
        [
            new(ChatRole.System, systemPrompt),
            new(ChatRole.User, userPrompt)
        ];

        var chatOptions = new ChatOptions
        {
            Temperature = _options.Temperature,
            Seed = _options.Seed,
            MaxOutputTokens = _options.MaxOutputTokens,
            ResponseFormat = ChatResponseFormat.Json
        };

        return await chatClient.GetResponseAsync(messages, chatOptions, cts.Token);
    }

    private sealed record PlannerChoiceDraft(string? Id, Dictionary<string, object?>? Parameters);
    private sealed record PlannerLlmResponse(List<PlannerChoiceDraft>? Diagnostics);
    private sealed record UnknownDraft(string? Reason, List<string>? Missing);
    private sealed record HypothesisLlmResponse(string? Status, List<HypothesisDraft>? Hypotheses, UnknownDraft? Unknown);
}
