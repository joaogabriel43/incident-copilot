using System.Security.Cryptography;
using IncidentCopilot.Infrastructure.Diagnostics;
using IncidentCopilot.Infrastructure.Persistence;
using IncidentCopilot.Infrastructure.Scenarios;
using IncidentCopilot.Infrastructure.ShopDb;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Testcontainers.MsSql;
using Xunit;

namespace IncidentCopilot.IntegrationTests;

public sealed class SqlServerFixture : IAsyncLifetime
{
    private readonly MsSqlContainer _container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2025-latest")
        .WithEnvironment("MSSQL_MEMORY_LIMIT_MB", "2560")
        .Build();

    public string MasterConnectionString { get; private set; } = string.Empty;
    public string ShopAdminConnectionString { get; private set; } = string.Empty;
    public string CopilotAdminConnectionString { get; private set; } = string.Empty;
    public string DiagReaderConnectionString { get; private set; } = string.Empty;
    public string CopilotAppConnectionString { get; private set; } = string.Empty;
    public ScenarioManager Scenarios { get; } = new();

    public CopilotDbContext CreateCopilotDbContext()
    {
        var options = new DbContextOptionsBuilder<CopilotDbContext>()
            .UseSqlServer(CopilotAppConnectionString)
            .Options;
        return new CopilotDbContext(options);
    }

    public DiagnosticRunner CreateDiagnosticRunner()
        => new(DiagReaderConnectionString, CreateCopilotDbContext);

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();

        var baseBuilder = new SqlConnectionStringBuilder(_container.GetConnectionString())
        {
            TrustServerCertificate = true,
            Encrypt = false
        };

        baseBuilder.InitialCatalog = "master";
        MasterConnectionString = baseBuilder.ConnectionString;

        baseBuilder.InitialCatalog = "ShopDb";
        ShopAdminConnectionString = baseBuilder.ConnectionString;

        baseBuilder.InitialCatalog = "CopilotDb";
        CopilotAdminConnectionString = baseBuilder.ConnectionString;

        await ShopDbInstaller.EnsureCreatedAsync(MasterConnectionString, ShopAdminConnectionString);
        await ShopDbInstaller.EnsureCopilotDbCreatedAsync(MasterConnectionString);

        var diagPassword = GenerateStrongPassword();
        var appPassword = GenerateStrongPassword();
        await ShopDbInstaller.ProvisionLoginsAsync(
            MasterConnectionString,
            ShopAdminConnectionString,
            CopilotAdminConnectionString,
            diagPassword,
            appPassword);

        var diagBuilder = new SqlConnectionStringBuilder(ShopAdminConnectionString)
        {
            UserID = "diag_reader",
            Password = diagPassword
        };
        DiagReaderConnectionString = diagBuilder.ConnectionString;

        var appBuilder = new SqlConnectionStringBuilder(CopilotAdminConnectionString)
        {
            UserID = "copilot_app",
            Password = appPassword
        };
        CopilotAppConnectionString = appBuilder.ConnectionString;

        await using (var copilotDb = CreateCopilotDbContext())
        {
            await copilotDb.Database.EnsureCreatedAsync();
        }

        await ShopDbSeeder.SeedAsync(ShopAdminConnectionString, SeedScale.Test);
    }

    public async ValueTask DisposeAsync()
    {
        await _container.DisposeAsync();
    }

    private static string GenerateStrongPassword()
    {
        const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz23456789";
        var bytes = RandomNumberGenerator.GetBytes(20);
        return "Ic1!" + new string(bytes.Select(b => chars[b % chars.Length]).ToArray());
    }
}

[CollectionDefinition("SqlServer", DisableParallelization = true)]
public sealed class SqlServerCollection : ICollectionFixture<SqlServerFixture>;
