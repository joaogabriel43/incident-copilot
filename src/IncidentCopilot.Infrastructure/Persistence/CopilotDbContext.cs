using Microsoft.EntityFrameworkCore;

namespace IncidentCopilot.Infrastructure.Persistence;

public sealed class DiagnosticRunEntity
{
    public Guid Id { get; set; }
    public Guid? AnalysisId { get; set; }
    public string DiagnosticId { get; set; } = string.Empty;
    public string ParametersJson { get; set; } = "{}";
    public string Status { get; set; } = string.Empty;
    public DateTimeOffset StartedAtUtc { get; set; }
    public DateTimeOffset? CompletedAtUtc { get; set; }
    public long? DurationMs { get; set; }
    public int? RowCount { get; set; }
    public bool Truncated { get; set; }
    public string? Severity { get; set; }
    public string? Summary { get; set; }
    public string? ErrorMessage { get; set; }
}

public sealed class CopilotDbContext(DbContextOptions<CopilotDbContext> options) : DbContext(options)
{
    public DbSet<DiagnosticRunEntity> DiagnosticRuns => Set<DiagnosticRunEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<DiagnosticRunEntity>(entity =>
        {
            entity.ToTable("DiagnosticRuns");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.DiagnosticId).HasMaxLength(64).IsRequired();
            entity.Property(e => e.ParametersJson).HasMaxLength(2000).IsRequired();
            entity.Property(e => e.Status).HasMaxLength(32).IsRequired();
            entity.Property(e => e.Severity).HasMaxLength(32);
            entity.Property(e => e.Summary).HasMaxLength(1000);
            entity.Property(e => e.ErrorMessage).HasMaxLength(1000);
            entity.HasIndex(e => e.StartedAtUtc);
        });
    }
}
