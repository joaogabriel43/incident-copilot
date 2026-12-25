using System.Security.Cryptography;
using System.Text.Json;
using IncidentCopilot.Core.Analysis;
using IncidentCopilot.Core.Contracts;
using IncidentCopilot.Core.Domain;
using IncidentCopilot.Core.Evaluation;
using IncidentCopilot.Infrastructure.Diagnostics;
using IncidentCopilot.Infrastructure.Persistence;
using IncidentCopilot.Infrastructure.Retrieval;
using IncidentCopilot.Infrastructure.Scenarios;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using OllamaSharp;

namespace IncidentCopilot.Evals;

public static class EvalRunner
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    public static async Task<int> RunAsync(
        string split,
        string shopAdminConn,
        string diagReaderConn,
        string copilotAppConn,
        string ollamaUrl,
        string chatModel,
        string embedModel,
        int repetitions,
        int? maxCases = null)
    {
        var repoRoot = DatasetLoader.FindRepoRoot();
        var evalPath = Path.Combine(repoRoot, "data", "eval", $"{split}.json");
        var outDir = Path.Combine(repoRoot, "docs", "results", "eval");
        Directory.CreateDirectory(outDir);
        var outPath = Path.Combine(outDir, $"{split}-run.json");

        if (string.Equals(split, "final", StringComparison.OrdinalIgnoreCase))
        {
            var shaPath = Path.Combine(repoRoot, "data", "eval", "final.sha256");
            var expected = (await File.ReadAllTextAsync(shaPath)).Trim().ToLowerInvariant();
            var actual = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(evalPath))).ToLowerInvariant();
            if (!string.Equals(expected, actual, StringComparison.Ordinal))
            {
                Console.Error.WriteLine($"ABORT: final.json SHA-256 mismatch! Expected {expected}, got {actual}.");
                return 2;
            }

            if (File.Exists(outPath))
            {
                Console.Error.WriteLine($"ABORT: '{outPath}' already exists. Final evaluation must run only once.");
                return 3;
            }
        }

        var cases = JsonSerializer.Deserialize<List<EvalCase>>(await File.ReadAllTextAsync(evalPath), JsonOptions)
            ?? throw new InvalidOperationException($"Failed to read eval cases from {evalPath}.");
        if (maxCases.HasValue && maxCases.Value > 0)
        {
            cases = cases.Take(maxCases.Value).ToList();
        }

        var ollamaVersion = await FetchOllamaVersionAsync(ollamaUrl);
        var modelDigest = await FetchOllamaDigestAsync(ollamaUrl, chatModel);
        Console.WriteLine($"Running eval split='{split}' cases={cases.Count} reps={repetitions} model={chatModel} (Ollama {ollamaVersion})...");

        CopilotDbContext DbFactory()
        {
            var opts = new DbContextOptionsBuilder<CopilotDbContext>().UseSqlServer(copilotAppConn).Options;
            return new CopilotDbContext(opts);
        }

        await using (var db = DbFactory())
        {
            await db.Database.EnsureCreatedAsync();
            var incidents = DatasetLoader.LoadIncidents(repoRoot);
            var incEmbeds = DatasetLoader.LoadIncidentEmbeddings(repoRoot);
            await HybridIncidentSearch.SeedIncidentsAsync(db, incidents, incEmbeds);
        }

        using var chatClient = new OllamaApiClient(new Uri(ollamaUrl), chatModel);
        using var embedClient = new OllamaApiClient(new Uri(ollamaUrl), embedModel);

        var search = new HybridIncidentSearch(DbFactory, embedClient, defaultMode: "vector");
        var runner = new DiagnosticRunner(diagReaderConn, DbFactory);
        var pipelineOpts = new AnalysisPipelineOptions(
            SearchMode: "vector",
            TopIncidents: 5,
            MaxDiagnostics: 4,
            MaxHypotheses: 3,
            LlmTimeoutSeconds: 90,
            DiagnosticTimeoutSeconds: 10,
            ModelName: chatModel,
            Temperature: 0f,
            Seed: 42,
            MaxOutputTokens: 768);
        var pipeline = new AnalysisPipeline(search, search, runner, chatClient, analysisStore: null, options: pipelineOpts);
        var scenarios = new ScenarioManager();

        var startedAt = DateTimeOffset.UtcNow;
        var allRuns = new List<EvalCaseRun>();

        foreach (var evalCase in cases)
        {
            await scenarios.ResetToHealthyAsync(shopAdminConn);

            IAsyncDisposable? blockingHandle = null;
            try
            {
                if (string.Equals(evalCase.Scenario, "blocking", StringComparison.OrdinalIgnoreCase))
                {
                    blockingHandle = await BlockingScenario.StartBlockingAsync(shopAdminConn);
                    await Task.Delay(1200);
                }
                else if (!string.Equals(evalCase.Scenario, "healthy", StringComparison.OrdinalIgnoreCase))
                {
                    await scenarios.Get(evalCase.Scenario).EnableAsync(shopAdminConn);
                }

                for (var rep = 1; rep <= repetitions; rep++)
                {
                    foreach (var mode in new[] { AnalysisMode.DescriptionOnly, AnalysisMode.WithIncidents, AnalysisMode.Full })
                    {
                        var response = await pipeline.AnalyzeAsync(new AnalysisRequest(evalCase.Description), mode);
                        var validCites = response.Hypotheses.SelectMany(h => h.Citations).ToList();
                        var run = new EvalCaseRun(
                            CaseId: evalCase.Id,
                            Repetition: rep,
                            Scenario: evalCase.Scenario,
                            ExpectedCause: evalCase.ExpectedCause,
                            Mode: mode.ToString(),
                            FinalStatus: response.Status,
                            RawRankedCauseCodes: response.RawRankedCauseCodes ?? [],
                            ValidatedCauseCodes: response.Hypotheses.Select(h => h.CauseCode).ToList(),
                            ValidCitations: validCites,
                            RejectedCitations: response.RejectedCitations,
                            ExecutedDiagnostics: response.Diagnostics.Select(d => d.Id).ToList(),
                            LatencyMs: response.Usage.LatencyMs,
                            InputTokens: response.Usage.InputTokens,
                            OutputTokens: response.Usage.OutputTokens,
                            Warning: response.Warning);
                        allRuns.Add(run);

                        Console.WriteLine(
                            $"[{evalCase.Id} r{rep} {mode}] status={run.FinalStatus} raw=[{string.Join(',', run.RawRankedCauseCodes)}] val=[{string.Join(',', run.ValidatedCauseCodes)}] expected={evalCase.ExpectedCause} {run.LatencyMs}ms");
                    }
                }

                // Save incremental checkpoint after each case so interruptions never lose completed work.
                var partialPath = Path.Combine(outDir, $"{split}-partial.json");
                DatasetLoader.SaveJson(partialPath, new
                {
                    split,
                    model = chatModel,
                    modelDigest,
                    ollamaVersion,
                    repetitionsPerCase = repetitions,
                    startedAtUtc = startedAt,
                    updatedAtUtc = DateTimeOffset.UtcNow,
                    completedRuns = allRuns.Count,
                    runs = allRuns
                });
            }
            finally
            {
                if (blockingHandle is not null)
                {
                    await blockingHandle.DisposeAsync();
                }

                if (!string.Equals(evalCase.Scenario, "blocking", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(evalCase.Scenario, "healthy", StringComparison.OrdinalIgnoreCase))
                {
                    await scenarios.Get(evalCase.Scenario).DisableAsync(shopAdminConn);
                }
            }
        }

        var completedAt = DateTimeOffset.UtcNow;

        var modeARuns = allRuns.Where(r => r.Mode == nameof(AnalysisMode.DescriptionOnly)).ToList();
        var modeBRuns = allRuns.Where(r => r.Mode == nameof(AnalysisMode.WithIncidents)).ToList();
        var modeCRuns = allRuns.Where(r => r.Mode == nameof(AnalysisMode.Full)).ToList();

        EvalModeMetrics[] summaries =
        [
            EvalMetricsCalculator.Compute("A_DescriptionOnly_Raw", modeARuns, usePostValidation: false),
            EvalMetricsCalculator.Compute("B_WithIncidents_Raw", modeBRuns, usePostValidation: false),
            EvalMetricsCalculator.Compute("C_Full_Raw", modeCRuns, usePostValidation: false),
            EvalMetricsCalculator.Compute("C_Full_Validated", modeCRuns, usePostValidation: true)
        ];

        var report = new EvalRunReport(
            Split: split,
            Model: chatModel,
            ModelDigest: modelDigest,
            OllamaVersion: ollamaVersion,
            RepetitionsPerCase: repetitions,
            StartedAtUtc: startedAt,
            CompletedAtUtc: completedAt,
            ParametersSummary: "temperature=0, seed=42, maxOutputTokens=768, searchMode=vector, topIncidents=5, maxDiagnostics=4",
            Summaries: summaries,
            Runs: allRuns);

        DatasetLoader.SaveJson(outPath, report);
        Console.WriteLine($"Saved evaluation report to {outPath}");
        foreach (var s in summaries)
        {
            Console.WriteLine(
                $"{s.Label,-24} cause@1={s.CauseAt1Hits}/{s.KnownCauseRuns} ({s.CauseAt1Rate:P1}) cause@3={s.CauseAt3Hits}/{s.KnownCauseRuns} ({s.CauseAt3Rate:P1}) unk={s.UnknownCorrect}/{s.ExpectedUnknownRuns} cite={s.ValidCitationsCount}/{s.TotalHypothesesCitations} p50={s.LatencyP50Ms:F0}ms p95={s.LatencyP95Ms:F0}ms");
        }

        return 0;
    }

    private static async Task<string> FetchOllamaVersionAsync(string ollamaUrl)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        var json = await http.GetStringAsync(ollamaUrl.TrimEnd('/') + "/api/version");
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.GetProperty("version").GetString() ?? "unknown";
    }

    private static async Task<string> FetchOllamaDigestAsync(string ollamaUrl, string modelName)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        var json = await http.GetStringAsync(ollamaUrl.TrimEnd('/') + "/api/tags");
        using var doc = JsonDocument.Parse(json);
        foreach (var m in doc.RootElement.GetProperty("models").EnumerateArray())
        {
            var name = m.GetProperty("name").GetString() ?? string.Empty;
            if (name.StartsWith(modelName, StringComparison.OrdinalIgnoreCase))
            {
                return m.GetProperty("digest").GetString() ?? "unknown";
            }
        }
        return "unknown";
    }
}
