using IncidentCopilot.Core.Domain;

namespace IncidentCopilot.Core.Evaluation;

public sealed record EvalCase(
    string Id,
    string Scenario,
    string Description,
    string ExpectedCause);

public sealed record DiagnosticRunSummary(
    string Id,
    DiagnosticRunStatus Status,
    FindingSeverity Severity);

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
    string? Warning,
    ModelDeclaredStatus? ModelDeclaredStatus = null,
    IReadOnlyList<DiagnosticRunSummary>? DiagnosticDetails = null,
    int TransportAttempts = 1,
    int TransportRetries = 0,
    IReadOnlyList<string>? TransportLog = null);

public sealed record V1StatusDeduction(
    ModelDeclaredStatus Status,
    bool IsProven,
    string Basis);

public static class V1ModelStatusDeducer
{
    public static ModelDeclaredStatus Deduce(EvalCaseRun run) => Explain(run).Status;

    public static V1StatusDeduction Explain(EvalCaseRun run)
    {
        if (run.ModelDeclaredStatus.HasValue && run.ModelDeclaredStatus.Value != ModelDeclaredStatus.Unverifiable)
        {
            return new V1StatusDeduction(
                run.ModelDeclaredStatus.Value,
                IsProven: true,
                Basis: "Explicitly recorded in run JSON.");
        }

        if (run.FinalStatus == AnalysisStatus.AiUnavailable)
        {
            return new V1StatusDeduction(
                ModelDeclaredStatus.AiUnavailable,
                IsProven: true,
                Basis: "Proven: AnalysisPipeline sets FinalStatus=AiUnavailable only when llmHypotheses is null (parse/timeout/transport failure).");
        }

        if (run.FinalStatus == AnalysisStatus.Hypotheses)
        {
            return new V1StatusDeduction(
                ModelDeclaredStatus.Hypotheses,
                IsProven: true,
                Basis: "Proven: AnalysisPipeline sets FinalStatus=Hypotheses only when model did NOT declare insufficient_evidence AND at least one citation survived validation.");
        }

        // FinalStatus == AnalysisStatus.InsufficientEvidence in v1 JSONs without raw status.
        if (string.Equals(run.Mode, "DescriptionOnly", StringComparison.OrdinalIgnoreCase))
        {
            return new V1StatusDeduction(
                ModelDeclaredStatus.Unverifiable,
                IsProven: false,
                Basis: "Unverifiable in v1: Mode A has empty allowedIds, so CitationValidator forces FinalStatus=InsufficientEvidence whether the model declared insufficient_evidence or hypotheses.");
        }

        if (run.RawRankedCauseCodes.Count == 0 && run.RejectedCitations.Count == 0)
        {
            return new V1StatusDeduction(
                ModelDeclaredStatus.Unverifiable,
                IsProven: false,
                Basis: "Unverifiable in v1: empty hypotheses array with no rejected citations can result from status=\"insufficient_evidence\" or status=\"hypotheses\" with hypotheses=[].");
        }

        return new V1StatusDeduction(
            ModelDeclaredStatus.Unverifiable,
            IsProven: false,
            Basis: "Unverifiable in v1: non-empty raw hypotheses with FinalStatus=InsufficientEvidence can result from status=\"insufficient_evidence\" with draft hypotheses OR status=\"hypotheses\" whose citations were empty/dropped.");
    }
}

