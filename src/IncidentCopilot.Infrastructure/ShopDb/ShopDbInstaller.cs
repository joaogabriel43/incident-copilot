using System.Reflection;
using IncidentCopilot.Infrastructure.Persistence;
using IncidentCopilot.Infrastructure.Retrieval;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace IncidentCopilot.Infrastructure.ShopDb;

public sealed class ShopDbInstaller
{
    public static async Task EnsureCreatedAsync(string masterConnectionString, string shopConnectionString, CancellationToken cancellationToken = default)
    {
        await using (var master = new SqlConnection(masterConnectionString))
        {
            await master.OpenAsync(cancellationToken);
            const string createDbSql = """
                IF DB_ID(N'ShopDb') IS NULL
                BEGIN
                    CREATE DATABASE [ShopDb];
                END;
                """;
            await using var cmd = new SqlCommand(createDbSql, master) { CommandTimeout = 60 };
            await cmd.ExecuteNonQueryAsync(cancellationToken);

            const string enableQsSql = """
                ALTER DATABASE [ShopDb] SET RECOVERY SIMPLE;
                ALTER DATABASE [ShopDb] SET QUERY_STORE = ON (
                    OPERATION_MODE = READ_WRITE,
                    QUERY_CAPTURE_MODE = ALL,
                    INTERVAL_LENGTH_MINUTES = 1,
                    DATA_FLUSH_INTERVAL_SECONDS = 60,
                    MAX_STORAGE_SIZE_MB = 256
                );
                """;
            await using var qsCmd = new SqlCommand(enableQsSql, master) { CommandTimeout = 60 };
            await qsCmd.ExecuteNonQueryAsync(cancellationToken);
        }

        var schemaSql = ReadEmbeddedSql("ShopDb.001-schema.sql");
        await using var shop = new SqlConnection(shopConnectionString);
        await shop.OpenAsync(cancellationToken);
        await using var schemaCmd = new SqlCommand(schemaSql, shop) { CommandTimeout = 120 };
        await schemaCmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public static async Task EnsureCopilotDbCreatedAsync(string masterConnectionString, CancellationToken cancellationToken = default)
    {
        await using var master = new SqlConnection(masterConnectionString);
        await master.OpenAsync(cancellationToken);
        const string sql = """
            IF DB_ID(N'CopilotDb') IS NULL
            BEGIN
                CREATE DATABASE [CopilotDb];
            END;
            """;
        await using var cmd = new SqlCommand(sql, master) { CommandTimeout = 60 };
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public static async Task ProvisionLoginsAsync(
        string masterConnectionString,
        string shopConnectionString,
        string copilotConnectionString,
        string diagReaderPassword,
        string copilotAppPassword,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(diagReaderPassword);
        ArgumentException.ThrowIfNullOrWhiteSpace(copilotAppPassword);

        var escapedDiag = diagReaderPassword.Replace("'", "''", StringComparison.Ordinal);
        var escapedApp = copilotAppPassword.Replace("'", "''", StringComparison.Ordinal);

        await using (var master = new SqlConnection(masterConnectionString))
        {
            await master.OpenAsync(cancellationToken);
            var loginSql = $"""
                IF NOT EXISTS (SELECT 1 FROM sys.server_principals WHERE name = N'diag_reader')
                    CREATE LOGIN [diag_reader] WITH PASSWORD = N'{escapedDiag}', CHECK_POLICY = ON;
                ELSE
                    ALTER LOGIN [diag_reader] WITH PASSWORD = N'{escapedDiag}';

                IF NOT EXISTS (SELECT 1 FROM sys.server_principals WHERE name = N'copilot_app')
                    CREATE LOGIN [copilot_app] WITH PASSWORD = N'{escapedApp}', CHECK_POLICY = ON;
                ELSE
                    ALTER LOGIN [copilot_app] WITH PASSWORD = N'{escapedApp}';

                GRANT VIEW SERVER PERFORMANCE STATE TO [diag_reader];
                """;
            await using var cmd = new SqlCommand(loginSql, master) { CommandTimeout = 30 };
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var shop = new SqlConnection(shopConnectionString))
        {
            await shop.OpenAsync(cancellationToken);
            const string shopGrants = """
                IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N'diag_reader')
                    CREATE USER [diag_reader] FOR LOGIN [diag_reader];

                GRANT SELECT ON dbo.Orders TO [diag_reader];
                GRANT SELECT ON dbo.Payments TO [diag_reader];
                GRANT SELECT ON dbo.InventoryMovements TO [diag_reader];
                GRANT SELECT ON dbo.Customers TO [diag_reader];
                GRANT SELECT ON ops.JobSchedules TO [diag_reader];
                GRANT SELECT ON ops.JobRuns TO [diag_reader];
                GRANT SELECT ON ops.ErrorLog TO [diag_reader];
                GRANT SELECT ON ops.TableSizeSnapshots TO [diag_reader];
                GRANT SELECT ON ops.SimulationClock TO [diag_reader];
                GRANT VIEW DEFINITION ON SCHEMA::dbo TO [diag_reader];
                GRANT VIEW DATABASE PERFORMANCE STATE TO [diag_reader];

                DENY INSERT, UPDATE, DELETE, EXECUTE, ALTER TO [diag_reader];
                """;
            await using var cmd = new SqlCommand(shopGrants, shop) { CommandTimeout = 30 };
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var copilot = new SqlConnection(copilotConnectionString))
        {
            await copilot.OpenAsync(cancellationToken);
            const string copilotGrants = """
                IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N'copilot_app')
                    CREATE USER [copilot_app] FOR LOGIN [copilot_app];

                ALTER ROLE db_datareader ADD MEMBER [copilot_app];
                ALTER ROLE db_datawriter ADD MEMBER [copilot_app];
                ALTER ROLE db_ddladmin ADD MEMBER [copilot_app];
                """;
            await using var cmd = new SqlCommand(copilotGrants, copilot) { CommandTimeout = 30 };
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    public static async Task EnsureCopilotDbSchemaAndSeedIncidentsAsync(
        string copilotConnectionString,
        string? repoRoot = null,
        CancellationToken cancellationToken = default)
    {
        var resolvedRoot = repoRoot ?? DatasetLoader.FindRepoRoot();
        var incidents = DatasetLoader.LoadIncidents(resolvedRoot);
        var incEmbeds = DatasetLoader.LoadIncidentEmbeddings(resolvedRoot);

        var options = new DbContextOptionsBuilder<CopilotDbContext>()
            .UseSqlServer(copilotConnectionString)
            .Options;

        await using var db = new CopilotDbContext(options);
        await db.Database.EnsureCreatedAsync(cancellationToken);
        await HybridIncidentSearch.SeedIncidentsAsync(db, incidents, incEmbeds, cancellationToken);
    }

    public static async Task RunFullSetupAsync(
        string masterConnectionString,
        string shopConnectionString,
        string copilotAdminConnectionString,
        string diagReaderPassword,
        string copilotAppPassword,
        SeedScale? scale = null,
        string? repoRoot = null,
        CancellationToken cancellationToken = default)
    {
        await EnsureCreatedAsync(masterConnectionString, shopConnectionString, cancellationToken);
        await EnsureCopilotDbCreatedAsync(masterConnectionString, cancellationToken);
        await ProvisionLoginsAsync(
            masterConnectionString,
            shopConnectionString,
            copilotAdminConnectionString,
            diagReaderPassword,
            copilotAppPassword,
            cancellationToken);
        await ShopDbSeeder.SeedAsync(shopConnectionString, scale ?? SeedScale.Default, cancellationToken);

        var copilotAppConnectionString = new SqlConnectionStringBuilder(copilotAdminConnectionString)
        {
            UserID = "copilot_app",
            Password = copilotAppPassword
        }.ConnectionString;
        await EnsureCopilotDbSchemaAndSeedIncidentsAsync(copilotAppConnectionString, repoRoot, cancellationToken);
    }

    private static string ReadEmbeddedSql(string resourceName)
    {
        var assembly = Assembly.GetExecutingAssembly();
        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Embedded SQL resource '{resourceName}' not found.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
