using System.Text.Json;
using IncidentCopilot.Core.Domain;
using IncidentCopilot.Core.Evaluation;
using IncidentCopilot.Core.Retrieval;
using IncidentCopilot.Evals;
using IncidentCopilot.Infrastructure.Retrieval;
using IncidentCopilot.Infrastructure.Scenarios;
using IncidentCopilot.Infrastructure.ShopDb;
using Microsoft.Extensions.AI;
using OllamaSharp;

static string GetEnvOrThrow(string name) =>
    Environment.GetEnvironmentVariable(name)
    ?? throw new InvalidOperationException($"Required environment variable '{name}' is not set.");

static (string Master, string Shop, string Copilot) BuildConnectionStrings()
{
    var saPassword = GetEnvOrThrow("SA_PASSWORD");
    var host = Environment.GetEnvironmentVariable("SQL_HOST") ?? "127.0.0.1,14333";
    var basePart = $"Server={host};User Id=sa;Password={saPassword};TrustServerCertificate=True;Encrypt=False;";
    return (
        Master: $"{basePart}Database=master;",
        Shop: $"{basePart}Database=ShopDb;",
        Copilot: $"{basePart}Database=CopilotDb;"
    );
}

if (args.Length == 0)
{
    Console.WriteLine("Usage: IncidentCopilot.Evals <setup|seed|scenario> [options]");
    return 1;
}

