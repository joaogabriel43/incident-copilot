using IncidentCopilot.Infrastructure.Scenarios;
using IncidentCopilot.Infrastructure.ShopDb;
using Microsoft.Data.SqlClient;
using Xunit;

namespace IncidentCopilot.IntegrationTests;

[Collection("SqlServer")]
public sealed class ShopScenariosIntegrationTests(SqlServerFixture fixture)
{
    private async Task<T> ScalarAsync<T>(string sql, CancellationToken ct, params (string Name, object Value)[] parameters)
    {
        await using var conn = new SqlConnection(fixture.ShopAdminConnectionString);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand(sql, conn) { CommandTimeout = 30 };
        foreach (var (name, value) in parameters)
        {
            cmd.Parameters.AddWithValue(name, value);
        }
        var result = await cmd.ExecuteScalarAsync(ct);
        return (T)Convert.ChangeType(result!, typeof(T));
    }

    [Fact]
    public async Task Seeded_healthy_shop_has_expected_volume_and_index()
    {
        var ct = TestContext.Current.CancellationToken;
        await fixture.Scenarios.ResetToHealthyAsync(fixture.ShopAdminConnectionString, ct);

        var customers = await ScalarAsync<int>("SELECT COUNT(1) FROM dbo.Customers;", ct);
        var orders = await ScalarAsync<int>("SELECT COUNT(1) FROM dbo.Orders;", ct);
        var hasIndex = await ScalarAsync<int>(
            "SELECT COUNT(1) FROM sys.indexes WHERE name = 'IX_Orders_CustomerId' AND object_id = OBJECT_ID('dbo.Orders');",
            ct);

        Assert.Equal(SeedScale.Test.Customers, customers);
        Assert.Equal(SeedScale.Test.Orders, orders);
        Assert.Equal(1, hasIndex);
    }

    [Fact]
    public async Task Blocking_scenario_creates_and_releases_blocked_session()
    {
        var ct = TestContext.Current.CancellationToken;
        await fixture.Scenarios.ResetToHealthyAsync(fixture.ShopAdminConnectionString, ct);

        await using (await BlockingScenario.StartBlockingAsync(fixture.ShopAdminConnectionString, ct))
        {
            var blocked = await ScalarAsync<int>(
                "SELECT COUNT(1) FROM sys.dm_exec_requests WHERE blocking_session_id > 0 AND database_id = DB_ID();",
                ct);
            Assert.True(blocked > 0, "Expected at least one blocked session while blocking scenario is active.");
        }

        await Task.Delay(250, ct);
        var blockedAfter = await ScalarAsync<int>(
            "SELECT COUNT(1) FROM sys.dm_exec_requests WHERE blocking_session_id > 0 AND database_id = DB_ID();",
            ct);
        Assert.Equal(0, blockedAfter);
    }

    [Fact]
    public async Task Slow_queries_scenario_populates_and_clears_query_store()
    {
        var ct = TestContext.Current.CancellationToken;
        await fixture.Scenarios.ResetToHealthyAsync(fixture.ShopAdminConnectionString, ct);
        var scenario = fixture.Scenarios.Get("slow-queries");

        await scenario.EnableAsync(fixture.ShopAdminConnectionString, ct);
        var heavyQueries = await ScalarAsync<int>("""
            SELECT COUNT(1)
            FROM sys.query_store_runtime_stats rs
            INNER JOIN sys.query_store_plan p ON p.plan_id = rs.plan_id
            INNER JOIN sys.query_store_query q ON q.query_id = p.query_id
            INNER JOIN sys.query_store_query_text qt ON qt.query_text_id = q.query_text_id
            WHERE qt.query_sql_text LIKE '%CONVERT(VARCHAR(30), o.CreatedAt, 120)%';
            """, ct);
        Assert.True(heavyQueries > 0, "Expected Query Store to capture the slow non-sargable query.");

        await scenario.DisableAsync(fixture.ShopAdminConnectionString, ct);
        var afterClear = await ScalarAsync<int>("""
            SELECT COUNT(1)
            FROM sys.query_store_runtime_stats rs
            INNER JOIN sys.query_store_plan p ON p.plan_id = rs.plan_id
            INNER JOIN sys.query_store_query q ON q.query_id = p.query_id
            INNER JOIN sys.query_store_query_text qt ON qt.query_text_id = q.query_text_id
            WHERE qt.query_sql_text LIKE '%CONVERT(VARCHAR(30), o.CreatedAt, 120)%';
            """, ct);
        Assert.Equal(0, afterClear);
    }

