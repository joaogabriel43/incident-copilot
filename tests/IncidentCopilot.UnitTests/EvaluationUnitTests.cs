using System.Security.Cryptography;
using IncidentCopilot.Core.Domain;
using IncidentCopilot.Core.Evaluation;
using IncidentCopilot.Core.Retrieval;
using IncidentCopilot.Infrastructure.Retrieval;
using IncidentCopilot.Infrastructure.Scenarios;
using Xunit;

namespace IncidentCopilot.UnitTests;

public class EvaluationUnitTests
{
    [Fact]
    public void Wilson_confidence_interval_handles_boundaries_and_typical_values()
    {
        var zero = ConfidenceInterval.Wilson(0, 0);
        Assert.Equal(0.0, zero.Lower);
        Assert.Equal(0.0, zero.Upper);

        var none = ConfidenceInterval.Wilson(0, 15);
        Assert.Equal(0.0, none.Lower, precision: 6);
        Assert.InRange(none.Upper, 0.15, 0.25);

        var all = ConfidenceInterval.Wilson(15, 15);
        Assert.InRange(all.Lower, 0.75, 0.85);
        Assert.Equal(1.0, all.Upper, precision: 6);

        var mid = ConfidenceInterval.Wilson(10, 15);
        Assert.InRange(mid.Lower, 0.40, 0.44);
        Assert.InRange(mid.Upper, 0.84, 0.88);
    }

    [Fact]
    public void Eval_datasets_have_expected_counts_valid_scenarios_and_frozen_hash()
    {
        var repoRoot = DatasetLoader.FindRepoRoot();
        var dev = LoadEvalCases(Path.Combine(repoRoot, "data", "eval", "dev.json"));
        var final = LoadEvalCases(Path.Combine(repoRoot, "data", "eval", "final.json"));

        Assert.Equal(60, dev.Count);
        Assert.Equal(15, final.Count);
        Assert.Equal(21, dev.Count(c => c.ExpectedCause == "unknown"));
        Assert.Equal(3, final.Count(c => c.ExpectedCause == "unknown"));
        Assert.Equal(25, dev.Count(c => c.Group == "standard_known"));
        Assert.Equal(15, dev.Count(c => c.Group == "standard_unknown"));
        Assert.Equal(8, dev.Count(c => c.Group == "no_similar_incident_known"));
        Assert.Equal(6, dev.Count(c => c.Group == "misleading_similar_incident"));
        Assert.Equal(6, dev.Count(c => c.Group == "unknown_with_unrelated_anomaly"));

        var validScenarios = new ScenarioManager().All.Select(s => s.Name).Append("healthy").ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var c in dev.Concat(final))
        {
            Assert.Contains(c.Scenario, validScenarios);
            if (c.ExpectedCause != "unknown")
            {
                Assert.True(CauseCodeExtensions.TryParseSnakeCase(c.ExpectedCause, out _), $"Invalid expected cause '{c.ExpectedCause}' on {c.Id}");
            }
        }

