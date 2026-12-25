using IncidentCopilot.Infrastructure.Scenarios;
using IncidentCopilot.Infrastructure.ShopDb;

static string GetEnvOrThrow(string name) =>
    Environment.GetEnvironmentVariable(name)
    ?? throw new InvalidOperationException($"Required environment variable '{name}' is not set.");

static (string Master, string Shop, string Copilot) BuildConnectionStrings()
{
    var saPassword = GetEnvOrThrow("SA_PASSWORD");
    var host = Environment.GetEnvironmentVariable("SQL_HOST") ?? "127.0.0.1,14333";
    var basePart = $"Server={host};User Id=sa;Password={saPassword};TrustServerCertificate=True;Encrypt=False;";
    return (
        Master: $"{basePart}Database=master;",
        Shop: $"{basePart}Database=ShopDb;",
        Copilot: $"{basePart}Database=CopilotDb;"
    );
}

if (args.Length == 0)
{
    Console.WriteLine("Usage: IncidentCopilot.Evals <setup|seed|scenario> [options]");
    return 1;
}

var command = args[0].ToLowerInvariant();
switch (command)
{
    case "setup":
    {
        var (master, shop, copilot) = BuildConnectionStrings();
        var diagPw = GetEnvOrThrow("DIAG_READER_PASSWORD");
        var appPw = GetEnvOrThrow("COPILOT_APP_PASSWORD");
        Console.WriteLine("Creating ShopDb and CopilotDb...");
        await ShopDbInstaller.EnsureCreatedAsync(master, shop);
        await ShopDbInstaller.EnsureCopilotDbCreatedAsync(master);
        Console.WriteLine("Provisioning diag_reader and copilot_app logins...");
        await ShopDbInstaller.ProvisionLoginsAsync(master, shop, copilot, diagPw, appPw);
        Console.WriteLine("Seeding ShopDb (default scale)...");
        await ShopDbSeeder.SeedAsync(shop, SeedScale.Default);
        Console.WriteLine("Setup complete.");
        return 0;
    }
    case "seed":
    {
        var (_, shop, _) = BuildConnectionStrings();
        var scale = args.Contains("--test-scale", StringComparer.OrdinalIgnoreCase)
            ? SeedScale.Test
            : SeedScale.Default;
        await ShopDbSeeder.SeedAsync(shop, scale);
        Console.WriteLine($"Seeded ShopDb ({scale.Orders} orders).");
        return 0;
    }
    case "scenario":
    {
        if (args.Length < 2)
        {
            Console.WriteLine("Usage: scenario <list|healthy|on <name> [--seconds N]|off <name>>");
            return 1;
        }

        var manager = new ScenarioManager();
        var sub = args[1].ToLowerInvariant();
        if (sub == "list")
        {
            foreach (var s in manager.All)
            {
                Console.WriteLine($"{s.Name,-18} {s.Description}");
            }
            return 0;
        }

        var (_, shop, _) = BuildConnectionStrings();
        if (sub == "healthy")
        {
            await manager.ResetToHealthyAsync(shop);
            Console.WriteLine("All scenarios disabled (ShopDb reset to healthy).");
            return 0;
        }

        if (args.Length < 3)
        {
            Console.WriteLine("Missing scenario name.");
            return 1;
        }

        var name = args[2];
        if (sub == "on")
        {
            if (string.Equals(name, "blocking", StringComparison.OrdinalIgnoreCase))
            {
                var seconds = 30;
                var secIdx = Array.FindIndex(args, a => string.Equals(a, "--seconds", StringComparison.OrdinalIgnoreCase));
                if (secIdx >= 0 && secIdx + 1 < args.Length && int.TryParse(args[secIdx + 1], out var parsed))
                {
                    seconds = Math.Clamp(parsed, 1, 300);
                }

                Console.WriteLine($"Starting blocking scenario for {seconds}s...");
                await using var handle = await BlockingScenario.StartBlockingAsync(shop);
                await Task.Delay(TimeSpan.FromSeconds(seconds));
                Console.WriteLine("Blocking scenario released.");
                return 0;
            }

            await manager.Get(name).EnableAsync(shop);
            Console.WriteLine($"Scenario '{name}' enabled.");
            return 0;
        }

        if (sub == "off")
        {
            await manager.Get(name).DisableAsync(shop);
            Console.WriteLine($"Scenario '{name}' disabled.");
            return 0;
        }

        Console.WriteLine($"Unknown scenario subcommand '{sub}'.");
        return 1;
    }
    default:
        Console.WriteLine($"Unknown command '{command}'.");
        return 1;
}