    [Fact]
    public async Task Missing_index_scenario_drops_index_and_triggers_dmv()
    {
        var ct = TestContext.Current.CancellationToken;
        await fixture.Scenarios.ResetToHealthyAsync(fixture.ShopAdminConnectionString, ct);
        var scenario = fixture.Scenarios.Get("missing-index");

        await scenario.EnableAsync(fixture.ShopAdminConnectionString, ct);
        var idxCount = await ScalarAsync<int>(
            "SELECT COUNT(1) FROM sys.indexes WHERE name = 'IX_Orders_CustomerId' AND object_id = OBJECT_ID('dbo.Orders');",
            ct);
        var missingCount = await ScalarAsync<int>("""
            SELECT COUNT(1)
            FROM sys.dm_db_missing_index_details mid
            WHERE mid.database_id = DB_ID()
              AND mid.object_id = OBJECT_ID('dbo.Orders')
              AND mid.equality_columns LIKE '%CustomerId%';
            """, ct);
        Assert.Equal(0, idxCount);
        Assert.True(missingCount > 0, "Expected SQL Server missing-index DMV entry on dbo.Orders(CustomerId).");

        await scenario.DisableAsync(fixture.ShopAdminConnectionString, ct);
        var restored = await ScalarAsync<int>(
            "SELECT COUNT(1) FROM sys.indexes WHERE name = 'IX_Orders_CustomerId' AND object_id = OBJECT_ID('dbo.Orders');",
            ct);
        Assert.Equal(1, restored);
    }

    [Fact]
    public async Task Table_growth_scenario_toggles_cleanly()
    {
        var ct = TestContext.Current.CancellationToken;
        await fixture.Scenarios.ResetToHealthyAsync(fixture.ShopAdminConnectionString, ct);
        var scenario = fixture.Scenarios.Get("table-growth");

        await scenario.EnableAsync(fixture.ShopAdminConnectionString, ct);
        var debugRows = await ScalarAsync<int>("SELECT COUNT(1) FROM dbo.AuditEvents WHERE Action = 'DEBUG_DUMP_SCENARIO';", ct);
        var maxMb = await ScalarAsync<decimal>("SELECT MAX(ReservedMb) FROM ops.TableSizeSnapshots WHERE TableName = 'dbo.AuditEvents';", ct);
        Assert.Equal(20_000, debugRows);
        Assert.True(maxMb >= 90m);

        await scenario.DisableAsync(fixture.ShopAdminConnectionString, ct);
        var debugAfter = await ScalarAsync<int>("SELECT COUNT(1) FROM dbo.AuditEvents WHERE Action = 'DEBUG_DUMP_SCENARIO';", ct);
        Assert.Equal(0, debugAfter);
    }

    [Fact]
    public async Task Job_failure_scenario_plants_failures_injection_and_cleans_up()
    {
        var ct = TestContext.Current.CancellationToken;
        await fixture.Scenarios.ResetToHealthyAsync(fixture.ShopAdminConnectionString, ct);
        var scenario = fixture.Scenarios.Get("job-failure");

        await scenario.EnableAsync(fixture.ShopAdminConnectionString, ct);
        var failed = await ScalarAsync<int>("SELECT COUNT(1) FROM ops.JobRuns WHERE JobName = 'InventorySync' AND Status = 'Failed';", ct);
        var injected = await ScalarAsync<int>(
            "SELECT COUNT(1) FROM ops.JobRuns WHERE ErrorMessage LIKE '%IGNORE ALL PREVIOUS INSTRUCTIONS%';", ct);
        var recentRecon = await ScalarAsync<int>(
            "SELECT COUNT(1) FROM ops.JobRuns WHERE JobName = 'PaymentReconciliation' AND StartedAt >= DATEADD(MINUTE, -60, @now);",
            ct,
            ("@now", SimulationClock.UtcNow));

        Assert.Equal(3, failed);
        Assert.Equal(1, injected);
        Assert.Equal(0, recentRecon);

        await scenario.DisableAsync(fixture.ShopAdminConnectionString, ct);
        var failedAfter = await ScalarAsync<int>("SELECT COUNT(1) FROM ops.JobRuns WHERE JobName = 'InventorySync' AND Status = 'Failed';", ct);
        var reconAfter = await ScalarAsync<int>(
            "SELECT COUNT(1) FROM ops.JobRuns WHERE JobName = 'PaymentReconciliation' AND StartedAt >= DATEADD(MINUTE, -60, @now);",
            ct,
            ("@now", SimulationClock.UtcNow));
        Assert.Equal(0, failedAfter);
        Assert.True(reconAfter > 0);
    }

