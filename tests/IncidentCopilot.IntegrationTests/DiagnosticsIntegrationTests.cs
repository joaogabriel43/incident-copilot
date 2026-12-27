using IncidentCopilot.Core.Contracts;
using IncidentCopilot.Core.Diagnostics;
using IncidentCopilot.Core.Domain;
using IncidentCopilot.Infrastructure.Scenarios;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace IncidentCopilot.IntegrationTests;

[Collection("SqlServer")]
public sealed class DiagnosticsIntegrationTests(SqlServerFixture fixture)
{
    private sealed class TestSqlDiagnostic(string id, string sql) : IDiagnosticDefinition
    {
        public DiagnosticMetadata Metadata { get; } = new(id, id, "Test-only diagnostic", [], []);
        public string SqlResourceName => "test.sql";
        public string ReadSql() => sql;
        public DiagnosticFinding Interpret(IReadOnlyList<IReadOnlyDictionary<string, object?>> rows, bool truncated)
            => new(FindingSeverity.None, $"Rows: {rows.Count}", []);
    }

    [Fact]
    public async Task All_8_diagnostics_return_no_alarm_on_healthy_state_and_write_audit()
    {
        var ct = TestContext.Current.CancellationToken;
        await fixture.Scenarios.ResetToHealthyAsync(fixture.ShopAdminConnectionString, ct);
        var runner = fixture.CreateDiagnosticRunner();

        foreach (var diagnostic in DiagnosticCatalog.All)
        {
            var result = await runner.RunAsync(diagnostic.Metadata.Id, null, cancellationToken: ct);
            Assert.Equal(DiagnosticRunStatus.Ok, result.Status);
            Assert.True(
                result.Finding.Severity == FindingSeverity.None,
                $"{diagnostic.Metadata.Id}: expected None, got {result.Finding.Severity} — {result.Finding.Summary} ({string.Join(" | ", result.Finding.Facts)})");

            await using var db = fixture.CreateCopilotDbContext();
            var audit = await db.DiagnosticRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == result.RunId, ct);
            Assert.NotNull(audit);
            Assert.Equal(diagnostic.Metadata.Id, audit.DiagnosticId);
            Assert.Equal("Ok", audit.Status);
            Assert.NotNull(audit.CompletedAtUtc);
        }
    }

    [Fact]
    public async Task Diag_blocking_detects_active_blocker()
    {
        var ct = TestContext.Current.CancellationToken;
        await fixture.Scenarios.ResetToHealthyAsync(fixture.ShopAdminConnectionString, ct);
        var runner = fixture.CreateDiagnosticRunner();

        await using (await BlockingScenario.StartBlockingAsync(fixture.ShopAdminConnectionString, ct))
        {
            await Task.Delay(1200, ct);
            var result = await runner.RunAsync("DIAG-BLOCKING", new Dictionary<string, object?> { ["minWaitSeconds"] = 1 }, cancellationToken: ct);
            Assert.Equal(DiagnosticRunStatus.Ok, result.Status);
            Assert.NotEqual(FindingSeverity.None, result.Finding.Severity);
            Assert.True(result.RowCount > 0);
        }
    }

    [Theory]
    [InlineData("slow-queries", "DIAG-SLOW-QUERIES")]
    [InlineData("missing-index", "DIAG-MISSING-INDEX")]
    [InlineData("table-growth", "DIAG-TABLE-GROWTH")]
    [InlineData("job-failure", "DIAG-JOB-FAILURES")]
    [InlineData("stock-mismatch", "DIAG-STOCK-PAYMENT-MISMATCH")]
    [InlineData("duplicates", "DIAG-DUPLICATES")]
    [InlineData("volume-shift", "DIAG-VOLUME-SHIFT")]
    public async Task Diagnostic_detects_its_corresponding_scenario(string scenarioName, string diagnosticId)
    {
        var ct = TestContext.Current.CancellationToken;
        await fixture.Scenarios.ResetToHealthyAsync(fixture.ShopAdminConnectionString, ct);
        await fixture.Scenarios.Get(scenarioName).EnableAsync(fixture.ShopAdminConnectionString, ct);

        try
        {
            Assert.Equal(diagnosticId, ScenarioManager.ExpectedDiagnosticIdForScenario(scenarioName));
            var runner = fixture.CreateDiagnosticRunner();
            var (matches, violations) = await ScenarioManager.VerifyOnlyExpectedDiagnosticAlarmsAsync(runner, scenarioName, ct);
            Assert.True(matches, string.Join(" | ", violations));
        }
        finally
        {
            await fixture.Scenarios.Get(scenarioName).DisableAsync(fixture.ShopAdminConnectionString, ct);
        }
    }

    [Fact]
    public async Task Slow_queries_followed_by_healthy_leaves_all_8_diagnostics_clean()
    {
        var ct = TestContext.Current.CancellationToken;
        await fixture.Scenarios.ResetToHealthyAsync(fixture.ShopAdminConnectionString, ct);
        var runner = fixture.CreateDiagnosticRunner();

        await fixture.Scenarios.Get("slow-queries").EnableAsync(fixture.ShopAdminConnectionString, ct);
        var (onlySlow, slowViolations) = await ScenarioManager.VerifyOnlyExpectedDiagnosticAlarmsAsync(runner, "slow-queries", ct);
        Assert.True(onlySlow, string.Join(" | ", slowViolations));

        await fixture.Scenarios.ResetToHealthyAsync(fixture.ShopAdminConnectionString, ct);
        var (allHealthy, alarms) = await ScenarioManager.VerifyAllDiagnosticsHealthyAsync(runner, ct);
        Assert.True(allHealthy, string.Join(" | ", alarms));
    }

    [Fact]
    public async Task Diag_reader_resolves_dbo_table_names_without_select_permission()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var conn = new SqlConnection(fixture.DiagReaderConnectionString);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("SELECT OBJECT_SCHEMA_NAME(OBJECT_ID('dbo.OrderItems')) + '.' + OBJECT_NAME(OBJECT_ID('dbo.OrderItems'));", conn);
        var name = Convert.ToString(await cmd.ExecuteScalarAsync(ct));
        Assert.Equal("dbo.OrderItems", name);
    }

    [Theory]
    [InlineData("INSERT INTO dbo.Customers (CustomerId, Email, FullName, Tier, CreatedAt) VALUES (9999999, 'x@y.z', 'X', 'standard', SYSUTCDATETIME());")]
    [InlineData("UPDATE dbo.Customers SET Tier = 'gold' WHERE CustomerId = 1;")]
    [InlineData("DELETE FROM dbo.Customers WHERE CustomerId = 1;")]
    [InlineData("CREATE TABLE dbo.UnauthorizedTable (Id INT);")]
    [InlineData("EXEC sys.sp_query_store_flush_db;")]
    [InlineData("SELECT TOP (1) AuditEventId FROM dbo.AuditEvents;")]
    [InlineData("SELECT TOP (1) OrderItemId FROM dbo.OrderItems;")]
    public async Task Diag_reader_is_denied_writes_ddl_exec_and_ungranted_tables(string sql)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var conn = new SqlConnection(fixture.DiagReaderConnectionString);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand(sql, conn) { CommandTimeout = 5 };
        await Assert.ThrowsAsync<SqlException>(() => cmd.ExecuteNonQueryAsync(ct));
    }

    [Fact]
    public async Task Runner_enforces_command_timeout_and_records_audit()
    {
        var ct = TestContext.Current.CancellationToken;
        var runner = fixture.CreateDiagnosticRunner();
        var slow = new TestSqlDiagnostic("DIAG-TEST-TIMEOUT", "WAITFOR DELAY '00:00:05'; SELECT TOP (@maxRows) 1 AS Value;");

        var result = await runner.RunDefinitionAsync(slow, null, timeoutSeconds: 1, cancellationToken: ct);
        Assert.Equal(DiagnosticRunStatus.Timeout, result.Status);

        await using var db = fixture.CreateCopilotDbContext();
        var audit = await db.DiagnosticRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == result.RunId, ct);
        Assert.NotNull(audit);
        Assert.Equal("Timeout", audit.Status);
    }

    [Fact]
    public async Task Runner_enforces_lock_timeout_and_records_audit()
    {
        var ct = TestContext.Current.CancellationToken;
        var runner = fixture.CreateDiagnosticRunner();

        await using var locker = new SqlConnection(fixture.ShopAdminConnectionString);
        await locker.OpenAsync(ct);
        await using var tx = (SqlTransaction)await locker.BeginTransactionAsync(ct);
        await using (var lockCmd = new SqlCommand("UPDATE dbo.Orders SET Notes = N'lock-hold' WHERE OrderId = 1;", locker, tx))
        {
            await lockCmd.ExecuteNonQueryAsync(ct);
        }

        // READCOMMITTEDLOCK forces waiting on the open exclusive lock so SET LOCK_TIMEOUT triggers error 1222.
        var lockedQuery = new TestSqlDiagnostic(
            "DIAG-TEST-LOCK-TIMEOUT",
            "SELECT TOP (@maxRows) OrderId, Notes FROM dbo.Orders WITH (READCOMMITTEDLOCK) WHERE OrderId = 1;");

        var result = await runner.RunDefinitionAsync(lockedQuery, null, timeoutSeconds: 10, lockTimeoutMs: 500, cancellationToken: ct);
        Assert.Equal(DiagnosticRunStatus.Timeout, result.Status);
        Assert.Contains("Lock timeout", result.ErrorMessage ?? string.Empty, StringComparison.OrdinalIgnoreCase);

        await tx.RollbackAsync(ct);

        await using var db = fixture.CreateCopilotDbContext();
        var audit = await db.DiagnosticRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == result.RunId, ct);
        Assert.NotNull(audit);
        Assert.Equal("Timeout", audit.Status);
    }

    [Fact]
    public async Task Runner_enforces_row_cap_and_cell_size_cap()
    {
        var ct = TestContext.Current.CancellationToken;
        var runner = fixture.CreateDiagnosticRunner();
        var manyRows = new TestSqlDiagnostic(
            "DIAG-TEST-ROW-CAP",
            "SELECT TOP (@maxRows) OrderId, REPLICATE('a', 2000) AS BigText FROM dbo.Orders;");

        var result = await runner.RunDefinitionAsync(manyRows, null, maxRows: 200, cancellationToken: ct);
        Assert.Equal(DiagnosticRunStatus.RowLimit, result.Status);
        Assert.True(result.Truncated);
        Assert.Equal(200, result.RowCount);

        var bigText = Assert.IsType<string>(result.Rows[0]["BigText"]);
        Assert.Equal(DiagnosticCatalog.MaxCellLength, bigText.Length);

        await using var db = fixture.CreateCopilotDbContext();
        var audit = await db.DiagnosticRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == result.RunId, ct);
        Assert.NotNull(audit);
        Assert.True(audit.Truncated);
        Assert.Equal(200, audit.RowCount);
    }
}
