using System.Diagnostics;

namespace IncidentCopilot.Core.Observability;

public static class IncidentCopilotTelemetry
{
    public const string SourceName = "IncidentCopilot";
    public static readonly ActivitySource ActivitySource = new(SourceName);
}
