using System.Text.RegularExpressions;

namespace IncidentCopilot.Core.Retrieval;

public sealed record ScoredDocument(string Id, double Score);

public sealed partial class Bm25Index
{
    private const double K1 = 1.5;
    private const double B = 0.75;

    private readonly List<DocEntry> _docs;
    private readonly Dictionary<string, int> _docFrequency;
    private readonly double _avgDocLength;

    [GeneratedRegex(@"[a-z0-9]+", RegexOptions.IgnoreCase)]
    private static partial Regex TokenPattern();

    public Bm25Index(IEnumerable<IncidentRecord> incidents)
    {
        _docs = [];
        _docFrequency = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var incident in incidents)
        {
            var tokens = Tokenize(incident.ToLexicalText());
            var termCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var token in tokens)
            {
                termCounts[token] = termCounts.TryGetValue(token, out var c) ? c + 1 : 1;
            }

            foreach (var term in termCounts.Keys)
            {
                _docFrequency[term] = _docFrequency.TryGetValue(term, out var df) ? df + 1 : 1;
            }

            _docs.Add(new DocEntry(incident.Id, tokens.Count, termCounts));
        }

        _avgDocLength = _docs.Count == 0 ? 0.0 : _docs.Average(d => d.Length);
    }

    public IReadOnlyList<ScoredDocument> Score(string query, int top)
    {
        if (top <= 0 || _docs.Count == 0 || string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        var queryTerms = Tokenize(query).Distinct(StringComparer.Ordinal).ToList();
        if (queryTerms.Count == 0)
        {
            return [];
        }

        var totalDocs = _docs.Count;
        var results = new List<ScoredDocument>(_docs.Count);

        foreach (var doc in _docs)
        {
            double score = 0.0;
            foreach (var term in queryTerms)
            {
                if (!doc.TermCounts.TryGetValue(term, out var tf) || tf == 0)
                {
                    continue;
                }

                var df = _docFrequency.TryGetValue(term, out var f) ? f : 0;
                var idf = Math.Log(1.0 + (totalDocs - df + 0.5) / (df + 0.5));
                var norm = tf + K1 * (1.0 - B + B * (doc.Length / (_avgDocLength <= 0.0 ? 1.0 : _avgDocLength)));
                score += idf * (tf * (K1 + 1.0)) / norm;
            }

            if (score > 0.0)
            {
                results.Add(new ScoredDocument(doc.Id, score));
            }
        }

        return results
            .OrderByDescending(r => r.Score)
            .ThenBy(r => r.Id, StringComparer.Ordinal)
            .Take(top)
            .ToList();
    }

    public static IReadOnlyList<string> Tokenize(string text)
        => TokenPattern()
            .Matches(text)
            .Select(m => m.Value.ToLowerInvariant())
            .Where(t => t.Length >= 2)
            .ToList();

    private sealed record DocEntry(string Id, int Length, Dictionary<string, int> TermCounts);
}
