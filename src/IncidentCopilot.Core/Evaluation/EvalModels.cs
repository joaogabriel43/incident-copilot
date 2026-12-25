using IncidentCopilot.Core.Domain;

namespace IncidentCopilot.Core.Evaluation;

public sealed record EvalCase(
    string Id,
    string Scenario,
    string Description,
    string ExpectedCause);

public sealed record EvalCaseRun(
    string CaseId,
    int Repetition,
    string Scenario,
    string ExpectedCause,
    string Mode,
    AnalysisStatus FinalStatus,
    IReadOnlyList<string> RawRankedCauseCodes,
    IReadOnlyList<string> ValidatedCauseCodes,
    IReadOnlyList<string> ValidCitations,
    IReadOnlyList<string> RejectedCitations,
    IReadOnlyList<string> ExecutedDiagnostics,
    long LatencyMs,
    int InputTokens,
    int OutputTokens,
    string? Warning);

public sealed record EvalModeMetrics(
    string Label,
    int TotalRuns,
    int KnownCauseRuns,
    int CauseAt1Hits,
    double CauseAt1Rate,
    Interval CauseAt1Ci,
    int CauseAt3Hits,
    double CauseAt3Rate,
    Interval CauseAt3Ci,
    int ExpectedUnknownRuns,
    int UnknownCorrect,
    double UnknownRecall,
    Interval UnknownRecallCi,
    int PredictedUnknownRuns,
    double UnknownPrecision,
    int TotalHypothesesCitations,
    int ValidCitationsCount,
    double ValidCitationRate,
    double LatencyP50Ms,
    double LatencyP95Ms);

public sealed record EvalRunReport(
    string Split,
    string Model,
    string ModelDigest,
    string OllamaVersion,
    int RepetitionsPerCase,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset CompletedAtUtc,
    string ParametersSummary,
    IReadOnlyList<EvalModeMetrics> Summaries,
    IReadOnlyList<EvalCaseRun> Runs);

public static class EvalMetricsCalculator
{
    public static EvalModeMetrics Compute(string label, IReadOnlyList<EvalCaseRun> runs, bool usePostValidation)
    {
        var knownRuns = runs.Where(r => !string.Equals(r.ExpectedCause, "unknown", StringComparison.OrdinalIgnoreCase)).ToList();
        var unknownRuns = runs.Where(r => string.Equals(r.ExpectedCause, "unknown", StringComparison.OrdinalIgnoreCase)).ToList();

        var cause1 = 0;
        var cause3 = 0;
        foreach (var r in knownRuns)
        {
            var ranked = usePostValidation ? r.ValidatedCauseCodes : r.RawRankedCauseCodes;
            if (ranked.Count > 0 && string.Equals(ranked[0], r.ExpectedCause, StringComparison.OrdinalIgnoreCase))
            {
                cause1++;
            }
            if (ranked.Take(3).Any(c => string.Equals(c, r.ExpectedCause, StringComparison.OrdinalIgnoreCase)))
            {
                cause3++;
            }
        }

        bool IsPredictedUnknown(EvalCaseRun r)
        {
            if (usePostValidation)
            {
                return r.FinalStatus == AnalysisStatus.InsufficientEvidence || r.ValidatedCauseCodes.Count == 0;
            }
            return r.RawRankedCauseCodes.Count == 0;
        }

        var predictedUnknown = runs.Count(IsPredictedUnknown);
        var unknownCorrect = unknownRuns.Count(IsPredictedUnknown);

        var totalCitations = runs.Sum(r => r.ValidCitations.Count + r.RejectedCitations.Count);
        var validCitations = runs.Sum(r => r.ValidCitations.Count);

        var latencies = runs.Select(r => (double)r.LatencyMs).OrderBy(x => x).ToList();

        return new EvalModeMetrics(
            Label: label,
            TotalRuns: runs.Count,
            KnownCauseRuns: knownRuns.Count,
            CauseAt1Hits: cause1,
            CauseAt1Rate: knownRuns.Count == 0 ? 0.0 : (double)cause1 / knownRuns.Count,
            CauseAt1Ci: ConfidenceInterval.Wilson(cause1, knownRuns.Count),
            CauseAt3Hits: cause3,
            CauseAt3Rate: knownRuns.Count == 0 ? 0.0 : (double)cause3 / knownRuns.Count,
            CauseAt3Ci: ConfidenceInterval.Wilson(cause3, knownRuns.Count),
            ExpectedUnknownRuns: unknownRuns.Count,
            UnknownCorrect: unknownCorrect,
            UnknownRecall: unknownRuns.Count == 0 ? 0.0 : (double)unknownCorrect / unknownRuns.Count,
            UnknownRecallCi: ConfidenceInterval.Wilson(unknownCorrect, unknownRuns.Count),
            PredictedUnknownRuns: predictedUnknown,
            UnknownPrecision: predictedUnknown == 0 ? 0.0 : (double)unknownCorrect / predictedUnknown,
            TotalHypothesesCitations: totalCitations,
            ValidCitationsCount: validCitations,
            ValidCitationRate: totalCitations == 0 ? 1.0 : (double)validCitations / totalCitations,
            LatencyP50Ms: Percentile(latencies, 0.50),
            LatencyP95Ms: Percentile(latencies, 0.95));
    }

    private static double Percentile(List<double> sorted, double p)
    {
        if (sorted.Count == 0)
        {
            return 0.0;
        }

        var index = (int)Math.Ceiling(p * sorted.Count) - 1;
        index = Math.Clamp(index, 0, sorted.Count - 1);
        return sorted[index];
    }
}
