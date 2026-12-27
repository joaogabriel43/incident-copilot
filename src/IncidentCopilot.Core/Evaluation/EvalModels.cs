using System.Security.Cryptography;
using IncidentCopilot.Core.Domain;

namespace IncidentCopilot.Core.Evaluation;

public sealed record EvalCase(
    string Id,
    string Scenario,
    string Description,
    string ExpectedCause,
    string Group = "standard");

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
    IReadOnlyList<string>? TransportLog = null,
    string Group = "standard",
    bool OutputTokenLimitHit = false);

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

public static class FinalV2Guard
{
    public const int ExitShaMismatch = 2;
    public const int ExitAlreadyRun = 3;

    public static (int ExitCode, string? ErrorMessage) ValidateAndEnsureNotRun(
        string evalPath,
        string shaPath,
        string outPath)
    {
        if (!File.Exists(evalPath))
        {
            return (ExitShaMismatch, $"ABORT: '{evalPath}' does not exist.");
        }

        if (!File.Exists(shaPath))
        {
            return (ExitShaMismatch, $"ABORT: '{shaPath}' does not exist.");
        }

        var expected = File.ReadAllText(shaPath).Trim().ToLowerInvariant();
        var actual = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(evalPath))).ToLowerInvariant();
        if (!string.Equals(expected, actual, StringComparison.Ordinal))
        {
            return (ExitShaMismatch, $"ABORT: SHA-256 mismatch for '{Path.GetFileName(evalPath)}'. Expected {expected}, got {actual}.");
        }

        if (File.Exists(outPath))
        {
            return (ExitAlreadyRun, $"ABORT: '{outPath}' already exists. Frozen final evaluation must run only once.");
        }

        return (0, null);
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
    int TotalTransportRetries,
    int OutputTokenLimitHits = 0);

public sealed record CaseMajorityOutcome(
    string CaseId,
    string Group,
    string ExpectedCause,
    string Mode,
    int Reps,
    bool IsKnownCause,
    bool MajorityAiUnavailable,
    bool MajorityCauseAt1Hit,
    bool MajorityCauseAt3Hit,
    bool MajorityModelUnknownHit,
    bool MajorityApiUnknownHit,
    int OutputTokenLimitHits);

public sealed record GroupMajorityMetrics(
    string Group,
    int CaseCount,
    int KnownCases,
    int CauseAt1Hits,
    double? CauseAt1Rate,
    int CauseAt3Hits,
    double? CauseAt3Rate,
    int UnknownCases,
    int ModelUnknownHits,
    double? ModelUnknownRecall,
    int ApiUnknownHits,
    double? ApiUnknownRecall,
    int TotalScoreHits,
    double TotalScoreRate,
    int MajorityAiUnavailableCases);

public sealed record ModeMajorityReport(
    string Label,
    GroupMajorityMetrics Overall,
    IReadOnlyList<GroupMajorityMetrics> ByGroup,
    IReadOnlyList<CaseMajorityOutcome> Cases);

public sealed record PairedModeComparison(
    string Scope,
    int CaseCount,
    int BothCorrect,
    int OnlyBCorrect,
    int OnlyCCorrect,
    int BothWrong,
    int NetCMinusB,
    double McNemarExactPValue);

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
    IReadOnlyList<EvalCaseRun> Runs,
    IReadOnlyList<ModeMajorityReport>? MajoritySummaries = null,
    IReadOnlyList<PairedModeComparison>? PairedBvsC = null);

