using IncidentCopilot.Core.Domain;

namespace IncidentCopilot.Core.Contracts;

public sealed record AnalysisRequest(
    string Description,
    string? Service = null,
    DateTimeOffset? OccurredAt = null);

public sealed record SimilarIncidentResult(
    string Id,
    string Title,
    string CauseCode,
    double Score,
    IReadOnlyList<string> MatchedBy);

public sealed record DiagnosticFinding(
    FindingSeverity Severity,
    string Summary,
    IReadOnlyList<string> Facts);

public sealed record DiagnosticExecutionResult(
    string Id,
    Guid RunId,
    IReadOnlyDictionary<string, object?> Parameters,
    DiagnosticRunStatus Status,
    long DurationMs,
    int RowCount,
    bool Truncated,
    DiagnosticFinding Finding,
    IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows,
    string? ErrorMessage = null);

public sealed record HypothesisResult(
    int Rank,
    string CauseCode,
    string Cause,
    ConfidenceLevel Confidence,
    IReadOnlyList<string> Citations,
    string Evidence,
    EvidenceBasis EvidenceBasis = EvidenceBasis.SimilarityOnly);

public sealed record UnknownReason(
    string Reason,
    IReadOnlyList<string> Missing);

public sealed record AnalysisUsage(
    string Model,
    int InputTokens,
    int OutputTokens,
    decimal EstimatedCostUsd,
    long LatencyMs,
    int TransportAttempts = 0,
    int TransportRetries = 0,
    IReadOnlyList<string>? TransportLog = null,
    bool OutputTokenLimitHit = false);

public sealed record DroppedDiagnostic(
    string RequestedId,
    string Reason);

public sealed record ContradictedHypothesis(
    string CauseCode,
    string DiagnosticId,
    string Reason);

public sealed record AnalysisResponse(
    Guid AnalysisId,
    AnalysisStatus Status,
    string? Warning,
    IReadOnlyList<SimilarIncidentResult> SimilarIncidents,
    IReadOnlyList<DiagnosticExecutionResult> Diagnostics,
    IReadOnlyList<HypothesisResult> Hypotheses,
    UnknownReason? Unknown,
    IReadOnlyList<string> RejectedCitations,
    IReadOnlyList<DroppedDiagnostic> DroppedDiagnostics,
    AnalysisUsage Usage,
    IReadOnlyList<string>? RawRankedCauseCodes = null,
    ModelDeclaredStatus ModelDeclaredStatus = ModelDeclaredStatus.Unverifiable,
    IReadOnlyList<ContradictedHypothesis>? ContradictedHypotheses = null);
