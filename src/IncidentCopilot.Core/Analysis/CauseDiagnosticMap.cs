using IncidentCopilot.Core.Domain;

namespace IncidentCopilot.Core.Analysis;

public static class CauseDiagnosticMap
{
    private static readonly IReadOnlyDictionary<CauseCode, string> Map = new Dictionary<CauseCode, string>
    {
        [CauseCode.Blocking] = "DIAG-BLOCKING",
        [CauseCode.SlowQuery] = "DIAG-SLOW-QUERIES",
        [CauseCode.MissingIndex] = "DIAG-MISSING-INDEX",
        [CauseCode.TableGrowth] = "DIAG-TABLE-GROWTH",
        [CauseCode.JobFailure] = "DIAG-JOB-FAILURES",
        [CauseCode.StockPaymentMismatch] = "DIAG-STOCK-PAYMENT-MISMATCH",
        [CauseCode.DuplicateRecords] = "DIAG-DUPLICATES",
        [CauseCode.VolumeShift] = "DIAG-VOLUME-SHIFT"
    };

    public static bool TryGetDiagnosticId(CauseCode causeCode, out string diagnosticId)
        => Map.TryGetValue(causeCode, out diagnosticId!);

    public static bool TryGetDiagnosticId(string? causeCodeSnakeCase, out string diagnosticId)
    {
        if (CauseCodeExtensions.TryParseSnakeCase(causeCodeSnakeCase, out var parsed))
        {
            return Map.TryGetValue(parsed, out diagnosticId!);
        }

        diagnosticId = string.Empty;
        return false;
    }
}