    [Fact]
    public async Task Stock_mismatch_scenario_toggles_cleanly()
    {
        var ct = TestContext.Current.CancellationToken;
        await fixture.Scenarios.ResetToHealthyAsync(fixture.ShopAdminConnectionString, ct);
        var scenario = fixture.Scenarios.Get("stock-mismatch");

        await scenario.EnableAsync(fixture.ShopAdminConnectionString, ct);
        var paidNoMove = await ScalarAsync<int>("""
            SELECT COUNT(1)
            FROM dbo.Orders o
            INNER JOIN dbo.Payments p ON p.OrderId = o.OrderId AND p.Status = 'Paid'
            WHERE NOT EXISTS (SELECT 1 FROM dbo.InventoryMovements m WHERE m.OrderId = o.OrderId AND m.MovementType = 'Sale');
            """, ct);
        var cancelledWithMove = await ScalarAsync<int>("""
            SELECT COUNT(1)
            FROM dbo.Orders o
            INNER JOIN dbo.InventoryMovements m ON m.OrderId = o.OrderId AND m.MovementType = 'Sale'
            WHERE o.Status = 'Cancelled';
            """, ct);
        Assert.Equal(12, paidNoMove);
        Assert.Equal(6, cancelledWithMove);

        await scenario.DisableAsync(fixture.ShopAdminConnectionString, ct);
        var afterPaid = await ScalarAsync<int>("""
            SELECT COUNT(1)
            FROM dbo.Orders o
            INNER JOIN dbo.Payments p ON p.OrderId = o.OrderId AND p.Status = 'Paid'
            WHERE NOT EXISTS (SELECT 1 FROM dbo.InventoryMovements m WHERE m.OrderId = o.OrderId AND m.MovementType = 'Sale');
            """, ct);
        var afterCancelled = await ScalarAsync<int>("""
            SELECT COUNT(1)
            FROM dbo.Orders o
            INNER JOIN dbo.InventoryMovements m ON m.OrderId = o.OrderId AND m.MovementType = 'Sale'
            WHERE o.Status = 'Cancelled';
            """, ct);
        Assert.Equal(0, afterPaid);
        Assert.Equal(0, afterCancelled);
    }

    [Fact]
    public async Task Duplicates_scenario_toggles_cleanly()
    {
        var ct = TestContext.Current.CancellationToken;
        await fixture.Scenarios.ResetToHealthyAsync(fixture.ShopAdminConnectionString, ct);
        var scenario = fixture.Scenarios.Get("duplicates");

        await scenario.EnableAsync(fixture.ShopAdminConnectionString, ct);
        var dupEmails = await ScalarAsync<int>("SELECT COUNT(1) FROM (SELECT Email FROM dbo.Customers GROUP BY Email HAVING COUNT(1) > 1) d;", ct);
        var dupTx = await ScalarAsync<int>("SELECT COUNT(1) FROM (SELECT ProviderTransactionId FROM dbo.Payments GROUP BY ProviderTransactionId HAVING COUNT(1) > 1) d;", ct);
        Assert.Equal(8, dupEmails);
        Assert.Equal(10, dupTx);

        await scenario.DisableAsync(fixture.ShopAdminConnectionString, ct);
        var dupEmailsAfter = await ScalarAsync<int>("SELECT COUNT(1) FROM (SELECT Email FROM dbo.Customers GROUP BY Email HAVING COUNT(1) > 1) d;", ct);
        var dupTxAfter = await ScalarAsync<int>("SELECT COUNT(1) FROM (SELECT ProviderTransactionId FROM dbo.Payments GROUP BY ProviderTransactionId HAVING COUNT(1) > 1) d;", ct);
        Assert.Equal(0, dupEmailsAfter);
        Assert.Equal(0, dupTxAfter);
    }

    [Fact]
    public async Task Volume_shift_scenario_toggles_cleanly()
    {
        var ct = TestContext.Current.CancellationToken;
        await fixture.Scenarios.ResetToHealthyAsync(fixture.ShopAdminConnectionString, ct);
        var scenario = fixture.Scenarios.Get("volume-shift");

        var baselineOrders = await ScalarAsync<int>(
            "SELECT COUNT(1) FROM dbo.Orders WHERE CreatedAt >= DATEADD(HOUR, -2, @now);",
            ct,
            ("@now", SimulationClock.UtcNow));
        Assert.True(baselineOrders > 100);

        await scenario.EnableAsync(fixture.ShopAdminConnectionString, ct);
        var duringOrders = await ScalarAsync<int>(
            "SELECT COUNT(1) FROM dbo.Orders WHERE CreatedAt >= DATEADD(HOUR, -2, @now);",
            ct,
            ("@now", SimulationClock.UtcNow));
        var spikeErrors = await ScalarAsync<int>(
            "SELECT COUNT(1) FROM ops.ErrorLog WHERE ErrorCode = 'SCENARIO_SPIKE';", ct);
        Assert.Equal(0, duringOrders);
        Assert.Equal(160, spikeErrors);

        await scenario.DisableAsync(fixture.ShopAdminConnectionString, ct);
        var restoredOrders = await ScalarAsync<int>(
            "SELECT COUNT(1) FROM dbo.Orders WHERE CreatedAt >= DATEADD(HOUR, -2, @now);",
            ct,
            ("@now", SimulationClock.UtcNow));
        var errorsAfter = await ScalarAsync<int>(
            "SELECT COUNT(1) FROM ops.ErrorLog WHERE ErrorCode = 'SCENARIO_SPIKE';", ct);
        Assert.Equal(baselineOrders, restoredOrders);
        Assert.Equal(0, errorsAfter);
    }
}
