namespace IncidentCopilot.Core.Retrieval;

public sealed record FusedRank(
    string Id,
    double Score,
    IReadOnlyList<string> MatchedBy);

public static class RankFusion
{
    public const int DefaultK = 60;

    public static IReadOnlyList<FusedRank> Reciprocal(
        IReadOnlyList<string> textRankedIds,
        IReadOnlyList<string> vectorRankedIds,
        int top,
        int k = DefaultK)
    {
        if (top <= 0)
        {
            return [];
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(k);

        var scores = new Dictionary<string, double>(StringComparer.Ordinal);
        var sources = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

        AddRankedList(textRankedIds, "text", k, scores, sources);
        AddRankedList(vectorRankedIds, "vector", k, scores, sources);

        return scores
            .Select(pair => new FusedRank(
                pair.Key,
                pair.Value,
                sources[pair.Key].OrderBy(s => s, StringComparer.Ordinal).ToList()))
            .OrderByDescending(r => r.Score)
            .ThenBy(r => r.Id, StringComparer.Ordinal)
            .Take(top)
            .ToList();
    }

    private static void AddRankedList(
        IReadOnlyList<string> rankedIds,
        string sourceName,
        int k,
        Dictionary<string, double> scores,
        Dictionary<string, HashSet<string>> sources)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var rank = 1;
        foreach (var id in rankedIds)
        {
            if (string.IsNullOrWhiteSpace(id) || !seen.Add(id))
            {
                continue;
            }

            var contribution = 1.0 / (k + rank);
            scores[id] = scores.TryGetValue(id, out var existing) ? existing + contribution : contribution;

            if (!sources.TryGetValue(id, out var set))
            {
                set = new HashSet<string>(StringComparer.Ordinal);
                sources[id] = set;
            }
            set.Add(sourceName);
            rank++;
        }
    }
}
