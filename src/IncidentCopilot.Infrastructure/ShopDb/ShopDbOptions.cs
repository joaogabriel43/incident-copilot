namespace IncidentCopilot.Infrastructure.ShopDb;

public sealed record SeedScale(
    int Customers,
    int Products,
    int Orders,
    int AuditEvents)
{
    public static SeedScale Default { get; } = new(
        Customers: 30_000,
        Products: 1_500,
        Orders: 300_000,
        AuditEvents: 5_000);

    public static SeedScale Test { get; } = new(
        Customers: 10_000,
        Products: 500,
        Orders: 120_000,
        AuditEvents: 2_000);
}

public static class SimulationClock
{
    public static readonly DateTime UtcNow = new(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);
}
