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

        Assert.Equal(25, dev.Count);
        Assert.Equal(15, final.Count);
        Assert.Equal(5, dev.Count(c => c.ExpectedCause == "unknown"));
        Assert.Equal(3, final.Count(c => c.ExpectedCause == "unknown"));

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
        var evalCases = LoadEvalCases(Path.Combine(repoRoot, "data", "eval", "dev.json"))
            .Concat(LoadEvalCases(Path.Combine(repoRoot, "data", "eval", "final.json")))
            .ToList();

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

    private static List<EvalCase> LoadEvalCases(string path)
        => System.Text.Json.JsonSerializer.Deserialize<List<EvalCase>>(
            File.ReadAllText(path),
            new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
}
