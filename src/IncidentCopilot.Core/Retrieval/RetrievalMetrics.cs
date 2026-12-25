namespace IncidentCopilot.Core.Retrieval;

public sealed record RetrievalModeResult(
    string Mode,
    int TotalQueries,
    int HitsAt5,
    double RecallAt5,
    double Mrr);

public static class RetrievalMetrics
{
    public static RetrievalModeResult Evaluate(
        string mode,
        IReadOnlyList<RetrievalBenchmarkQuery> queries,
        Func<RetrievalBenchmarkQuery, IReadOnlyList<string>> retrieveTop5)
    {
        var hits = 0;
        var mrrSum = 0.0;

        foreach (var query in queries)
        {
            var expected = new HashSet<string>(query.ExpectedIncidentIds, StringComparer.Ordinal);
            var ranked = retrieveTop5(query).Take(5).ToList();

            var firstRank = 0;
            for (var i = 0; i < ranked.Count; i++)
            {
                if (expected.Contains(ranked[i]))
                {
                    firstRank = i + 1;
                    break;
                }
            }

            if (firstRank > 0)
            {
                hits++;
                mrrSum += 1.0 / firstRank;
            }
        }

        var total = queries.Count;
        return new RetrievalModeResult(
            Mode: mode,
            TotalQueries: total,
            HitsAt5: hits,
            RecallAt5: total == 0 ? 0.0 : (double)hits / total,
            Mrr: total == 0 ? 0.0 : mrrSum / total);
    }

    public static double CosineDistance(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        if (a.Length != b.Length)
        {
            throw new ArgumentException("Vector dimensions must match.");
        }

        double dot = 0, normA = 0, normB = 0;
        for (var i = 0; i < a.Length; i++)
        {
            dot += a[i] * b[i];
            normA += a[i] * a[i];
            normB += b[i] * b[i];
        }

        var denom = Math.Sqrt(normA) * Math.Sqrt(normB);
        if (denom <= 0.0)
        {
            return 1.0;
        }

        return 1.0 - (dot / denom);
    }
}
