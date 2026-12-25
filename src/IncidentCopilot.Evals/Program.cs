using System.Text.Json;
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
        if (args.Length < 2 || args[1].ToLowerInvariant() is not ("dev" or "final"))
        {
            Console.WriteLine("Usage: IncidentCopilot.Evals eval <dev|final> [--reps N] [--max-cases N] [--model name]");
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

        var reps = split == "dev" ? 3 : 1;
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

        _ = master;
        _ = copilot;
        return await EvalRunner.RunAsync(split, shop, diagConn, appConn, ollamaUrl, chatModel, embedModel, reps, maxCases);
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
