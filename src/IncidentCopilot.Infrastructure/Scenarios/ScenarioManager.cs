using IncidentCopilot.Core.Diagnostics;
using IncidentCopilot.Core.Domain;
using IncidentCopilot.Infrastructure.Diagnostics;
using Microsoft.Data.SqlClient;

namespace IncidentCopilot.Infrastructure.Scenarios;

public sealed class ScenarioManager
{
    private readonly IReadOnlyDictionary<string, IShopScenario> _scenarios;

    public ScenarioManager()
    {
        IShopScenario[] all =
        [
            new BlockingScenario(),
            new SlowQueriesScenario(),
            new MissingIndexScenario(),
            new TableGrowthScenario(),
            new JobFailureScenario(),
            new StockMismatchScenario(),
            new DuplicatesScenario(),
            new VolumeShiftScenario()
        ];

        _scenarios = all.ToDictionary(s => s.Name, StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyCollection<IShopScenario> All => [.. _scenarios.Values];

    public IShopScenario Get(string name)
    {
        if (!_scenarios.TryGetValue(name, out var scenario))
        {
            throw new ArgumentException($"Unknown scenario '{name}'. Valid scenarios: {string.Join(", ", _scenarios.Keys)}", nameof(name));
        }

        return scenario;
    }

    public static string? ExpectedDiagnosticIdForScenario(string scenarioName)
        => scenarioName.Trim().ToLowerInvariant() switch
        {
            "healthy" => null,
            "blocking" => "DIAG-BLOCKING",
            "slow-queries" => "DIAG-SLOW-QUERIES",
            "missing-index" => "DIAG-MISSING-INDEX",
            "table-growth" => "DIAG-TABLE-GROWTH",
            "job-failure" => "DIAG-JOB-FAILURES",
            "stock-mismatch" => "DIAG-STOCK-PAYMENT-MISMATCH",
            "duplicates" => "DIAG-DUPLICATES",
            "volume-shift" => "DIAG-VOLUME-SHIFT",
            _ => throw new ArgumentException($"Unknown scenario '{scenarioName}'.", nameof(scenarioName))
        };

    public async Task ResetToHealthyAsync(string shopConnectionString, CancellationToken cancellationToken = default)
    {
        foreach (var scenario in _scenarios.Values)
        {
            if (string.Equals(scenario.Name, "slow-queries", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            await scenario.DisableAsync(shopConnectionString, cancellationToken);
        }

        // Cycle OFFLINE/ONLINE ONLY when SQL Server actually has cached missing-index DMV rows for this DB.
        var csb = new SqlConnectionStringBuilder(shopConnectionString);
        var dbName = string.IsNullOrWhiteSpace(csb.InitialCatalog) ? "ShopDb" : csb.InitialCatalog;
        var escapedDb = dbName.Replace("]", "]]", StringComparison.Ordinal);
        var masterCsb = new SqlConnectionStringBuilder(shopConnectionString) { InitialCatalog = "master" };

        var needsDmvCycle = false;
        await using (var masterCheck = new SqlConnection(masterCsb.ConnectionString))
        {
            await masterCheck.OpenAsync(cancellationToken);
            await using var dmvCmd = new SqlCommand(
                "SELECT COUNT(1) FROM sys.dm_db_missing_index_details WHERE database_id = DB_ID(@dbName);",
                masterCheck)
            { CommandTimeout = 15 };
            dmvCmd.Parameters.AddWithValue("@dbName", dbName);
            needsDmvCycle = Convert.ToInt32(await dmvCmd.ExecuteScalarAsync(cancellationToken)) > 0;
        }

        if (needsDmvCycle)
        {
            SqlConnection.ClearAllPools();

            await using (var master = new SqlConnection(masterCsb.ConnectionString))
            {
                await master.OpenAsync(cancellationToken);
                var cycleSql = $"""
                    ALTER DATABASE [{escapedDb}] SET OFFLINE WITH ROLLBACK IMMEDIATE;
                    ALTER DATABASE [{escapedDb}] SET ONLINE;
                    """;
                await using (var cycleCmd = new SqlCommand(cycleSql, master) { CommandTimeout = 60 })
                {
                    await cycleCmd.ExecuteNonQueryAsync(cancellationToken);
                }

                // Confirm database is fully ONLINE before reconnecting.
                for (var i = 0; i < 60; i++)
                {
                    await using var stateCmd = new SqlCommand(
                        "SELECT state_desc FROM sys.databases WHERE name = @dbName;",
                        master)
                    { CommandTimeout = 15 };
                    stateCmd.Parameters.AddWithValue("@dbName", dbName);
                    var state = Convert.ToString(await stateCmd.ExecuteScalarAsync(cancellationToken));
                    if (string.Equals(state, "ONLINE", StringComparison.OrdinalIgnoreCase))
                    {
                        break;
                    }
                    await Task.Delay(100, cancellationToken);
                }
            }

            SqlConnection.ClearAllPools();
        }

        // Clear Query Store last so cleanup DDL/DML does not linger as a slow query.
        await _scenarios["slow-queries"].DisableAsync(shopConnectionString, cancellationToken);

        // Warm up a connection after reset so cold-start latency does not trip diagnostic timeouts.
        await using var warm = new SqlConnection(shopConnectionString);
        await warm.OpenAsync(cancellationToken);
        await using var warmCmd = new SqlCommand("SELECT 1;", warm) { CommandTimeout = 30 };
        await warmCmd.ExecuteScalarAsync(cancellationToken);
    }

    private static async Task<IncidentCopilot.Core.Contracts.DiagnosticExecutionResult> RunWithTimeoutRetryAsync(
        DiagnosticRunner runner,
        string diagnosticId,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            var result = await runner.RunAsync(diagnosticId, null, timeoutSeconds: 15, analysisId: null, cancellationToken);
            if (result.Status == DiagnosticRunStatus.Timeout && attempt < 3)
            {
                await Task.Delay(2000, cancellationToken);
                continue;
            }
            return result;
        }
    }

    public static async Task<(bool AllHealthy, IReadOnlyList<string> Alarms)> VerifyAllDiagnosticsHealthyAsync(
        DiagnosticRunner runner,
        CancellationToken cancellationToken = default)
    {
        var alarms = new List<string>();
        foreach (var diagnostic in DiagnosticCatalog.All)
        {
            var result = await RunWithTimeoutRetryAsync(runner, diagnostic.Metadata.Id, cancellationToken);
            if (result.Status is not (DiagnosticRunStatus.Ok or DiagnosticRunStatus.RowLimit)
                || result.Finding.Severity != FindingSeverity.None)
            {
                alarms.Add($"{diagnostic.Metadata.Id}: status={result.Status}, severity={result.Finding.Severity}, summary={result.Finding.Summary}");
            }
        }

        return (alarms.Count == 0, alarms);
    }

    public static async Task<(bool MatchesExpected, IReadOnlyList<string> Violations)> VerifyOnlyExpectedDiagnosticAlarmsAsync(
        DiagnosticRunner runner,
        string scenarioName,
        CancellationToken cancellationToken = default)
    {
        var expectedDiagId = ExpectedDiagnosticIdForScenario(scenarioName);
        var violations = new List<string>();

        foreach (var diagnostic in DiagnosticCatalog.All)
        {
            var id = diagnostic.Metadata.Id;
            var result = await RunWithTimeoutRetryAsync(runner, id, cancellationToken);
            var isHealthy = result.Status is DiagnosticRunStatus.Ok or DiagnosticRunStatus.RowLimit
                && result.Finding.Severity == FindingSeverity.None;

            if (string.Equals(id, expectedDiagId, StringComparison.Ordinal))
            {
                if (isHealthy)
                {
                    violations.Add($"EXPECTED ALARM MISSING: {id} returned status={result.Status}, severity={result.Finding.Severity} for scenario '{scenarioName}'.");
                }
            }
            else if (!isHealthy)
            {
                violations.Add($"UNEXPECTED ALARM: {id} returned status={result.Status}, severity={result.Finding.Severity}, summary={result.Finding.Summary} for scenario '{scenarioName}'.");
            }
        }

        return (violations.Count == 0, violations);
    }
}
