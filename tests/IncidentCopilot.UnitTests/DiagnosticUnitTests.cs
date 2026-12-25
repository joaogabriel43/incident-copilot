using System.Text.Json;
using System.Text.RegularExpressions;
using IncidentCopilot.Core.Diagnostics;
using IncidentCopilot.Core.Domain;
using Xunit;

namespace IncidentCopilot.UnitTests;

public partial class DiagnosticUnitTests
{
    [GeneratedRegex(@"\b(INSERT|UPDATE|DELETE|DROP|ALTER|CREATE|EXEC|EXECUTE|TRUNCATE|MERGE|GRANT|REVOKE|DENY|WAITFOR|XP_)\b", RegexOptions.IgnoreCase)]
    private static partial Regex ForbiddenSqlKeywords();

    [Fact]
    public void Catalog_has_exactly_8_unique_diagnostics()
    {
        var all = DiagnosticCatalog.All;
        Assert.Equal(8, all.Count);
        Assert.Equal(8, all.Select(d => d.Metadata.Id).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void All_embedded_sql_files_are_read_only_and_bounded_by_maxRows()
    {
        foreach (var diagnostic in DiagnosticCatalog.All)
        {
            var sql = diagnostic.ReadSql();
            Assert.False(string.IsNullOrWhiteSpace(sql), $"SQL for {diagnostic.Metadata.Id} is empty.");
            Assert.Contains("@maxRows", sql, StringComparison.Ordinal);

            var match = ForbiddenSqlKeywords().Match(sql);
            Assert.False(match.Success, $"Diagnostic {diagnostic.Metadata.Id} contains forbidden keyword '{match.Value}'.");
        }
    }

    [Fact]
    public void Parameter_validation_applies_defaults_and_accepts_json_elements()
    {
        var slow = DiagnosticCatalog.All.Single(d => d.Metadata.Id == "DIAG-SLOW-QUERIES");
        var defaultResult = DiagnosticParameters.Validate(slow.Metadata, null);
        Assert.True(defaultResult.IsValid);
        Assert.Equal(60, defaultResult.Values["lookbackMinutes"]);
        Assert.Equal(10, defaultResult.Values["top"]);

        using var doc = JsonDocument.Parse("""{"LOOKBACKMINUTES": 120, "top": 5}""");
        var raw = doc.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => (object?)p.Value);
        var jsonResult = DiagnosticParameters.Validate(slow.Metadata, raw);
        Assert.True(jsonResult.IsValid);
        Assert.Equal(120, jsonResult.Values["lookbackMinutes"]);
        Assert.Equal(5, jsonResult.Values["top"]);
    }

    [Fact]
    public void Parameter_validation_rejects_unknown_out_of_range_and_wrong_type()
    {
        var blocking = DiagnosticCatalog.All.Single(d => d.Metadata.Id == "DIAG-BLOCKING");

        var unknown = DiagnosticParameters.Validate(blocking.Metadata, new Dictionary<string, object?> { ["evil"] = 1 });
        Assert.False(unknown.IsValid);
        Assert.Contains(unknown.Errors, e => e.Contains("Unknown parameter", StringComparison.Ordinal));

        var tooHigh = DiagnosticParameters.Validate(blocking.Metadata, new Dictionary<string, object?> { ["minWaitSeconds"] = 9999 });
        Assert.False(tooHigh.IsValid);

        var wrongType = DiagnosticParameters.Validate(blocking.Metadata, new Dictionary<string, object?> { ["minWaitSeconds"] = "abc" });
        Assert.False(wrongType.IsValid);

        var jobs = DiagnosticCatalog.All.Single(d => d.Metadata.Id == "DIAG-JOB-FAILURES");
        var tooLong = DiagnosticParameters.Validate(jobs.Metadata, new Dictionary<string, object?> { ["jobName"] = new string('x', 81) });
        Assert.False(tooLong.IsValid);
    }

    [Fact]
    public void All_interpreters_return_none_on_empty_rows()
    {
        foreach (var diagnostic in DiagnosticCatalog.All)
        {
            var finding = diagnostic.Interpret([], false);
            Assert.Equal(FindingSeverity.None, finding.Severity);
        }
    }

    [Fact]
    public void Interpreters_flag_planted_symptom_rows()
    {
        var blocking = DiagnosticCatalog.All.Single(d => d.Metadata.Id == "DIAG-BLOCKING").Interpret(
            [new Dictionary<string, object?> { ["BlockedSessionId"] = 55, ["BlockingSessionId"] = 54, ["WaitTimeMs"] = 6000, ["WaitType"] = "LCK_M_X" }],
            false);
        Assert.Equal(FindingSeverity.Critical, blocking.Severity);

        var slowOk = DiagnosticCatalog.All.Single(d => d.Metadata.Id == "DIAG-SLOW-QUERIES").Interpret(
            [new Dictionary<string, object?> { ["QueryId"] = 1, ["AvgDurationMs"] = 15.0, ["MaxDurationMs"] = 20.0, ["ExecutionCount"] = 5 }],
            false);
        Assert.Equal(FindingSeverity.None, slowOk.Severity);

        var slowBad = DiagnosticCatalog.All.Single(d => d.Metadata.Id == "DIAG-SLOW-QUERIES").Interpret(
            [new Dictionary<string, object?> { ["QueryId"] = 2, ["AvgDurationMs"] = 1500.0, ["MaxDurationMs"] = 2000.0, ["ExecutionCount"] = 3 }],
            false);
        Assert.Equal(FindingSeverity.Critical, slowBad.Severity);

        var missingIdxNoise = DiagnosticCatalog.All.Single(d => d.Metadata.Id == "DIAG-MISSING-INDEX").Interpret(
            [new Dictionary<string, object?> { ["TableName"] = "dbo.Payments", ["EqualityColumns"] = "[Status]", ["ImpactScore"] = 70.4, ["UserSeeks"] = 1 }],
            false);
        Assert.Equal(FindingSeverity.None, missingIdxNoise.Severity);

        var missingIdx = DiagnosticCatalog.All.Single(d => d.Metadata.Id == "DIAG-MISSING-INDEX").Interpret(
            [new Dictionary<string, object?> { ["TableName"] = "dbo.Orders", ["EqualityColumns"] = "[CustomerId]", ["ImpactScore"] = 8000.0, ["UserSeeks"] = 12 }],
            false);
        Assert.Equal(FindingSeverity.Critical, missingIdx.Severity);

        var growth = DiagnosticCatalog.All.Single(d => d.Metadata.Id == "DIAG-TABLE-GROWTH").Interpret(
            [new Dictionary<string, object?> { ["TableName"] = "dbo.AuditEvents", ["StartMb"] = 2.5, ["EndMb"] = 98.5, ["GrowthPct"] = 3840.0 }],
            false);
        Assert.Equal(FindingSeverity.Critical, growth.Severity);

        var jobs = DiagnosticCatalog.All.Single(d => d.Metadata.Id == "DIAG-JOB-FAILURES").Interpret(
            [new Dictionary<string, object?> { ["IssueType"] = "FailedRun", ["JobName"] = "InventorySync", ["OccurredAt"] = "2026-11-30T11:00:00" }],
            false);
        Assert.Equal(FindingSeverity.Warning, jobs.Severity);

        var mismatch = DiagnosticCatalog.All.Single(d => d.Metadata.Id == "DIAG-STOCK-PAYMENT-MISMATCH").Interpret(
            [new Dictionary<string, object?> { ["MismatchType"] = "PaidWithoutStockMovement", ["OrderId"] = 9000001 }],
            false);
        Assert.Equal(FindingSeverity.Warning, mismatch.Severity);

        var dups = DiagnosticCatalog.All.Single(d => d.Metadata.Id == "DIAG-DUPLICATES").Interpret(
            [new Dictionary<string, object?> { ["EntityName"] = "dbo.Customers.Email", ["DuplicateKey"] = "a@b.c", ["DuplicateCount"] = 2 }],
            false);
        Assert.Equal(FindingSeverity.Warning, dups.Severity);

        var volNormal = DiagnosticCatalog.All.Single(d => d.Metadata.Id == "DIAG-VOLUME-SHIFT").Interpret(
            [new Dictionary<string, object?> { ["OrderChangePct"] = -5.0, ["ErrorSpikeRatio"] = 1.2, ["RecentOrders"] = 300, ["RecentErrors"] = 3 }],
            false);
        Assert.Equal(FindingSeverity.None, volNormal.Severity);

        var volSpike = DiagnosticCatalog.All.Single(d => d.Metadata.Id == "DIAG-VOLUME-SHIFT").Interpret(
            [new Dictionary<string, object?> { ["OrderChangePct"] = -95.0, ["ErrorSpikeRatio"] = 40.0, ["RecentOrders"] = 5, ["RecentErrors"] = 160 }],
            false);
        Assert.Equal(FindingSeverity.Critical, volSpike.Severity);
    }
}
