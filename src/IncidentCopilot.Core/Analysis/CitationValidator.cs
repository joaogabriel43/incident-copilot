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
    IReadOnlyList<string> RejectedCitations,
    IReadOnlyList<ContradictedHypothesis> ContradictedHypotheses);

public static class CitationValidator
{
    public const int MaxHypotheses = 3;

    public static CitationValidationResult Validate(
        IReadOnlyList<HypothesisDraft> drafts,
        IReadOnlySet<string> allowedIds,
        int maxHypotheses = MaxHypotheses,
        IReadOnlySet<string>? healthyDiagnosticIds = null)
    {
        ArgumentNullException.ThrowIfNull(drafts);
        ArgumentNullException.ThrowIfNull(allowedIds);

        var rejected = new List<string>();
        var rejectedSeen = new HashSet<string>(StringComparer.Ordinal);
        var contradicted = new List<ContradictedHypothesis>();
        var validHypotheses = new List<HypothesisResult>();

        foreach (var draft in drafts)
        {
            var causeCode = CauseCodeExtensions.TryParseSnakeCase(draft.CauseCode, out var parsed)
                ? parsed.ToSnakeCase()
                : CauseCode.Other.ToSnakeCase();

            // Fixed CauseCode -> DiagnosticId contradiction rule:
            // If the mapped diagnostic ran cleanly and reported Severity.None, discard as contradicted.
            if (healthyDiagnosticIds is { Count: > 0 }
                && CauseDiagnosticMap.TryGetDiagnosticId(causeCode, out var mappedDiagId)
                && healthyDiagnosticIds.Contains(mappedDiagId))
            {
                contradicted.Add(new ContradictedHypothesis(
                    causeCode,
                    mappedDiagId,
                    $"Discarded because '{mappedDiagId}' ran successfully and reported FindingSeverity.None (healthy)."));
                continue;
            }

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

            var hasDiagnosticCitation = validCitations.Any(c => c.StartsWith("DIAG-", StringComparison.Ordinal));
            var evidenceBasis = hasDiagnosticCitation
                ? EvidenceBasis.DiagnosticConfirmed
                : EvidenceBasis.SimilarityOnly;

            var confidence = ParseConfidence(draft.Confidence);
            // Similar past incidents are leads, not proof of live DB state: cap confidence at Medium.
            if (evidenceBasis == EvidenceBasis.SimilarityOnly && confidence == ConfidenceLevel.High)
            {
                confidence = ConfidenceLevel.Medium;
            }

            validHypotheses.Add(new HypothesisResult(
                Rank: validHypotheses.Count + 1,
                CauseCode: causeCode,
                Cause: (draft.Cause ?? string.Empty).Trim(),
                Confidence: confidence,
                Citations: validCitations,
                Evidence: (draft.Evidence ?? string.Empty).Trim(),
                EvidenceBasis: evidenceBasis));

            if (validHypotheses.Count >= maxHypotheses)
            {
                break;
            }
        }

        return new CitationValidationResult(validHypotheses, rejected, contradicted);
    }

    private static ConfidenceLevel ParseConfidence(string? raw) => raw?.Trim().ToLowerInvariant() switch
    {
        "high" => ConfidenceLevel.High,
        "medium" => ConfidenceLevel.Medium,
        _ => ConfidenceLevel.Low
    };
}
