using IncidentCopilot.Infrastructure.ShopDb;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace IncidentCopilot.IntegrationTests;

[Collection("SqlServer")]
public sealed class SetupIntegrationTests(SqlServerFixture fixture)
{
    [Fact]
    public async Task Setup_creates_copilot_tables_and_seeds_60_incidents_idempotently()
    {
        var ct = TestContext.Current.CancellationToken;
        var diagPw = new SqlConnectionStringBuilder(fixture.DiagReaderConnectionString).Password;
        var appPw = new SqlConnectionStringBuilder(fixture.CopilotAppConnectionString).Password;

        await using (var master = new SqlConnection(fixture.MasterConnectionString))
        {
            await master.OpenAsync(ct);
            const string dropSql = """
                IF DB_ID(N'CopilotDb') IS NOT NULL
                BEGIN
                    ALTER DATABASE [CopilotDb] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                    DROP DATABASE [CopilotDb];
                END;
                """;
            await using var cmd = new SqlCommand(dropSql, master) { CommandTimeout = 60 };
            await cmd.ExecuteNonQueryAsync(ct);
        }

        SqlConnection.ClearAllPools();

        // First run: must create CopilotDb, tables, and seed all 60 incidents.
        await ShopDbInstaller.RunFullSetupAsync(
            fixture.MasterConnectionString,
            fixture.ShopAdminConnectionString,
            fixture.CopilotAdminConnectionString,
            diagPw,
            appPw,
            SeedScale.Test,
            cancellationToken: ct);

        await using (var db = fixture.CreateCopilotDbContext())
        {
            Assert.Equal(60, await db.Incidents.CountAsync(ct));
            Assert.True(await db.DiagnosticRuns.CountAsync(ct) >= 0);
            Assert.True(await db.Analyses.CountAsync(ct) >= 0);
            Assert.True(await db.LlmUsage.CountAsync(ct) >= 0);
        }

        // Second run: must be idempotent without duplicating incidents or throwing.
        await ShopDbInstaller.RunFullSetupAsync(
            fixture.MasterConnectionString,
            fixture.ShopAdminConnectionString,
            fixture.CopilotAdminConnectionString,
            diagPw,
            appPw,
            SeedScale.Test,
            cancellationToken: ct);

        await using (var db = fixture.CreateCopilotDbContext())
        {
            Assert.Equal(60, await db.Incidents.CountAsync(ct));
        }
    }
}
