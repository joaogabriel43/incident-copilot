using System.Text.Json;
using IncidentCopilot.Core.Abstractions;
using IncidentCopilot.Core.Analysis;
using IncidentCopilot.Core.Contracts;
using IncidentCopilot.Core.Retrieval;
using IncidentCopilot.Infrastructure.Persistence;
using Microsoft.Data.SqlTypes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace IncidentCopilot.Infrastructure.Retrieval;

public sealed class HybridIncidentSearch(
    Func<CopilotDbContext> dbFactory,
    IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator,
    string defaultMode = "vector",
    double? minCosineSimilarity = null) : IIncidentSearch, IIncidentDetailsProvider
{
    public const string QueryPrefix = "search_query: ";
    public const string DocumentPrefix = "search_document: ";

    public static async Task SeedIncidentsAsync(
        CopilotDbContext db,
        IReadOnlyList<IncidentRecord> incidents,
        EmbeddingDataset embeddings,
        CancellationToken cancellationToken = default)
    {
        var vecById = embeddings.Items.ToDictionary(i => i.Id, i => i.Vector, StringComparer.Ordinal);
        var existingIds = await db.Incidents.Select(i => i.Id).ToListAsync(cancellationToken);
        var existingSet = new HashSet<string>(existingIds, StringComparer.Ordinal);

        foreach (var incident in incidents)
        {
            if (existingSet.Contains(incident.Id))
            {
                continue;
            }

            if (!vecById.TryGetValue(incident.Id, out var vector))
            {
                throw new InvalidOperationException($"Missing precomputed embedding for incident '{incident.Id}'.");
            }

            db.Incidents.Add(new IncidentEntity
            {
                Id = incident.Id,
                Title = incident.Title,
                Symptoms = incident.Symptoms,
                Cause = incident.Cause,
                CauseCode = incident.CauseCode,
                Resolution = incident.Resolution,
                TagsJson = JsonSerializer.Serialize(incident.Tags),
                RelatedDiagnosticsJson = JsonSerializer.Serialize(incident.RelatedDiagnostics),
                Embedding = new SqlVector<float>(vector)
            });
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    public Task<IReadOnlyList<SimilarIncidentResult>> SearchAsync(
        string query,
        string mode,
        int top,
        CancellationToken cancellationToken = default)
        => SearchInternalAsync(query, string.IsNullOrWhiteSpace(mode) ? defaultMode : mode, top, precomputedQueryVector: null, cancellationToken);

    public async Task<IReadOnlyList<SimilarIncidentResult>> SearchWithVectorAsync(
        string query,
        float[] queryVector,
        string mode,
        int top,
        CancellationToken cancellationToken = default)
        => await SearchInternalAsync(query, mode, top, queryVector, cancellationToken);

    public async Task<IReadOnlyList<IncidentRecord>> GetByIdsAsync(
        IReadOnlyList<string> ids,
        CancellationToken cancellationToken = default)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        await using var db = dbFactory();
        var entities = await db.Incidents
            .AsNoTracking()
            .Where(i => ids.Contains(i.Id))
            .ToListAsync(cancellationToken);

        return entities.Select(ToRecord).ToList();
    }

    private async Task<IReadOnlyList<SimilarIncidentResult>> SearchInternalAsync(
        string query,
        string mode,
        int top,
        float[]? precomputedQueryVector,
        CancellationToken cancellationToken)
    {
        var normalizedMode = mode.ToLowerInvariant();
        if (normalizedMode is not ("text" or "vector" or "hybrid"))
        {
            throw new ArgumentException($"Unsupported search mode '{mode}'. Use text, vector, or hybrid.", nameof(mode));
        }

        await using var db = dbFactory();
        var entities = await db.Incidents
            .AsNoTracking()
            .Select(e => new
            {
                e.Id,
                e.Title,
                e.Symptoms,
                e.Cause,
                e.CauseCode,
                e.Resolution,
                e.TagsJson,
                e.RelatedDiagnosticsJson
            })
            .ToListAsync(cancellationToken);

        var records = entities
            .Select(e => new IncidentRecord(
                e.Id,
                e.Title,
                e.Symptoms,
                e.Cause,
                e.CauseCode,
                e.Resolution,
                JsonSerializer.Deserialize<List<string>>(e.TagsJson) ?? [],
                JsonSerializer.Deserialize<List<string>>(e.RelatedDiagnosticsJson) ?? []))
            .ToDictionary(r => r.Id, StringComparer.Ordinal);

        if (normalizedMode == "text")
        {
            var bm25 = new Bm25Index(records.Values);
            return bm25.Score(query, top)
                .Select(s =>
                {
                    var rec = records[s.Id];
                    return new SimilarIncidentResult(rec.Id, rec.Title, rec.CauseCode, Math.Round(s.Score, 6), ["text"]);
                })
                .ToList();
        }

        var queryVec = precomputedQueryVector;
        if (queryVec is null)
        {
            try
            {
                var generated = await embeddingGenerator.GenerateAsync([QueryPrefix + query], cancellationToken: cancellationToken);
                queryVec = generated[0].Vector.ToArray();
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                throw new EmbeddingUnavailableException(ex);
            }
        }

        var sqlVector = new SqlVector<float>(queryVec);
        var candidateLimit = normalizedMode == "hybrid" ? Math.Max(top * 4, 20) : top;

        // Native SQL Server 2025 VECTOR_DISTANCE exact cosine search (GA).
        var vectorHits = await db.Incidents
            .AsNoTracking()
            .Select(e => new
            {
                e.Id,
                Distance = EF.Functions.VectorDistance("cosine", e.Embedding, sqlVector)
            })
            .OrderBy(x => x.Distance)
            .ThenBy(x => x.Id)
            .Take(candidateLimit)
            .ToListAsync(cancellationToken);

        if (normalizedMode == "vector")
        {
            return vectorHits
                .Take(top)
                .Select(h =>
                {
                    var rec = records[h.Id];
                    return new SimilarIncidentResult(rec.Id, rec.Title, rec.CauseCode, Math.Round(1.0 - h.Distance, 6), ["vector"]);
                })
                .Where(r => !minCosineSimilarity.HasValue || r.Score >= minCosineSimilarity.Value)
                .ToList();
        }

        var bm25Hybrid = new Bm25Index(records.Values);
        var textIds = bm25Hybrid.Score(query, candidateLimit).Select(s => s.Id).ToList();
        var vectorIds = vectorHits.Select(h => h.Id).ToList();

        return RankFusion.Reciprocal(textIds, vectorIds, top)
            .Select(f =>
            {
                var rec = records[f.Id];
                return new SimilarIncidentResult(rec.Id, rec.Title, rec.CauseCode, Math.Round(f.Score, 6), f.MatchedBy);
            })
            .ToList();
    }

    private static IncidentRecord ToRecord(IncidentEntity e) => new(
        e.Id,
        e.Title,
        e.Symptoms,
        e.Cause,
        e.CauseCode,
        e.Resolution,
        JsonSerializer.Deserialize<List<string>>(e.TagsJson) ?? [],
        JsonSerializer.Deserialize<List<string>>(e.RelatedDiagnosticsJson) ?? []);
}
