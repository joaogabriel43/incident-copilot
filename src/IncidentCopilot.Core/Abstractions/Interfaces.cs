using IncidentCopilot.Core.Contracts;

namespace IncidentCopilot.Core.Abstractions;

public interface IIncidentSearch
{
    Task<IReadOnlyList<SimilarIncidentResult>> SearchAsync(
        string query,
        string mode,
        int top,
        CancellationToken cancellationToken = default);
}

public interface IDiagnosticRunner
{
    Task<DiagnosticExecutionResult> RunAsync(
        string diagnosticId,
        IReadOnlyDictionary<string, object?>? parameters,
        int? timeoutSeconds = null,
        Guid? analysisId = null,
        CancellationToken cancellationToken = default);
}

public interface IAnalysisStore
{
    Task SaveAsync(AnalysisResponse response, AnalysisRequest request, CancellationToken cancellationToken = default);
    Task<AnalysisResponse?> GetAsync(Guid analysisId, CancellationToken cancellationToken = default);
}
