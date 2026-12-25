using System.Text.RegularExpressions;

namespace IncidentCopilot.Core.Retrieval;

public static partial class TextOverlap
{
    [GeneratedRegex(@"[a-z0-9]+", RegexOptions.IgnoreCase)]
    private static partial Regex WordPattern();

    public static IReadOnlyList<string> SharedShingles(string a, string b, int n = 6)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(n);

        var wordsA = NormalizeWords(a);
        var wordsB = NormalizeWords(b);
        if (wordsA.Count < n || wordsB.Count < n)
        {
            return [];
        }

        var shinglesA = BuildShingles(wordsA, n);
        var shared = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        for (var i = 0; i <= wordsB.Count - n; i++)
        {
            var shingle = string.Join(' ', wordsB.Skip(i).Take(n));
            if (shinglesA.Contains(shingle) && seen.Add(shingle))
            {
                shared.Add(shingle);
            }
        }

        return shared;
    }

    private static List<string> NormalizeWords(string? text)
        => string.IsNullOrWhiteSpace(text)
            ? []
            : WordPattern().Matches(text).Select(m => m.Value.ToLowerInvariant()).ToList();

    private static HashSet<string> BuildShingles(List<string> words, int n)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i <= words.Count - n; i++)
        {
            set.Add(string.Join(' ', words.Skip(i).Take(n)));
        }
        return set;
    }
}
