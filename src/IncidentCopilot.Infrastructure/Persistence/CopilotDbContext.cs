using Microsoft.Data.SqlTypes;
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

public sealed class IncidentEntity
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Symptoms { get; set; } = string.Empty;
    public string Cause { get; set; } = string.Empty;
    public string CauseCode { get; set; } = string.Empty;
    public string Resolution { get; set; } = string.Empty;
    public string TagsJson { get; set; } = "[]";
    public string RelatedDiagnosticsJson { get; set; } = "[]";
    public SqlVector<float> Embedding { get; set; }
}

public sealed class AnalysisEntity
{
    public Guid Id { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public string Status { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string? Service { get; set; }
    public string ResponseJson { get; set; } = "{}";
    public string Model { get; set; } = string.Empty;
    public int InputTokens { get; set; }
    public int OutputTokens { get; set; }
    public decimal EstimatedCostUsd { get; set; }
    public long LatencyMs { get; set; }
}

public sealed class LlmUsageEntity
{
    public long Id { get; set; }
    public DateTimeOffset RecordedAtUtc { get; set; }
    public string Provider { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public int InputTokens { get; set; }
    public int OutputTokens { get; set; }
    public decimal EstimatedCostUsd { get; set; }
}

public sealed class CopilotDbContext(DbContextOptions<CopilotDbContext> options) : DbContext(options)
{
    public DbSet<DiagnosticRunEntity> DiagnosticRuns => Set<DiagnosticRunEntity>();
    public DbSet<IncidentEntity> Incidents => Set<IncidentEntity>();
    public DbSet<AnalysisEntity> Analyses => Set<AnalysisEntity>();
    public DbSet<LlmUsageEntity> LlmUsage => Set<LlmUsageEntity>();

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

        modelBuilder.Entity<IncidentEntity>(entity =>
        {
            entity.ToTable("Incidents");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasMaxLength(32);
            entity.Property(e => e.Title).HasMaxLength(300).IsRequired();
            entity.Property(e => e.Symptoms).HasMaxLength(2000).IsRequired();
            entity.Property(e => e.Cause).HasMaxLength(2000).IsRequired();
            entity.Property(e => e.CauseCode).HasMaxLength(64).IsRequired();
            entity.Property(e => e.Resolution).HasMaxLength(2000).IsRequired();
            entity.Property(e => e.TagsJson).HasMaxLength(1000).IsRequired();
            entity.Property(e => e.RelatedDiagnosticsJson).HasMaxLength(1000).IsRequired();
            entity.Property(e => e.Embedding).HasColumnType("vector(768)");
        });

        modelBuilder.Entity<AnalysisEntity>(entity =>
        {
            entity.ToTable("Analyses");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Status).HasMaxLength(32).IsRequired();
            entity.Property(e => e.Description).HasMaxLength(4000).IsRequired();
            entity.Property(e => e.Service).HasMaxLength(120);
            entity.Property(e => e.ResponseJson).IsRequired();
            entity.Property(e => e.Model).HasMaxLength(120).IsRequired();
            entity.Property(e => e.EstimatedCostUsd).HasPrecision(18, 6);
            entity.HasIndex(e => e.CreatedAtUtc);
        });

        modelBuilder.Entity<LlmUsageEntity>(entity =>
        {
            entity.ToTable("LlmUsage");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Provider).HasMaxLength(40).IsRequired();
            entity.Property(e => e.Model).HasMaxLength(120).IsRequired();
            entity.Property(e => e.EstimatedCostUsd).HasPrecision(18, 6);
            entity.HasIndex(e => e.RecordedAtUtc);
        });
    }
}
