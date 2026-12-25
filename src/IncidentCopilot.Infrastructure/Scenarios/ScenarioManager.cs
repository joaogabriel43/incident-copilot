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

        // Clear Query Store last so cleanup DDL/DML from resetting other scenarios does not linger as a slow query.
        await _scenarios["slow-queries"].DisableAsync(shopConnectionString, cancellationToken);
    }
}
