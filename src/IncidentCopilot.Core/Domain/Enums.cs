using System.Text.Json.Serialization;

namespace IncidentCopilot.Core.Domain;

public enum AnalysisStatus
{
    Hypotheses,
    InsufficientEvidence,
    AiUnavailable
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ModelDeclaredStatus
{
    Unverifiable = 0,
    Hypotheses = 1,
    InsufficientEvidence = 2,
    AiUnavailable = 3
}

public enum DiagnosticRunStatus
{
    Ok,
    Timeout,
    Error,
    RowLimit
}

public enum FindingSeverity
{
    None,
    Warning,
    Critical
}

public enum ConfidenceLevel
{
    Low,
    Medium,
    High
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum EvidenceBasis
{
    DiagnosticConfirmed,
    SimilarityOnly
}
