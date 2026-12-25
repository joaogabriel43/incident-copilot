using IncidentCopilot.Core.Diagnostics;
using IncidentCopilot.Core.Domain;
using IncidentCopilot.Core.Retrieval;
using IncidentCopilot.Infrastructure.Retrieval;
using Xunit;

namespace IncidentCopilot.UnitTests;

public class RetrievalUnitTests
{
    [Fact]
    public void Bm25_ranks_matching_incident_first_and_ignores_blank_queries()
    {
        var docs = new[]
        {
            new IncidentRecord("INC-0001", "Inventory lock blocking checkout", "LCK_M_X wait on Inventory", "open tx", "blocking", "rollback", ["lock"], ["DIAG-BLOCKING"]),
            new IncidentRecord("INC-0002", "Disk space full from audit bloat", "AuditEvents grew rapidly", "debug log", "table_growth", "purge", ["disk"], ["DIAG-TABLE-GROWTH"])
        };

        var index = new Bm25Index(docs);
        var hits = index.Score("inventory lock blocking", 5);
        Assert.NotEmpty(hits);
        Assert.Equal("INC-0001", hits[0].Id);
        Assert.True(hits[0].Score > 0);
        Assert.Empty(index.Score("   ", 5));
    }

    [Fact]
    public void RankFusion_combines_ranks_and_tracks_sources()
    {
        var fused = RankFusion.Reciprocal(
            ["INC-A", "INC-B", "INC-C"],
            ["INC-B", "INC-D"],
            top: 3,
            k: 60);

        Assert.Equal(3, fused.Count);
        Assert.Equal("INC-B", fused[0].Id);
        Assert.Equal(["text", "vector"], fused[0].MatchedBy);
        var expectedB = (1.0 / 62.0) + (1.0 / 61.0);
        Assert.Equal(expectedB, fused[0].Score, precision: 10);
    }

    [Fact]
    public void TextOverlap_detects_shared_normalized_shingles()
    {
        var shared = TextOverlap.SharedShingles(
            "One two three four five six seven",
            "prefix ONE, two; three four five six suffix",
            6);
        Assert.Single(shared);
        Assert.Equal("one two three four five six", shared[0]);

        var none = TextOverlap.SharedShingles("short text", "another short text", 6);
        Assert.Empty(none);
    }

    [Fact]
    public void Incidents_dataset_has_60_valid_unique_records()
    {
        var incidents = DatasetLoader.LoadIncidents();
        Assert.Equal(60, incidents.Count);
        Assert.Equal(60, incidents.Select(i => i.Id).Distinct(StringComparer.Ordinal).Count());

        var validDiags = DiagnosticCatalog.All.Select(d => d.Metadata.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var inc in incidents)
        {
            Assert.True(CauseCodeExtensions.TryParseSnakeCase(inc.CauseCode, out _), $"Invalid causeCode '{inc.CauseCode}' on {inc.Id}");
            foreach (var diag in inc.RelatedDiagnostics)
            {
                Assert.Contains(diag, validDiags);
            }
        }
    }

    [Fact]
    public void Retrieval_queries_share_no_6_word_shingles_with_incidents()
    {
        var incidents = DatasetLoader.LoadIncidents();
        var queries = DatasetLoader.LoadRetrievalQueries();
        var incidentIds = incidents.Select(i => i.Id).ToHashSet(StringComparer.Ordinal);

        Assert.Equal(30, queries.Count);
        foreach (var q in queries)
        {
            Assert.NotEmpty(q.ExpectedIncidentIds);
            foreach (var id in q.ExpectedIncidentIds)
            {
                Assert.Contains(id, incidentIds);
            }

            foreach (var inc in incidents)
            {
                var docText = $"{inc.Title} {inc.Symptoms} {inc.Cause} {inc.Resolution}";
                var shared = TextOverlap.SharedShingles(q.Query, docText, 6);
                Assert.True(shared.Count == 0, $"Query {q.Id} shares 6-word shingle(s) with {inc.Id}: {string.Join(" | ", shared)}");
            }
        }
    }

    [Fact]
    public void Committed_embedding_hashes_match_source_texts()
    {
        var incidents = DatasetLoader.LoadIncidents();
        var incEmbeds = DatasetLoader.LoadIncidentEmbeddings();
        var incHashById = incEmbeds.Items.ToDictionary(i => i.Id, i => i, StringComparer.Ordinal);

        Assert.Equal(768, incEmbeds.Dimensions);
        Assert.Equal(incidents.Count, incEmbeds.Items.Count);
        foreach (var inc in incidents)
        {
            Assert.True(incHashById.TryGetValue(inc.Id, out var item), $"Missing embedding for {inc.Id}");
            Assert.Equal(inc.ComputeDocumentHash(), item.TextSha256);
            Assert.Equal(768, item.Vector.Length);
        }

        var queries = DatasetLoader.LoadRetrievalQueries();
        var qEmbeds = DatasetLoader.LoadQueryEmbeddings();
        var qHashById = qEmbeds.Items.ToDictionary(i => i.Id, i => i, StringComparer.Ordinal);

        Assert.Equal(768, qEmbeds.Dimensions);
        Assert.Equal(queries.Count, qEmbeds.Items.Count);
        foreach (var q in queries)
        {
            Assert.True(qHashById.TryGetValue(q.Id, out var item), $"Missing embedding for {q.Id}");
            Assert.Equal(q.ComputeQueryHash(), item.TextSha256);
            Assert.Equal(768, item.Vector.Length);
        }
    }
}
