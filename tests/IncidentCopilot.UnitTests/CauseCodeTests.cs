using IncidentCopilot.Core.Domain;
using Xunit;

namespace IncidentCopilot.UnitTests;

public class CauseCodeTests
{
    [Theory]
    [InlineData("blocking", CauseCode.Blocking)]
    [InlineData("slow_query", CauseCode.SlowQuery)]
    [InlineData("missing_index", CauseCode.MissingIndex)]
    [InlineData("table_growth", CauseCode.TableGrowth)]
    [InlineData("job_failure", CauseCode.JobFailure)]
    [InlineData("stock_payment_mismatch", CauseCode.StockPaymentMismatch)]
    [InlineData("duplicate_records", CauseCode.DuplicateRecords)]
    [InlineData("volume_shift", CauseCode.VolumeShift)]
    [InlineData("external_dependency", CauseCode.ExternalDependency)]
    [InlineData("deployment_config", CauseCode.DeploymentConfig)]
    [InlineData("other", CauseCode.Other)]
    public void RoundTripsSnakeCase(string snakeCase, CauseCode expected)
    {
        Assert.True(CauseCodeExtensions.TryParseSnakeCase(snakeCase, out var parsed));
        Assert.Equal(expected, parsed);
        Assert.Equal(snakeCase, parsed.ToSnakeCase());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("unknown")]
    [InlineData("invented_cause")]
    public void RejectsUnknownCauseCodes(string? value)
    {
        Assert.False(CauseCodeExtensions.TryParseSnakeCase(value, out _));
    }
}
