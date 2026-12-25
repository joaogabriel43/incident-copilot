using IncidentCopilot.Core.Contracts;

namespace IncidentCopilot.Core.Diagnostics;

public enum ParameterType
{
    Int,
    String
}

public sealed record DiagnosticParameterDefinition(
    string Name,
    ParameterType Type,
    bool Required,
    string Description,
    object? DefaultValue = null,
    int? MinInt = null,
    int? MaxInt = null,
    int? MaxLength = null);

public sealed record DiagnosticMetadata(
    string Id,
    string Title,
    string Description,
    IReadOnlyList<DiagnosticParameterDefinition> Parameters,
    IReadOnlyList<string> RequiredPermissions);

public sealed record DiagnosticQueryResult(
    IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows,
    bool Truncated);

public interface IDiagnosticDefinition
{
    DiagnosticMetadata Metadata { get; }
    string SqlResourceName { get; }
    string ReadSql();
    DiagnosticFinding Interpret(IReadOnlyList<IReadOnlyDictionary<string, object?>> rows, bool truncated);
}