        var finalBytes = File.ReadAllBytes(Path.Combine(repoRoot, "data", "eval", "final.json"));
        var actualHash = Convert.ToHexString(SHA256.HashData(finalBytes)).ToLowerInvariant();
        var expectedHash = File.ReadAllText(Path.Combine(repoRoot, "data", "eval", "final.sha256")).Trim().ToLowerInvariant();
        Assert.Equal(expectedHash, actualHash);
    }

    [Fact]
    public void Eval_cases_share_no_6_word_shingles_with_60_incidents()
    {
        var repoRoot = DatasetLoader.FindRepoRoot();
        var incidents = DatasetLoader.LoadIncidents(repoRoot);
        var devCases = LoadEvalCases(Path.Combine(repoRoot, "data", "eval", "dev.json"));
        var finalCases = LoadEvalCases(Path.Combine(repoRoot, "data", "eval", "final.json"));
        var evalCases = devCases.Concat(finalCases).ToList();

        foreach (var devCase in devCases)
        {
            foreach (var finalCase in finalCases)
            {
                var sharedDf = TextOverlap.SharedShingles(devCase.Description, finalCase.Description, 6);
                Assert.True(sharedDf.Count == 0, $"Dev case {devCase.Id} shares 6-word shingle(s) with {finalCase.Id}: {string.Join(" | ", sharedDf)}");
            }
        }

        foreach (var evalCase in evalCases)
        {
            foreach (var inc in incidents)
            {
                var docText = $"{inc.Title} {inc.Symptoms} {inc.Cause} {inc.Resolution}";
                var shared = TextOverlap.SharedShingles(evalCase.Description, docText, 6);
                Assert.True(shared.Count == 0, $"Eval case {evalCase.Id} shares 6-word shingle(s) with {inc.Id}: {string.Join(" | ", shared)}");
            }
        }
    }

    [Fact]
    public void Metrics_counts_model_declared_unknown_when_draft_hypotheses_present()
    {
        var runs = new[]
        {
            new EvalCaseRun(
                CaseId: "U-1", Repetition: 1, Scenario: "healthy", ExpectedCause: "unknown", Mode: "WithIncidents",
                FinalStatus: AnalysisStatus.InsufficientEvidence,
                RawRankedCauseCodes: ["other"],
                ValidatedCauseCodes: [],
                ValidCitations: [],
                RejectedCitations: [],
                ExecutedDiagnostics: [],
                LatencyMs: 100, InputTokens: 10, OutputTokens: 10, Warning: null,
                ModelDeclaredStatus: ModelDeclaredStatus.InsufficientEvidence)
        };

        var metrics = EvalMetricsCalculator.Compute("B_Raw", runs, usePostValidation: false);
        Assert.Equal(1, metrics.ModelUnknownCorrect);
        Assert.Equal(1, metrics.ModelUnknownPredicted);
        Assert.Equal(1.0, metrics.ModelUnknownRecall);
        Assert.Equal(1.0, metrics.ModelUnknownPrecision);
        Assert.Equal(1, metrics.ApiUnknownCorrect);
        Assert.Equal(1, metrics.ApiUnknownPredicted);
        Assert.Equal(1.0, metrics.ApiUnknownRecall);
    }

    [Fact]
    public void Metrics_never_counts_AiUnavailable_as_unknown_and_separates_with_and_without_unavailable()
    {
        var runs = new[]
        {
            new EvalCaseRun(
                "K-1", 1, "blocking", "blocking", "Full", AnalysisStatus.Hypotheses,
                ["blocking"], ["blocking"], ["DIAG-BLOCKING"], [], ["DIAG-BLOCKING"],
                100, 10, 10, null, ModelDeclaredStatus.Hypotheses),
            new EvalCaseRun(
                "K-2", 1, "slow-queries", "slow_query", "Full", AnalysisStatus.AiUnavailable,
                [], [], [], [], ["DIAG-SLOW-QUERIES"],
                200, 10, 0, "transport error", ModelDeclaredStatus.AiUnavailable,
                TransportAttempts: 2, TransportRetries: 1),
            new EvalCaseRun(
                "U-1", 1, "healthy", "unknown", "Full", AnalysisStatus.AiUnavailable,
                [], [], [], [], [],
                300, 10, 0, "timeout", ModelDeclaredStatus.AiUnavailable)
        };

        var metrics = EvalMetricsCalculator.Compute("C_Full", runs, usePostValidation: true);
        Assert.Equal(2, metrics.AiUnavailableRuns);
        Assert.Equal(1, metrics.AiUnavailableKnownCauseRuns);
        Assert.Equal(1, metrics.AiUnavailableUnknownRuns);

        Assert.Equal(2, metrics.KnownCauseRuns);
        Assert.Equal(1, metrics.CompletedKnownCauseRuns);
        Assert.Equal(1, metrics.CauseAt1Hits);
        Assert.Equal(0.5, metrics.CauseAt1Rate, precision: 6);
        Assert.Equal(1.0, metrics.CauseAt1RateExclUnavailable, precision: 6);

        Assert.Equal(0, metrics.ModelUnknownCorrect);
        Assert.Equal(0, metrics.ModelUnknownPredicted);
        Assert.Equal(0, metrics.ApiUnknownCorrect);
        Assert.Equal(0, metrics.ApiUnknownPredicted);
        Assert.Equal(0.0, metrics.ModelUnknownRecall);
        Assert.Null(metrics.ModelUnknownRecallExclUnavailable);
        Assert.Equal(4, metrics.TotalTransportAttempts);
        Assert.Equal(1, metrics.TotalTransportRetries);
    }

    [Fact]
    public void Metrics_returns_null_valid_citation_rate_when_no_citations()
    {
        var runs = new[]
        {
            new EvalCaseRun(
                "K-1", 1, "blocking", "blocking", "DescriptionOnly", AnalysisStatus.InsufficientEvidence,
                ["blocking"], [], [], [], [],
                100, 10, 10, null, ModelDeclaredStatus.Hypotheses)
        };

        var metrics = EvalMetricsCalculator.Compute("A_Raw", runs, usePostValidation: false, isApiPostValidationApplicable: false);
        Assert.Null(metrics.ValidCitationRate);
        Assert.False(metrics.ApiUnknownApplicable);
        Assert.Null(metrics.ApiUnknownRecall);
    }

    [Fact]
    public void V1_deducer_proves_hypotheses_and_ai_unavailable_and_marks_insufficient_evidence_unverifiable()
    {
        var hyp = new EvalCaseRun("K-1", 1, "blocking", "blocking", "Full", AnalysisStatus.Hypotheses,
            ["blocking"], ["blocking"], ["DIAG-BLOCKING"], [], ["DIAG-BLOCKING"], 10, 1, 1, null);
        var aiDown = new EvalCaseRun("K-2", 1, "blocking", "blocking", "Full", AnalysisStatus.AiUnavailable,
            [], [], [], [], [], 10, 1, 0, "err");
        var unkModeA = new EvalCaseRun("U-1", 1, "healthy", "unknown", "DescriptionOnly", AnalysisStatus.InsufficientEvidence,
            [], [], [], [], [], 10, 1, 1, null);
        var unkModeBDraft = new EvalCaseRun("U-2", 1, "healthy", "unknown", "WithIncidents", AnalysisStatus.InsufficientEvidence,
            ["other"], [], [], [], [], 10, 1, 1, null);

        var dHyp = V1ModelStatusDeducer.Explain(hyp);
        Assert.True(dHyp.IsProven);
        Assert.Equal(ModelDeclaredStatus.Hypotheses, dHyp.Status);

        var dDown = V1ModelStatusDeducer.Explain(aiDown);
        Assert.True(dDown.IsProven);
        Assert.Equal(ModelDeclaredStatus.AiUnavailable, dDown.Status);

        var dA = V1ModelStatusDeducer.Explain(unkModeA);
        Assert.False(dA.IsProven);
        Assert.Equal(ModelDeclaredStatus.Unverifiable, dA.Status);

        var dB = V1ModelStatusDeducer.Explain(unkModeBDraft);
        Assert.False(dB.IsProven);
        Assert.Equal(ModelDeclaredStatus.Unverifiable, dB.Status);
    }

    [Fact]
    public void MajorityMetricsCalculator_computes_majority_groups_and_paired_McNemar()
    {
        EvalCaseRun MakeRun(string caseId, string group, string expected, string mode, int rep, AnalysisStatus status, string[] raw, string[] val, ModelDeclaredStatus modelStatus)
            => new(caseId, rep, "blocking", expected, mode, status, raw, val, val.Length > 0 ? ["DIAG-BLOCKING"] : [], [], ["DIAG-BLOCKING"], 100, 10, 10, null, modelStatus, Group: group);

        // Case K1 (grpA): B hits 2/3 (majority HIT), C hits 1/3 (majority MISS)
        // Case K2 (grpA): B hits 1/3 (MISS), C hits 3/3 (HIT)
        // Case U1 (grpB): B abstains 3/3 (HIT), C abstains 3/3 (HIT)
        // Case U2 (grpB): B abstains 0/3 (MISS), C abstains 2/3 (HIT)
        var bRuns = new[]
        {
            MakeRun("K1", "grpA", "blocking", "WithIncidents", 1, AnalysisStatus.Hypotheses, ["blocking"], ["blocking"], ModelDeclaredStatus.Hypotheses),
            MakeRun("K1", "grpA", "blocking", "WithIncidents", 2, AnalysisStatus.Hypotheses, ["blocking"], ["blocking"], ModelDeclaredStatus.Hypotheses),
            MakeRun("K1", "grpA", "blocking", "WithIncidents", 3, AnalysisStatus.Hypotheses, ["slow_query"], ["slow_query"], ModelDeclaredStatus.Hypotheses),
            MakeRun("K2", "grpA", "slow_query", "WithIncidents", 1, AnalysisStatus.Hypotheses, ["slow_query"], ["slow_query"], ModelDeclaredStatus.Hypotheses),
            MakeRun("K2", "grpA", "slow_query", "WithIncidents", 2, AnalysisStatus.Hypotheses, ["blocking"], ["blocking"], ModelDeclaredStatus.Hypotheses),
            MakeRun("K2", "grpA", "slow_query", "WithIncidents", 3, AnalysisStatus.Hypotheses, ["blocking"], ["blocking"], ModelDeclaredStatus.Hypotheses),
            MakeRun("U1", "grpB", "unknown", "WithIncidents", 1, AnalysisStatus.InsufficientEvidence, [], [], ModelDeclaredStatus.InsufficientEvidence),
            MakeRun("U1", "grpB", "unknown", "WithIncidents", 2, AnalysisStatus.InsufficientEvidence, [], [], ModelDeclaredStatus.InsufficientEvidence),
            MakeRun("U1", "grpB", "unknown", "WithIncidents", 3, AnalysisStatus.InsufficientEvidence, [], [], ModelDeclaredStatus.InsufficientEvidence),
            MakeRun("U2", "grpB", "unknown", "WithIncidents", 1, AnalysisStatus.Hypotheses, ["other"], ["other"], ModelDeclaredStatus.Hypotheses),
            MakeRun("U2", "grpB", "unknown", "WithIncidents", 2, AnalysisStatus.Hypotheses, ["other"], ["other"], ModelDeclaredStatus.Hypotheses),
            MakeRun("U2", "grpB", "unknown", "WithIncidents", 3, AnalysisStatus.Hypotheses, ["other"], ["other"], ModelDeclaredStatus.Hypotheses)
        };
        var cRuns = new[]
        {
            MakeRun("K1", "grpA", "blocking", "Full", 1, AnalysisStatus.Hypotheses, ["blocking"], ["blocking"], ModelDeclaredStatus.Hypotheses),
            MakeRun("K1", "grpA", "blocking", "Full", 2, AnalysisStatus.Hypotheses, ["slow_query"], ["slow_query"], ModelDeclaredStatus.Hypotheses),
            MakeRun("K1", "grpA", "blocking", "Full", 3, AnalysisStatus.Hypotheses, ["slow_query"], ["slow_query"], ModelDeclaredStatus.Hypotheses),
            MakeRun("K2", "grpA", "slow_query", "Full", 1, AnalysisStatus.Hypotheses, ["slow_query"], ["slow_query"], ModelDeclaredStatus.Hypotheses),
            MakeRun("K2", "grpA", "slow_query", "Full", 2, AnalysisStatus.Hypotheses, ["slow_query"], ["slow_query"], ModelDeclaredStatus.Hypotheses),
            MakeRun("K2", "grpA", "slow_query", "Full", 3, AnalysisStatus.Hypotheses, ["slow_query"], ["slow_query"], ModelDeclaredStatus.Hypotheses),
            MakeRun("U1", "grpB", "unknown", "Full", 1, AnalysisStatus.InsufficientEvidence, [], [], ModelDeclaredStatus.InsufficientEvidence),
            MakeRun("U1", "grpB", "unknown", "Full", 2, AnalysisStatus.InsufficientEvidence, [], [], ModelDeclaredStatus.InsufficientEvidence),
            MakeRun("U1", "grpB", "unknown", "Full", 3, AnalysisStatus.InsufficientEvidence, [], [], ModelDeclaredStatus.InsufficientEvidence),
            MakeRun("U2", "grpB", "unknown", "Full", 1, AnalysisStatus.InsufficientEvidence, [], [], ModelDeclaredStatus.InsufficientEvidence),
            MakeRun("U2", "grpB", "unknown", "Full", 2, AnalysisStatus.InsufficientEvidence, [], [], ModelDeclaredStatus.InsufficientEvidence),
            MakeRun("U2", "grpB", "unknown", "Full", 3, AnalysisStatus.Hypotheses, ["other"], ["other"], ModelDeclaredStatus.Hypotheses)
        };

        var repB = MajorityMetricsCalculator.ComputeMode("B", bRuns, usePostValidation: false);
        var repC = MajorityMetricsCalculator.ComputeMode("C", cRuns, usePostValidation: true);

        Assert.Equal(2, repB.Overall.TotalScoreHits);
        Assert.Equal(3, repC.Overall.TotalScoreHits);
        Assert.Equal(2, repB.ByGroup.Count);

        var pairedAll = MajorityMetricsCalculator.CompareBvsC(repB, repC).Single(p => p.Scope == "all_cases_api");
        Assert.Equal(1, pairedAll.BothCorrect);
        Assert.Equal(1, pairedAll.OnlyBCorrect);
        Assert.Equal(2, pairedAll.OnlyCCorrect);
        Assert.Equal(0, pairedAll.BothWrong);
        Assert.Equal(1, pairedAll.NetCMinusB);
        Assert.Equal(1.0, pairedAll.McNemarExactPValue, precision: 6);
    }

    [Fact]
    public void FinalV2Guard_rejects_sha_mismatch_and_existing_output_file()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"ic-guard-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var evalFile = Path.Combine(tempDir, "final-v2.json");
            var shaFile = Path.Combine(tempDir, "final-v2.sha256");
            var outFile = Path.Combine(tempDir, "final-v2-run.json");
            File.WriteAllText(evalFile, "[]");
            File.WriteAllText(shaFile, "deadbeef");

            var (badShaCode, _) = FinalV2Guard.ValidateAndEnsureNotRun(evalFile, shaFile, outFile);
            Assert.Equal(FinalV2Guard.ExitShaMismatch, badShaCode);

            var realSha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(evalFile))).ToLowerInvariant();
            File.WriteAllText(shaFile, realSha);
            Assert.Equal(0, FinalV2Guard.ValidateAndEnsureNotRun(evalFile, shaFile, outFile).ExitCode);

            File.WriteAllText(outFile, "{}");
            var (rerunCode, _) = FinalV2Guard.ValidateAndEnsureNotRun(evalFile, shaFile, outFile);
            Assert.Equal(FinalV2Guard.ExitAlreadyRun, rerunCode);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static List<EvalCase> LoadEvalCases(string path)
        => System.Text.Json.JsonSerializer.Deserialize<List<EvalCase>>(
            File.ReadAllText(path),
            new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
}
