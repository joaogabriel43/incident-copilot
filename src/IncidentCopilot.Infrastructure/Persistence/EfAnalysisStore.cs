using System.Text.Json;
using IncidentCopilot.Core.Abstractions;
using IncidentCopilot.Core.Contracts;
using Microsoft.EntityFrameworkCore;

namespace IncidentCopilot.Infrastructure.Persistence;

public sealed class EfAnalysisStore(Func<CopilotDbContext> dbFactory) : IAnalysisStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public async Task SaveAsync(AnalysisResponse response, AnalysisRequest request, CancellationToken cancellationToken = default)
    {
        await using var db = dbFactory();
        db.Analyses.Add(new AnalysisEntity
        {
            Id = response.AnalysisId,
            CreatedAtUtc = DateTimeOffset.UtcNow,
            Status = response.Status.ToString(),
            Description = request.Description.Length > 4000 ? request.Description[..4000] : request.Description,
            Service = request.Service,
            ResponseJson = JsonSerializer.Serialize(response, JsonOptions),
            Model = response.Usage.Model,
            InputTokens = response.Usage.InputTokens,
            OutputTokens = response.Usage.OutputTokens,
            EstimatedCostUsd = response.Usage.EstimatedCostUsd,
            LatencyMs = response.Usage.LatencyMs
        });
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<AnalysisResponse?> GetAsync(Guid analysisId, CancellationToken cancellationToken = default)
    {
        await using var db = dbFactory();
        var entity = await db.Analyses.AsNoTracking().FirstOrDefaultAsync(e => e.Id == analysisId, cancellationToken);
        if (entity is null)
        {
            return null;
        }

        return JsonSerializer.Deserialize<AnalysisResponse>(entity.ResponseJson, JsonOptions);
    }
}