public static class MajorityMetricsCalculator
{
    public static ModeMajorityReport ComputeMode(
        string label,
        IReadOnlyList<EvalCaseRun> runs,
        bool usePostValidation,
        bool isApiPostValidationApplicable = true)
    {
        var outcomes = new List<CaseMajorityOutcome>();
        foreach (var group in runs.GroupBy(r => r.CaseId, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var items = group.ToList();
            var first = items[0];
            var reps = items.Count;
            var threshold = (reps / 2) + 1;
            var isKnown = !string.Equals(first.ExpectedCause, "unknown", StringComparison.OrdinalIgnoreCase);

            var aiUnavailCount = items.Count(r => r.FinalStatus == AnalysisStatus.AiUnavailable);
            var c1Count = isKnown
                ? items.Count(r =>
                {
                    if (r.FinalStatus == AnalysisStatus.AiUnavailable) return false;
                    var ranked = usePostValidation ? r.ValidatedCauseCodes : r.RawRankedCauseCodes;
                    return ranked.Count > 0 && string.Equals(ranked[0], first.ExpectedCause, StringComparison.OrdinalIgnoreCase);
                })
                : 0;
            var c3Count = isKnown
                ? items.Count(r =>
                {
                    if (r.FinalStatus == AnalysisStatus.AiUnavailable) return false;
                    var ranked = usePostValidation ? r.ValidatedCauseCodes : r.RawRankedCauseCodes;
                    return ranked.Take(3).Any(c => string.Equals(c, first.ExpectedCause, StringComparison.OrdinalIgnoreCase));
                })
                : 0;

            var modelUnkCount = !isKnown
                ? items.Count(r => (r.ModelDeclaredStatus ?? V1ModelStatusDeducer.Deduce(r)) == ModelDeclaredStatus.InsufficientEvidence)
                : 0;
            var apiUnkCount = !isKnown && isApiPostValidationApplicable
                ? items.Count(r => r.FinalStatus == AnalysisStatus.InsufficientEvidence)
                : 0;

            outcomes.Add(new CaseMajorityOutcome(
                CaseId: first.CaseId,
                Group: first.Group,
                ExpectedCause: first.ExpectedCause,
                Mode: first.Mode,
                Reps: reps,
                IsKnownCause: isKnown,
                MajorityAiUnavailable: aiUnavailCount >= threshold,
                MajorityCauseAt1Hit: isKnown && c1Count >= threshold,
                MajorityCauseAt3Hit: isKnown && c3Count >= threshold,
                MajorityModelUnknownHit: !isKnown && modelUnkCount >= threshold,
                MajorityApiUnknownHit: !isKnown && isApiPostValidationApplicable && apiUnkCount >= threshold,
                OutputTokenLimitHits: items.Count(r => r.OutputTokenLimitHit)));
        }

        var overall = SummarizeGroup("all", outcomes, isApiPostValidationApplicable);
        var byGroup = outcomes
            .GroupBy(o => o.Group, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => SummarizeGroup(g.Key, g.ToList(), isApiPostValidationApplicable))
            .ToList();

        return new ModeMajorityReport(label, overall, byGroup, outcomes);
    }

    public static IReadOnlyList<PairedModeComparison> CompareBvsC(ModeMajorityReport modeB, ModeMajorityReport modeC)
    {
        var bById = modeB.Cases.ToDictionary(c => c.CaseId, StringComparer.Ordinal);
        var cById = modeC.Cases.ToDictionary(c => c.CaseId, StringComparer.Ordinal);
        var sharedIds = bById.Keys.Intersect(cById.Keys, StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToList();

        var pairs = sharedIds.Select(id => (B: bById[id], C: cById[id])).ToList();
        var results = new List<PairedModeComparison>
        {
            Compare("all_cases_api", pairs, x => x.IsKnownCause ? x.MajorityCauseAt1Hit : x.MajorityApiUnknownHit),
            Compare("all_cases_model_unknown", pairs, x => x.IsKnownCause ? x.MajorityCauseAt1Hit : x.MajorityModelUnknownHit),
            Compare("known_cause_at1", pairs.Where(p => p.B.IsKnownCause).ToList(), x => x.MajorityCauseAt1Hit),
            Compare("unknown_api", pairs.Where(p => !p.B.IsKnownCause).ToList(), x => x.MajorityApiUnknownHit),
            Compare("unknown_model", pairs.Where(p => !p.B.IsKnownCause).ToList(), x => x.MajorityModelUnknownHit)
        };

        foreach (var grp in pairs.GroupBy(p => p.B.Group, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            results.Add(Compare($"group:{grp.Key}", grp.ToList(), x => x.IsKnownCause ? x.MajorityCauseAt1Hit : x.MajorityApiUnknownHit));
        }

        return results;
    }

    public static double McNemarExactTwoSided(int onlyB, int onlyC)
    {
        var n = onlyB + onlyC;
        if (n == 0)
        {
            return 1.0;
        }

        var k = Math.Min(onlyB, onlyC);
        var tail = 0.0;
        for (var i = 0; i <= k; i++)
        {
            tail += BinomialProbability(n, i, 0.5);
        }

        return Math.Min(1.0, 2.0 * tail);
    }

    private static double BinomialProbability(int n, int k, double p)
    {
        // Log-space calculation prevents overflow for larger discordant counts.
        var logCoeff = LogFactorial(n) - LogFactorial(k) - LogFactorial(n - k);
        return Math.Exp(logCoeff + k * Math.Log(p) + (n - k) * Math.Log(1.0 - p));
    }

    private static double LogFactorial(int n)
    {
        var sum = 0.0;
        for (var i = 2; i <= n; i++)
        {
            sum += Math.Log(i);
        }
        return sum;
    }

    private static PairedModeComparison Compare(
        string scope,
        IReadOnlyList<(CaseMajorityOutcome B, CaseMajorityOutcome C)> pairs,
        Func<CaseMajorityOutcome, bool> selector)
    {
        int bothOk = 0, onlyB = 0, onlyC = 0, bothWrong = 0;
        foreach (var (b, c) in pairs)
        {
            var bOk = selector(b);
            var cOk = selector(c);
            if (bOk && cOk) bothOk++;
            else if (bOk) onlyB++;
            else if (cOk) onlyC++;
            else bothWrong++;
        }

        return new PairedModeComparison(
            Scope: scope,
            CaseCount: pairs.Count,
            BothCorrect: bothOk,
            OnlyBCorrect: onlyB,
            OnlyCCorrect: onlyC,
            BothWrong: bothWrong,
            NetCMinusB: onlyC - onlyB,
            McNemarExactPValue: McNemarExactTwoSided(onlyB, onlyC));
    }

    private static GroupMajorityMetrics SummarizeGroup(string group, IReadOnlyList<CaseMajorityOutcome> items, bool apiApplicable)
    {
        var known = items.Where(i => i.IsKnownCause).ToList();
        var unknown = items.Where(i => !i.IsKnownCause).ToList();

        var c1 = known.Count(i => i.MajorityCauseAt1Hit);
        var c3 = known.Count(i => i.MajorityCauseAt3Hit);
        var mUnk = unknown.Count(i => i.MajorityModelUnknownHit);
        var aUnk = apiApplicable ? unknown.Count(i => i.MajorityApiUnknownHit) : 0;
        var totalScore = c1 + (apiApplicable ? aUnk : mUnk);

        return new GroupMajorityMetrics(
            Group: group,
            CaseCount: items.Count,
            KnownCases: known.Count,
            CauseAt1Hits: c1,
            CauseAt1Rate: known.Count == 0 ? null : (double)c1 / known.Count,
            CauseAt3Hits: c3,
            CauseAt3Rate: known.Count == 0 ? null : (double)c3 / known.Count,
            UnknownCases: unknown.Count,
            ModelUnknownHits: mUnk,
            ModelUnknownRecall: unknown.Count == 0 ? null : (double)mUnk / unknown.Count,
            ApiUnknownHits: aUnk,
            ApiUnknownRecall: !apiApplicable || unknown.Count == 0 ? null : (double)aUnk / unknown.Count,
            TotalScoreHits: totalScore,
            TotalScoreRate: items.Count == 0 ? 0.0 : (double)totalScore / items.Count,
            MajorityAiUnavailableCases: items.Count(i => i.MajorityAiUnavailable));
    }
}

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
            TotalTransportRetries: runs.Sum(r => r.TransportRetries),
            OutputTokenLimitHits: runs.Count(r => r.OutputTokenLimitHit));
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
