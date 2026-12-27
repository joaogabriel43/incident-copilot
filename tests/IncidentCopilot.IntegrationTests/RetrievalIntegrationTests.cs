using System.Text.Json;
using IncidentCopilot.Core.Retrieval;
using IncidentCopilot.Infrastructure.Retrieval;
using Xunit;

namespace IncidentCopilot.IntegrationTests;

[Collection("SqlServer")]
public sealed class RetrievalIntegrationTests(SqlServerFixture fixture)
{
    [Fact]
    public async Task Native_sql_server_vector_search_matches_committed_benchmark_results()
    {
        var ct = TestContext.Current.CancellationToken;
        var repoRoot = DatasetLoader.FindRepoRoot();
        var incidents = DatasetLoader.LoadIncidents(repoRoot);
        var queries = DatasetLoader.LoadRetrievalQueries(repoRoot);
        var incEmbeds = DatasetLoader.LoadIncidentEmbeddings(repoRoot);
        var qEmbeds = DatasetLoader.LoadQueryEmbeddings(repoRoot);
        var qVecById = qEmbeds.Items.ToDictionary(i => i.Id, i => i.Vector, StringComparer.Ordinal);

        await using (var db = fixture.CreateCopilotDbContext())
        {
            await HybridIncidentSearch.SeedIncidentsAsync(db, incidents, incEmbeds, ct);
        }

        var search = new HybridIncidentSearch(fixture.CreateCopilotDbContext, new DeterministicFakeEmbeddingGenerator());

        var benchmarkJson = await File.ReadAllTextAsync(Path.Combine(repoRoot, "docs", "results", "retrieval.json"), ct);
        using var doc = JsonDocument.Parse(benchmarkJson);
        var expectedByMode = doc.RootElement.GetProperty("modes").EnumerateArray()
            .ToDictionary(
                m => m.GetProperty("Mode").GetString()!,
                m => (
                    Hits: m.GetProperty("HitsAt5").GetInt32(),
                    Recall: m.GetProperty("RecallAt5").GetDouble(),
                    Mrr: m.GetProperty("Mrr").GetDouble()));

        foreach (var mode in new[] { "text", "vector", "hybrid" })
        {
            var perQuery = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
            foreach (var q in queries)
            {
                var hits = await search.SearchWithVectorAsync(q.Query, qVecById[q.Id], mode, 5, ct);
                perQuery[q.Id] = hits.Select(h => h.Id).ToList();
            }

            var actual = RetrievalMetrics.Evaluate(mode, queries, q => perQuery[q.Id]);
            var expected = expectedByMode[mode];

            Assert.Equal(expected.Hits, actual.HitsAt5);
            Assert.Equal(expected.Recall, actual.RecallAt5, precision: 6);
            Assert.Equal(expected.Mrr, actual.Mrr, precision: 6);
        }

        // Verify minCosineSimilarity cutoff returns 0 hits (never falls back below cutoff).
        var strictSearch = new HybridIncidentSearch(
            fixture.CreateCopilotDbContext,
            new DeterministicFakeEmbeddingGenerator(),
            defaultMode: "vector",
            minCosineSimilarity: 0.9999);
        var zeroHits = await strictSearch.SearchWithVectorAsync(queries[0].Query, qVecById[queries[0].Id], "vector", 5, ct);
        Assert.Empty(zeroHits);
    }
}
