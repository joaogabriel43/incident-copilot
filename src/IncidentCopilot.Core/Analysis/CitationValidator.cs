using IncidentCopilot.Core.Contracts;
using IncidentCopilot.Core.Domain;

namespace IncidentCopilot.Core.Analysis;

public sealed record HypothesisDraft(
    string CauseCode,
    string Cause,
    string Confidence,
    IReadOnlyList<string> Citations,
    string Evidence);

public sealed record CitationValidationResult(
    IReadOnlyList<HypothesisResult> Hypotheses,
    IReadOnlyList<string> RejectedCitations);

public static class CitationValidator
{
    public const int MaxHypotheses = 3;

    public static CitationValidationResult Validate(
        IReadOnlyList<HypothesisDraft> drafts,
        IReadOnlySet<string> allowedIds,
        int maxHypotheses = MaxHypotheses)
    {
        ArgumentNullException.ThrowIfNull(drafts);
        ArgumentNullException.ThrowIfNull(allowedIds);

        var rejected = new List<string>();
        var rejectedSeen = new HashSet<string>(StringComparer.Ordinal);
        var validHypotheses = new List<HypothesisResult>();

        foreach (var draft in drafts)
        {
            var validCitations = new List<string>();
            var validSeen = new HashSet<string>(StringComparer.Ordinal);

            foreach (var rawCitation in draft.Citations ?? [])
            {
                var citation = rawCitation ?? string.Empty;
                if (string.IsNullOrWhiteSpace(citation) || !allowedIds.Contains(citation))
                {
                    if (rejectedSeen.Add(citation))
                    {
                        rejected.Add(citation);
                    }
                    continue;
                }

                if (validSeen.Add(citation))
                {
                    validCitations.Add(citation);
                }
            }

            if (validCitations.Count == 0)
            {
                continue;
            }

            var causeCode = CauseCodeExtensions.TryParseSnakeCase(draft.CauseCode, out var parsed)
                ? parsed.ToSnakeCase()
                : CauseCode.Other.ToSnakeCase();

            var confidence = ParseConfidence(draft.Confidence);

            validHypotheses.Add(new HypothesisResult(
                Rank: validHypotheses.Count + 1,
                CauseCode: causeCode,
                Cause: (draft.Cause ?? string.Empty).Trim(),
                Confidence: confidence,
                Citations: validCitations,
                Evidence: (draft.Evidence ?? string.Empty).Trim()));

            if (validHypotheses.Count >= maxHypotheses)
            {
                break;
            }
        }

        return new CitationValidationResult(validHypotheses, rejected);
    }

    private static ConfidenceLevel ParseConfidence(string? raw) => raw?.Trim().ToLowerInvariant() switch
    {
        "high" => ConfidenceLevel.High,
        "medium" => ConfidenceLevel.Medium,
        _ => ConfidenceLevel.Low
    };
}