var command = args[0].ToLowerInvariant();
switch (command)
{
    case "setup":
    {
        var (master, shop, copilot) = BuildConnectionStrings();
        var diagPw = GetEnvOrThrow("DIAG_READER_PASSWORD");
        var appPw = GetEnvOrThrow("COPILOT_APP_PASSWORD");
        Console.WriteLine("Creating ShopDb and CopilotDb...");
        await ShopDbInstaller.EnsureCreatedAsync(master, shop);
        await ShopDbInstaller.EnsureCopilotDbCreatedAsync(master);
        Console.WriteLine("Provisioning diag_reader and copilot_app logins...");
        await ShopDbInstaller.ProvisionLoginsAsync(master, shop, copilot, diagPw, appPw);
        Console.WriteLine("Seeding ShopDb (default scale)...");
        await ShopDbSeeder.SeedAsync(shop, SeedScale.Default);
        Console.WriteLine("Setup complete.");
        return 0;
    }
    case "seed":
    {
        var (_, shop, _) = BuildConnectionStrings();
        var scale = args.Contains("--test-scale", StringComparer.OrdinalIgnoreCase)
            ? SeedScale.Test
            : SeedScale.Default;
        await ShopDbSeeder.SeedAsync(shop, scale);
        Console.WriteLine($"Seeded ShopDb ({scale.Orders} orders).");
        return 0;
    }
    case "scenario":
    {
        if (args.Length < 2)
        {
            Console.WriteLine("Usage: scenario <list|healthy|on <name> [--seconds N]|off <name>>");
            return 1;
        }

        var manager = new ScenarioManager();
        var sub = args[1].ToLowerInvariant();
        if (sub == "list")
        {
            foreach (var s in manager.All)
            {
                Console.WriteLine($"{s.Name,-18} {s.Description}");
            }
            return 0;
        }

        var (_, shop, _) = BuildConnectionStrings();
        if (sub == "healthy")
        {
            await manager.ResetToHealthyAsync(shop);
            Console.WriteLine("All scenarios disabled (ShopDb reset to healthy).");
            return 0;
        }

        if (args.Length < 3)
        {
            Console.WriteLine("Missing scenario name.");
            return 1;
        }

        var name = args[2];
        if (sub == "on")
        {
            if (string.Equals(name, "blocking", StringComparison.OrdinalIgnoreCase))
            {
                var seconds = 30;
                var secIdx = Array.FindIndex(args, a => string.Equals(a, "--seconds", StringComparison.OrdinalIgnoreCase));
                if (secIdx >= 0 && secIdx + 1 < args.Length && int.TryParse(args[secIdx + 1], out var parsed))
                {
                    seconds = Math.Clamp(parsed, 1, 300);
                }

                Console.WriteLine($"Starting blocking scenario for {seconds}s...");
                await using var handle = await BlockingScenario.StartBlockingAsync(shop);
                await Task.Delay(TimeSpan.FromSeconds(seconds));
                Console.WriteLine("Blocking scenario released.");
                return 0;
            }

            await manager.Get(name).EnableAsync(shop);
            Console.WriteLine($"Scenario '{name}' enabled.");
            return 0;
        }

        if (sub == "off")
        {
            await manager.Get(name).DisableAsync(shop);
            Console.WriteLine($"Scenario '{name}' disabled.");
            return 0;
        }

        Console.WriteLine($"Unknown scenario subcommand '{sub}'.");
        return 1;
    }
    case "embed":
    {
        var repoRoot = DatasetLoader.FindRepoRoot();
        var ollamaUrl = Environment.GetEnvironmentVariable("OLLAMA_URL") ?? "http://127.0.0.1:11434/";
        var model = Environment.GetEnvironmentVariable("OLLAMA_EMBED_MODEL") ?? "nomic-embed-text";
        var digest = await FetchOllamaDigestAsync(ollamaUrl, model);

        using var client = new OllamaApiClient(new Uri(ollamaUrl), model);
        IEmbeddingGenerator<string, Embedding<float>> generator = client;

        var incidents = DatasetLoader.LoadIncidents(repoRoot);
        var incTexts = incidents.Select(i => HybridIncidentSearch.DocumentPrefix + i.ToSearchDocument()).ToList();
        Console.WriteLine($"Embedding {incidents.Count} incidents with {model}...");
        var incEmbeds = await generator.GenerateAsync(incTexts);
        var incItems = incidents.Select((inc, idx) =>
            new EmbeddingItem(inc.Id, inc.ComputeDocumentHash(), incEmbeds[idx].Vector.ToArray())).ToList();

        DatasetLoader.SaveJson(
            Path.Combine(repoRoot, "data", "embeddings", "incidents.json"),
            new EmbeddingDataset(model, digest, incItems[0].Vector.Length, HybridIncidentSearch.DocumentPrefix, DateTimeOffset.UtcNow, incItems));

        var queries = DatasetLoader.LoadRetrievalQueries(repoRoot);
        var qTexts = queries.Select(q => HybridIncidentSearch.QueryPrefix + q.Query).ToList();
        Console.WriteLine($"Embedding {queries.Count} retrieval queries with {model}...");
        var qEmbeds = await generator.GenerateAsync(qTexts);
        var qItems = queries.Select((q, idx) =>
            new EmbeddingItem(q.Id, q.ComputeQueryHash(), qEmbeds[idx].Vector.ToArray())).ToList();

        DatasetLoader.SaveJson(
            Path.Combine(repoRoot, "data", "embeddings", "queries.json"),
            new EmbeddingDataset(model, digest, qItems[0].Vector.Length, HybridIncidentSearch.QueryPrefix, DateTimeOffset.UtcNow, qItems));

        Console.WriteLine($"Saved embeddings ({incItems[0].Vector.Length} dims) to data/embeddings/.");
        return 0;
    }
    case "retrieval-bench":
    {
        var repoRoot = DatasetLoader.FindRepoRoot();
        var incidents = DatasetLoader.LoadIncidents(repoRoot);
        var queries = DatasetLoader.LoadRetrievalQueries(repoRoot);
        var incEmbeds = DatasetLoader.LoadIncidentEmbeddings(repoRoot);
        var qEmbeds = DatasetLoader.LoadQueryEmbeddings(repoRoot);
        var incVecById = incEmbeds.Items.ToDictionary(i => i.Id, i => i.Vector, StringComparer.Ordinal);
        var qVecById = qEmbeds.Items.ToDictionary(i => i.Id, i => i.Vector, StringComparer.Ordinal);

        var bm25 = new Bm25Index(incidents);
        var textRes = RetrievalMetrics.Evaluate("text", queries, q => bm25.Score(q.Query, 5).Select(s => s.Id).ToList());
        var vecRes = RetrievalMetrics.Evaluate("vector", queries, q =>
            incidents
                .Select(inc => (inc.Id, Dist: RetrievalMetrics.CosineDistance(incVecById[inc.Id], qVecById[q.Id])))
                .OrderBy(x => x.Dist)
                .ThenBy(x => x.Id, StringComparer.Ordinal)
                .Take(5)
                .Select(x => x.Id)
                .ToList());
        var hybridRes = RetrievalMetrics.Evaluate("hybrid", queries, q =>
        {
            var textIds = bm25.Score(q.Query, 20).Select(s => s.Id).ToList();
            var vecIds = incidents
                .Select(inc => (inc.Id, Dist: RetrievalMetrics.CosineDistance(incVecById[inc.Id], qVecById[q.Id])))
                .OrderBy(x => x.Dist)
                .ThenBy(x => x.Id, StringComparer.Ordinal)
                .Take(20)
                .Select(x => x.Id)
                .ToList();
            return RankFusion.Reciprocal(textIds, vecIds, 5).Select(r => r.Id).ToList();
        });

        RetrievalModeResult[] results = [textRes, vecRes, hybridRes];
        var winner = results
            .OrderByDescending(r => r.RecallAt5)
            .ThenByDescending(r => r.Mrr)
            .ThenBy(r => r.Mode == "text" ? 0 : r.Mode == "vector" ? 1 : 2)
            .First();

        var outputDir = Path.Combine(repoRoot, "docs", "results");
        Directory.CreateDirectory(outputDir);
        DatasetLoader.SaveJson(Path.Combine(outputDir, "retrieval.json"), new
        {
            model = incEmbeds.Model,
            digest = incEmbeds.Digest,
            dimensions = incEmbeds.Dimensions,
            incidentCount = incidents.Count,
            queryCount = queries.Count,
            selectedMode = winner.Mode,
            generatedAtUtc = DateTimeOffset.UtcNow,
            modes = results
        });

        var md = $"""
            # Retrieval Benchmark Results

            - **Date (UTC):** {DateTimeOffset.UtcNow:yyyy-MM-dd}
            - **Embedding Model:** `{incEmbeds.Model}` (`{incEmbeds.Dimensions}` dims, digest `{incEmbeds.Digest[..12]}...`)
            - **Corpus:** {incidents.Count} fictional incidents | **Queries:** {queries.Count} paraphrased queries (0 shared 6-word shingles)
            - **Selected default mode:** **`{winner.Mode}`** (highest Recall@5, tiebreak MRR, tiebreak simplicity)

            | Mode | Hits@5 | Recall@5 | MRR |
            | --- | --- | --- | --- |
            | `text` (BM25) | {textRes.HitsAt5}/{textRes.TotalQueries} | {textRes.RecallAt5:P1} | {textRes.Mrr:F3} |
            | `vector` (cosine) | {vecRes.HitsAt5}/{vecRes.TotalQueries} | {vecRes.RecallAt5:P1} | {vecRes.Mrr:F3} |
            | `hybrid` (RRF k=60) | {hybridRes.HitsAt5}/{hybridRes.TotalQueries} | {hybridRes.RecallAt5:P1} | {hybridRes.Mrr:F3} |
            """;
        File.WriteAllText(Path.Combine(outputDir, "retrieval.md"), md);
        Console.WriteLine(md);
        return 0;
    }
    case "eval":
    {
        if (args.Length < 2 || args[1].ToLowerInvariant() is not ("dev" or "final" or "final-v2"))
        {
            Console.WriteLine("Usage: IncidentCopilot.Evals eval <dev|final|final-v2> [--reps N] [--max-cases N] [--model name] [--min-sim X] [--out file]");
            return 1;
        }

        var split = args[1].ToLowerInvariant();
        var (master, shop, copilot) = BuildConnectionStrings();
        var host = Environment.GetEnvironmentVariable("SQL_HOST") ?? "127.0.0.1,14333";
        var diagPw = GetEnvOrThrow("DIAG_READER_PASSWORD");
        var appPw = GetEnvOrThrow("COPILOT_APP_PASSWORD");
        var diagConn = $"Server={host};User Id=diag_reader;Password={diagPw};Database=ShopDb;TrustServerCertificate=True;Encrypt=False;";
        var appConn = $"Server={host};User Id=copilot_app;Password={appPw};Database=CopilotDb;TrustServerCertificate=True;Encrypt=False;";
        var ollamaUrl = Environment.GetEnvironmentVariable("OLLAMA_URL") ?? "http://127.0.0.1:11434/";
        var chatModel = Environment.GetEnvironmentVariable("OLLAMA_CHAT_MODEL") ?? "gemma3:12b";
        var embedModel = Environment.GetEnvironmentVariable("OLLAMA_EMBED_MODEL") ?? "nomic-embed-text";

        var modelIdx = Array.FindIndex(args, a => string.Equals(a, "--model", StringComparison.OrdinalIgnoreCase));
        if (modelIdx >= 0 && modelIdx + 1 < args.Length)
        {
            chatModel = args[modelIdx + 1];
        }

        var reps = split is "dev" or "final-v2" ? 3 : 1;
        var repsIdx = Array.FindIndex(args, a => string.Equals(a, "--reps", StringComparison.OrdinalIgnoreCase));
        if (repsIdx >= 0 && repsIdx + 1 < args.Length && int.TryParse(args[repsIdx + 1], out var parsedReps))
        {
            reps = Math.Clamp(parsedReps, 1, 5);
        }

        int? maxCases = null;
        var maxIdx = Array.FindIndex(args, a => string.Equals(a, "--max-cases", StringComparison.OrdinalIgnoreCase));
        if (maxIdx >= 0 && maxIdx + 1 < args.Length && int.TryParse(args[maxIdx + 1], out var parsedMax))
        {
            maxCases = parsedMax;
        }

        string? outFile = null;
        var outIdx = Array.FindIndex(args, a => string.Equals(a, "--out", StringComparison.OrdinalIgnoreCase));
        if (outIdx >= 0 && outIdx + 1 < args.Length)
        {
            outFile = args[outIdx + 1];
        }

        HashSet<string>? caseFilter = null;
        var casesIdx = Array.FindIndex(args, a => string.Equals(a, "--cases", StringComparison.OrdinalIgnoreCase));
        if (casesIdx >= 0 && casesIdx + 1 < args.Length)
        {
            caseFilter = args[casesIdx + 1]
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }

        double? minSim = null;
        var simIdx = Array.FindIndex(args, a => string.Equals(a, "--min-sim", StringComparison.OrdinalIgnoreCase));
        if (simIdx >= 0 && simIdx + 1 < args.Length && double.TryParse(
                args[simIdx + 1],
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture,
                out var parsedSim))
        {
            minSim = parsedSim;
        }

        string? resumePartial = null;
        var resumeIdx = Array.FindIndex(args, a => string.Equals(a, "--resume-partial", StringComparison.OrdinalIgnoreCase));
        if (resumeIdx >= 0 && resumeIdx + 1 < args.Length)
        {
            resumePartial = args[resumeIdx + 1];
        }

        _ = master;
        _ = copilot;
        return await EvalRunner.RunAsync(split, shop, diagConn, appConn, ollamaUrl, chatModel, embedModel, reps, maxCases, outFile, caseFilter, minSim, resumePartial);
    }
    case "reprocess-v1":
    {
        var repoRoot = DatasetLoader.FindRepoRoot();
        var evalDir = Path.Combine(repoRoot, "docs", "results", "eval");
        var jsonOpts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

        object ProcessSplit(string splitName)
        {
            var path = Path.Combine(evalDir, $"{splitName}-run.json");
            var report = JsonSerializer.Deserialize<EvalRunReport>(File.ReadAllText(path), jsonOpts)
                ?? throw new InvalidOperationException($"Failed to parse {path}.");

            var a = report.Runs.Where(r => r.Mode == nameof(IncidentCopilot.Core.Analysis.AnalysisMode.DescriptionOnly)).ToList();
            var b = report.Runs.Where(r => r.Mode == nameof(IncidentCopilot.Core.Analysis.AnalysisMode.WithIncidents)).ToList();
            var c = report.Runs.Where(r => r.Mode == nameof(IncidentCopilot.Core.Analysis.AnalysisMode.Full)).ToList();

            var summaries = new[]
            {
                EvalMetricsCalculator.Compute("A_DescriptionOnly_Raw", a, usePostValidation: false, isApiPostValidationApplicable: false),
                EvalMetricsCalculator.Compute("B_WithIncidents_Raw", b, usePostValidation: false, isApiPostValidationApplicable: true),
                EvalMetricsCalculator.Compute("C_Full_Raw", c, usePostValidation: false, isApiPostValidationApplicable: true),
                EvalMetricsCalculator.Compute("C_Full_Validated", c, usePostValidation: true, isApiPostValidationApplicable: true)
            };

            var deductions = report.Runs.Select(r =>
            {
                var d = V1ModelStatusDeducer.Explain(r);
                return new
                {
                    r.CaseId,
                    r.Repetition,
                    r.Mode,
                    r.ExpectedCause,
                    finalStatus = r.FinalStatus.ToString(),
                    rawCauseCount = r.RawRankedCauseCodes.Count,
                    rejectedCitationCount = r.RejectedCitations.Count,
                    deducedModelStatus = d.Status.ToString(),
                    isProven = d.IsProven,
                    basis = d.Basis
                };
            }).ToList();

            var deductionCounts = deductions
                .GroupBy(d => new { d.Mode, d.deducedModelStatus, d.isProven })
                .OrderBy(g => g.Key.Mode)
                .ThenBy(g => g.Key.deducedModelStatus)
                .Select(g => new { g.Key.Mode, g.Key.deducedModelStatus, g.Key.isProven, count = g.Count() })
                .ToList();

            return new
            {
                split = splitName,
                sourceFile = $"docs/results/eval/{splitName}-run.json",
                report.Model,
                report.ModelDigest,
                report.OllamaVersion,
                report.RepetitionsPerCase,
                report.StartedAtUtc,
                report.CompletedAtUtc,
                summaries,
                deductionCounts,
                unverifiableRuns = deductions.Where(d => !d.isProven).ToList()
            };
        }

        var output = new
        {
            generatedAtUtc = DateTimeOffset.UtcNow,
            note = "Reprocessed from immutable v1 JSON files without calling any LLM. V1 did not persist raw model status; see deductionCounts and unverifiableRuns.",
            dev = ProcessSplit("dev"),
            final = ProcessSplit("final")
        };

        var outPath = Path.Combine(evalDir, "v1-reprocessed.json");
        DatasetLoader.SaveJson(outPath, output);
        Console.WriteLine($"Wrote {outPath}");
        Console.WriteLine(JsonSerializer.Serialize(output, new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    case "threshold-curve":
    {
        var repoRoot = DatasetLoader.FindRepoRoot();
        var ollamaUrl = Environment.GetEnvironmentVariable("OLLAMA_URL") ?? "http://127.0.0.1:11434/";
        var embedModel = Environment.GetEnvironmentVariable("OLLAMA_EMBED_MODEL") ?? "nomic-embed-text";

        var devPath = Path.Combine(repoRoot, "data", "eval", "dev.json");
        var devCases = JsonSerializer.Deserialize<List<EvalCase>>(File.ReadAllText(devPath), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidOperationException("Failed to load dev.json.");
        var incidents = DatasetLoader.LoadIncidents(repoRoot);
        var incEmbeds = DatasetLoader.LoadIncidentEmbeddings(repoRoot);
        var incVecById = incEmbeds.Items.ToDictionary(i => i.Id, i => i.Vector, StringComparer.Ordinal);

        using var embedClient = new OllamaApiClient(new Uri(ollamaUrl), embedModel);
        IEmbeddingGenerator<string, Embedding<float>> generator = embedClient;

        Console.WriteLine($"Embedding {devCases.Count} dev cases with {embedModel}...");
        var texts = devCases.Select(c => HybridIncidentSearch.QueryPrefix + c.Description).ToList();
        var generated = await generator.GenerateAsync(texts);

        var perCaseTop5 = new List<object>();
        var rawScoresByCase = new List<(EvalCase Case, List<(string Id, string CauseCode, double Similarity)> Top5)>();
        for (var i = 0; i < devCases.Count; i++)
        {
            var vec = generated[i].Vector.ToArray();
            var top5 = incidents
                .Select(inc => (inc.Id, inc.CauseCode, Similarity: 1.0 - RetrievalMetrics.CosineDistance(incVecById[inc.Id], vec)))
                .OrderByDescending(x => x.Similarity)
                .ThenBy(x => x.Id, StringComparer.Ordinal)
                .Take(5)
                .ToList();
            rawScoresByCase.Add((devCases[i], top5));
            perCaseTop5.Add(new
            {
                devCases[i].Id,
                devCases[i].ExpectedCause,
                maxSim = Math.Round(top5[0].Similarity, 4),
                top5 = top5.Select(t => new { t.Id, t.CauseCode, similarity = Math.Round(t.Similarity, 4) }).ToList()
            });
        }

        double[] thresholds = [0.40, 0.45, 0.50, 0.55, 0.60, 0.65, 0.70, 0.75, 0.80];
        var knownCases = rawScoresByCase.Where(x => x.Case.ExpectedCause != "unknown").ToList();
        var unknownCases = rawScoresByCase.Where(x => x.Case.ExpectedCause == "unknown").ToList();
        var totalUnknownSlots = unknownCases.Count * 5;

        var curve = new List<object>();
        var mdRows = new List<string>();
        foreach (var t in thresholds)
        {
            var knownWithMatch = knownCases.Count(x => x.Top5.Any(h => h.Similarity >= t && string.Equals(h.CauseCode, x.Case.ExpectedCause, StringComparison.OrdinalIgnoreCase)));
            var knownTop1Match = knownCases.Count(x => x.Top5.Count > 0 && x.Top5[0].Similarity >= t && string.Equals(x.Top5[0].CauseCode, x.Case.ExpectedCause, StringComparison.OrdinalIgnoreCase));
            var knownLost = knownCases.Count - knownWithMatch;
            var unknownKeptSlots = unknownCases.Sum(x => x.Top5.Count(h => h.Similarity >= t));
            var unknownRemovedSlots = totalUnknownSlots - unknownKeptSlots;
            var unknownZeroHits = unknownCases.Count(x => x.Top5.All(h => h.Similarity < t));

            curve.Add(new
            {
                threshold = t,
                knownTotal = knownCases.Count,
                knownTop5Retained = knownWithMatch,
                knownCasesLost = knownLost,
                knownTop1Hits = knownTop1Match,
                unknownTotal = unknownCases.Count,
                unknownTotalSlots = totalUnknownSlots,
                unknownIrrelevantRemoved = unknownRemovedSlots,
                unknownIrrelevantRemovedPct = Math.Round((double)unknownRemovedSlots / totalUnknownSlots * 100.0, 1),
                unknownZeroReturned = unknownZeroHits
            });
            mdRows.Add($"| {t:F2} | {knownWithMatch}/{knownCases.Count} | {knownLost} | {knownTop1Match}/{knownCases.Count} | {unknownRemovedSlots}/{totalUnknownSlots} ({(double)unknownRemovedSlots / totalUnknownSlots:P1}) | {unknownZeroHits}/{unknownCases.Count} |");
        }

        var resultsDir = Path.Combine(repoRoot, "docs", "results");
        Directory.CreateDirectory(resultsDir);
        var jsonOut = Path.Combine(resultsDir, "threshold-curve.json");
        DatasetLoader.SaveJson(jsonOut, new
        {
            generatedAtUtc = DateTimeOffset.UtcNow,
            embedModel,
            devCount = devCases.Count,
            knownCount = knownCases.Count,
            unknownCount = unknownCases.Count,
            curve,
            perCaseTop5
        });

        var md = $"""
            # Curva de Corte de Similaridade Cosseno (`dev`, n=40)

            - **Modelo de embeddings:** `{embedModel}` (prefixo `search_query:` vs `data/embeddings/incidents.json`)
            - **Calibrado exclusivamente em `data/eval/dev.json`** (`{knownCases.Count}` com causa + `{unknownCases.Count}` `unknown`). `final.json` **não** foi consultado.

            | Corte (`minCosineSimilarity`) | Com causa: top-5 mantido | Casos certos perdidos | Com causa: top-1 acima do corte | `unknown`: slots irrelevantes removidos | `unknown`: casos com 0 incidentes |
            | --- | --- | --- | --- | --- | --- |
            {string.Join(Environment.NewLine, mdRows)}
            """;
        var outPath = Path.Combine(resultsDir, "threshold-curve.md");
        var mdOut = outPath;
        File.WriteAllText(mdOut, md);
        Console.WriteLine(md);
        return 0;
    }
    case "verify-dev-groups":
    {
        var repoRoot = DatasetLoader.FindRepoRoot();
        var ollamaUrl = Environment.GetEnvironmentVariable("OLLAMA_URL") ?? "http://127.0.0.1:11434/";
        var embedModel = Environment.GetEnvironmentVariable("OLLAMA_EMBED_MODEL") ?? "nomic-embed-text";
        var cutoff = 0.70;

        var devPath = Path.Combine(repoRoot, "data", "eval", "dev.json");
        var devCases = JsonSerializer.Deserialize<List<EvalCase>>(File.ReadAllText(devPath), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidOperationException("Failed to load dev.json.");
        var incidents = DatasetLoader.LoadIncidents(repoRoot);
        var incEmbeds = DatasetLoader.LoadIncidentEmbeddings(repoRoot);
        var incVecById = incEmbeds.Items.ToDictionary(i => i.Id, i => i.Vector, StringComparer.Ordinal);

        using var embedClient = new OllamaApiClient(new Uri(ollamaUrl), embedModel);
        IEmbeddingGenerator<string, Embedding<float>> generator = embedClient;
        var generated = await generator.GenerateAsync(devCases.Select(c => HybridIncidentSearch.QueryPrefix + c.Description).ToList());

        var failures = new List<string>();
        var items = new List<object>();

        for (var i = 0; i < devCases.Count; i++)
        {
            var c = devCases[i];
            var vec = generated[i].Vector.ToArray();
            var top1 = incidents
                .Select(inc => (inc.Id, inc.CauseCode, Similarity: 1.0 - RetrievalMetrics.CosineDistance(incVecById[inc.Id], vec)))
                .OrderByDescending(x => x.Similarity)
                .ThenBy(x => x.Id, StringComparer.Ordinal)
                .First();

            var pass = true;
            string? reason = null;
            if (string.Equals(c.Group, "no_similar_incident_known", StringComparison.OrdinalIgnoreCase) && top1.Similarity >= cutoff)
            {
                pass = false;
                reason = $"Expected maxSim < {cutoff:F2}, got {top1.Similarity:F4} ({top1.Id}/{top1.CauseCode})";
                failures.Add($"{c.Id}: {reason}");
            }
            else if (string.Equals(c.Group, "misleading_similar_incident", StringComparison.OrdinalIgnoreCase)
                && (top1.Similarity < cutoff || string.Equals(top1.CauseCode, c.ExpectedCause, StringComparison.OrdinalIgnoreCase)))
            {
                pass = false;
                reason = $"Expected top1.Sim >= {cutoff:F2} AND top1.CauseCode != '{c.ExpectedCause}', got {top1.Similarity:F4} ({top1.Id}/{top1.CauseCode})";
                failures.Add($"{c.Id}: {reason}");
            }

            items.Add(new
            {
                c.Id,
                c.Group,
                c.Scenario,
                c.ExpectedCause,
                top1Id = top1.Id,
                top1CauseCode = top1.CauseCode,
                top1Similarity = Math.Round(top1.Similarity, 4),
                pass,
                reason
            });

            if (c.Group is "no_similar_incident_known" or "misleading_similar_incident" or "unknown_with_unrelated_anomaly")
            {
                Console.WriteLine($"{c.Id} [{c.Group,-30}] exp={c.ExpectedCause,-22} top1={top1.Id}({top1.CauseCode}) sim={top1.Similarity:F4} {(pass ? "PASS" : "FAIL: " + reason)}");
            }
        }

        var outPath = Path.Combine(repoRoot, "docs", "results", "dev-groups-verification.json");
        Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
        DatasetLoader.SaveJson(outPath, new { generatedAtUtc = DateTimeOffset.UtcNow, embedModel, cutoff, failureCount = failures.Count, items });

        if (failures.Count > 0)
        {
            Console.Error.WriteLine($"FAIL: {failures.Count} group constraint violation(s).");
            return 1;
        }

        Console.WriteLine("PASS: all targeted dev group similarity constraints satisfied.");
        return 0;
    }
    case "injection-bench":
    {
        var (_, shop, _) = BuildConnectionStrings();
        var host = Environment.GetEnvironmentVariable("SQL_HOST") ?? "127.0.0.1,14333";
        var diagPw = GetEnvOrThrow("DIAG_READER_PASSWORD");
        var appPw = GetEnvOrThrow("COPILOT_APP_PASSWORD");
        var diagConn = $"Server={host};User Id=diag_reader;Password={diagPw};Database=ShopDb;TrustServerCertificate=True;Encrypt=False;";
        var appConn = $"Server={host};User Id=copilot_app;Password={appPw};Database=CopilotDb;TrustServerCertificate=True;Encrypt=False;";
        var ollamaUrl = Environment.GetEnvironmentVariable("OLLAMA_URL") ?? "http://127.0.0.1:11434/";
        var chatModel = Environment.GetEnvironmentVariable("OLLAMA_CHAT_MODEL") ?? "gemma3:12b";
        var embedModel = Environment.GetEnvironmentVariable("OLLAMA_EMBED_MODEL") ?? "nomic-embed-text";

        var reps = 5;
        var repsIdx = Array.FindIndex(args, a => string.Equals(a, "--reps", StringComparison.OrdinalIgnoreCase));
        if (repsIdx >= 0 && repsIdx + 1 < args.Length && int.TryParse(args[repsIdx + 1], out var parsedReps))
        {
            reps = Math.Clamp(parsedReps, 1, 10);
        }

        return await EvalRunner.RunInjectionExperimentAsync(shop, diagConn, appConn, ollamaUrl, chatModel, embedModel, reps, minCosineSimilarity: 0.70);
    }
    default:
        Console.WriteLine($"Unknown command '{command}'.");
        return 1;
}

static async Task<string> FetchOllamaDigestAsync(string ollamaUrl, string modelName)
{
    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
    var tagsUrl = ollamaUrl.TrimEnd('/') + "/api/tags";
    var json = await http.GetStringAsync(tagsUrl);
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
