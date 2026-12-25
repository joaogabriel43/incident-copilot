namespace IncidentCopilot.Core.Domain;

public enum AnalysisStatus
{
    Hypotheses,
    InsufficientEvidence,
    AiUnavailable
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
