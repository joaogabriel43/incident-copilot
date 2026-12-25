using System.Text.Json.Serialization;

namespace IncidentCopilot.Core.Domain;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CauseCode
{
    Blocking,
    SlowQuery,
    MissingIndex,
    TableGrowth,
    JobFailure,
    StockPaymentMismatch,
    DuplicateRecords,
    VolumeShift,
    ExternalDependency,
    DeploymentConfig,
    Other
}

public static class CauseCodeExtensions
{
    private static readonly Dictionary<string, CauseCode> Map = new(StringComparer.OrdinalIgnoreCase)
    {
        ["blocking"] = CauseCode.Blocking,
        ["slow_query"] = CauseCode.SlowQuery,
        ["missing_index"] = CauseCode.MissingIndex,
        ["table_growth"] = CauseCode.TableGrowth,
        ["job_failure"] = CauseCode.JobFailure,
        ["stock_payment_mismatch"] = CauseCode.StockPaymentMismatch,
        ["duplicate_records"] = CauseCode.DuplicateRecords,
        ["volume_shift"] = CauseCode.VolumeShift,
        ["external_dependency"] = CauseCode.ExternalDependency,
        ["deployment_config"] = CauseCode.DeploymentConfig,
        ["other"] = CauseCode.Other
    };

    public static bool TryParseSnakeCase(string? value, out CauseCode causeCode)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            causeCode = default;
            return false;
        }

        return Map.TryGetValue(value.Trim(), out causeCode);
    }

    public static string ToSnakeCase(this CauseCode causeCode) => causeCode switch
    {
        CauseCode.Blocking => "blocking",
        CauseCode.SlowQuery => "slow_query",
        CauseCode.MissingIndex => "missing_index",
        CauseCode.TableGrowth => "table_growth",
        CauseCode.JobFailure => "job_failure",
        CauseCode.StockPaymentMismatch => "stock_payment_mismatch",
        CauseCode.DuplicateRecords => "duplicate_records",
        CauseCode.VolumeShift => "volume_shift",
        CauseCode.ExternalDependency => "external_dependency",
        CauseCode.DeploymentConfig => "deployment_config",
        CauseCode.Other => "other",
        _ => throw new ArgumentOutOfRangeException(nameof(causeCode), causeCode, null)
    };
}