public sealed record EvalModeMetrics(
    string Label,
    int TotalRuns,
    int AiUnavailableRuns,
    int AiUnavailableKnownCauseRuns,
    int AiUnavailableUnknownRuns,
    int KnownCauseRuns,
    int CompletedKnownCauseRuns,
    int CauseAt1Hits,
    double CauseAt1Rate,
    Interval CauseAt1Ci,
    double CauseAt1RateExclUnavailable,
    Interval CauseAt1CiExclUnavailable,
    int CauseAt3Hits,
    double CauseAt3Rate,
    Interval CauseAt3Ci,
    double CauseAt3RateExclUnavailable,
    Interval CauseAt3CiExclUnavailable,
    int ExpectedUnknownRuns,
    int CompletedExpectedUnknownRuns,
    int ModelUnknownUnverifiableRuns,
    int ModelUnknownCorrect,
    double? ModelUnknownRecall,
    Interval? ModelUnknownRecallCi,
    double? ModelUnknownRecallExclUnavailable,
    int ModelUnknownPredicted,
    double? ModelUnknownPrecision,
    bool ApiUnknownApplicable,
    int ApiUnknownCorrect,
    double? ApiUnknownRecall,
    Interval? ApiUnknownRecallCi,
    double? ApiUnknownRecallExclUnavailable,
    int ApiUnknownPredicted,
    double? ApiUnknownPrecision,
    int TotalHypothesesCitations,
    int ValidCitationsCount,
    double? ValidCitationRate,
    double LatencyP50Ms,
    double LatencyP95Ms,
    int TotalTransportAttempts,
    int TotalTransportRetries);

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
    public static EvalModeMetrics Compute(
        string label,
        IReadOnlyList<EvalCaseRun> runs,
        bool usePostValidation,
        bool isApiPostValidationApplicable = true)
    {
        var knownRuns = runs.Where(r => !string.Equals(r.ExpectedCause, "unknown", StringComparison.OrdinalIgnoreCase)).ToList();
        var unknownRuns = runs.Where(r => string.Equals(r.ExpectedCause, "unknown", StringComparison.OrdinalIgnoreCase)).ToList();

        var aiUnavailableRuns = runs.Count(r => r.FinalStatus == AnalysisStatus.AiUnavailable);
        var aiUnavailableKnown = knownRuns.Count(r => r.FinalStatus == AnalysisStatus.AiUnavailable);
        var aiUnavailableUnknown = unknownRuns.Count(r => r.FinalStatus == AnalysisStatus.AiUnavailable);

        var completedKnown = knownRuns.Where(r => r.FinalStatus != AnalysisStatus.AiUnavailable).ToList();
        var completedUnknown = unknownRuns.Where(r => r.FinalStatus != AnalysisStatus.AiUnavailable).ToList();

        var cause1 = 0;
        var cause3 = 0;
        foreach (var r in completedKnown)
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

        // Unified "não sei" rule across A, B, C: what the MODEL declared before validation.
        var resolvedStatuses = runs.ToDictionary(r => r, r => r.ModelDeclaredStatus ?? V1ModelStatusDeducer.Deduce(r));
        var unverifiableUnknown = unknownRuns.Count(r => resolvedStatuses[r] == ModelDeclaredStatus.Unverifiable);
        var unverifiableAny = runs.Count(r => resolvedStatuses[r] == ModelDeclaredStatus.Unverifiable);

        var modelUnknownCorrect = unknownRuns.Count(r => resolvedStatuses[r] == ModelDeclaredStatus.InsufficientEvidence);
        var modelUnknownPredicted = runs.Count(r => resolvedStatuses[r] == ModelDeclaredStatus.InsufficientEvidence);

        double? modelUnknownRecall = unverifiableUnknown > 0
            ? null
            : (unknownRuns.Count == 0 ? null : (double)modelUnknownCorrect / unknownRuns.Count);
        Interval? modelUnknownRecallCi = unverifiableUnknown > 0 || unknownRuns.Count == 0
            ? null
            : ConfidenceInterval.Wilson(modelUnknownCorrect, unknownRuns.Count);
        double? modelUnknownRecallExcl = unverifiableUnknown > 0
            ? null
            : (completedUnknown.Count == 0 ? null : (double)modelUnknownCorrect / completedUnknown.Count);
        double? modelUnknownPrecision = unverifiableAny > 0 || modelUnknownPredicted == 0
            ? null
            : (double)modelUnknownCorrect / modelUnknownPredicted;

        // Separate API post-validation "não sei" (AiUnavailable NEVER counts as "não sei").
        var apiUnknownCorrect = isApiPostValidationApplicable
            ? unknownRuns.Count(r => r.FinalStatus == AnalysisStatus.InsufficientEvidence)
            : 0;
        var apiUnknownPredicted = isApiPostValidationApplicable
            ? runs.Count(r => r.FinalStatus == AnalysisStatus.InsufficientEvidence)
            : 0;
        double? apiUnknownRecall = !isApiPostValidationApplicable || unknownRuns.Count == 0
            ? null
            : (double)apiUnknownCorrect / unknownRuns.Count;
        Interval? apiUnknownRecallCi = !isApiPostValidationApplicable || unknownRuns.Count == 0
            ? null
            : ConfidenceInterval.Wilson(apiUnknownCorrect, unknownRuns.Count);
        double? apiUnknownRecallExcl = !isApiPostValidationApplicable || completedUnknown.Count == 0
            ? null
            : (double)apiUnknownCorrect / completedUnknown.Count;
        double? apiUnknownPrecision = !isApiPostValidationApplicable || apiUnknownPredicted == 0
            ? null
            : (double)apiUnknownCorrect / apiUnknownPredicted;

        var totalCitations = runs.Sum(r => r.ValidCitations.Count + r.RejectedCitations.Count);
        var validCitations = runs.Sum(r => r.ValidCitations.Count);
        double? validCitationRate = totalCitations == 0 ? null : (double)validCitations / totalCitations;

        var latencies = runs.Select(r => (double)r.LatencyMs).OrderBy(x => x).ToList();

        return new EvalModeMetrics(
            Label: label,
            TotalRuns: runs.Count,
            AiUnavailableRuns: aiUnavailableRuns,
            AiUnavailableKnownCauseRuns: aiUnavailableKnown,
            AiUnavailableUnknownRuns: aiUnavailableUnknown,
            KnownCauseRuns: knownRuns.Count,
            CompletedKnownCauseRuns: completedKnown.Count,
            CauseAt1Hits: cause1,
            CauseAt1Rate: knownRuns.Count == 0 ? 0.0 : (double)cause1 / knownRuns.Count,
            CauseAt1Ci: ConfidenceInterval.Wilson(cause1, knownRuns.Count),
            CauseAt1RateExclUnavailable: completedKnown.Count == 0 ? 0.0 : (double)cause1 / completedKnown.Count,
            CauseAt1CiExclUnavailable: ConfidenceInterval.Wilson(cause1, completedKnown.Count),
            CauseAt3Hits: cause3,
            CauseAt3Rate: knownRuns.Count == 0 ? 0.0 : (double)cause3 / knownRuns.Count,
            CauseAt3Ci: ConfidenceInterval.Wilson(cause3, knownRuns.Count),
            CauseAt3RateExclUnavailable: completedKnown.Count == 0 ? 0.0 : (double)cause3 / completedKnown.Count,
            CauseAt3CiExclUnavailable: ConfidenceInterval.Wilson(cause3, completedKnown.Count),
            ExpectedUnknownRuns: unknownRuns.Count,
            CompletedExpectedUnknownRuns: completedUnknown.Count,
            ModelUnknownUnverifiableRuns: unverifiableUnknown,
            ModelUnknownCorrect: modelUnknownCorrect,
            ModelUnknownRecall: modelUnknownRecall,
            ModelUnknownRecallCi: modelUnknownRecallCi,
            ModelUnknownRecallExclUnavailable: modelUnknownRecallExcl,
            ModelUnknownPredicted: modelUnknownPredicted,
            ModelUnknownPrecision: modelUnknownPrecision,
            ApiUnknownApplicable: isApiPostValidationApplicable,
            ApiUnknownCorrect: apiUnknownCorrect,
            ApiUnknownRecall: apiUnknownRecall,
            ApiUnknownRecallCi: apiUnknownRecallCi,
            ApiUnknownRecallExclUnavailable: apiUnknownRecallExcl,
            ApiUnknownPredicted: apiUnknownPredicted,
            ApiUnknownPrecision: apiUnknownPrecision,
            TotalHypothesesCitations: totalCitations,
            ValidCitationsCount: validCitations,
            ValidCitationRate: validCitationRate,
            LatencyP50Ms: Percentile(latencies, 0.50),
            LatencyP95Ms: Percentile(latencies, 0.95),
            TotalTransportAttempts: runs.Sum(r => Math.Max(1, r.TransportAttempts)),
            TotalTransportRetries: runs.Sum(r => r.TransportRetries));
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
