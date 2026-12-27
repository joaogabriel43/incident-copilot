using System.Globalization;
using System.Reflection;
using IncidentCopilot.Core.Contracts;
using IncidentCopilot.Core.Domain;

namespace IncidentCopilot.Core.Diagnostics;

public static class DiagnosticCatalog
{
    public const int MaxDiagnosticRows = 200;
    public const int DefaultTimeoutSeconds = 5;
    public const int MaxTimeoutSeconds = 15;
    public const int MaxCellLength = 1024;

    private static readonly IReadOnlyList<IDiagnosticDefinition> AllDefinitions =
    [
        new BlockingDiagnostic(),
        new SlowQueriesDiagnostic(),
        new MissingIndexDiagnostic(),
        new TableGrowthDiagnostic(),
        new JobFailuresDiagnostic(),
        new StockPaymentMismatchDiagnostic(),
        new DuplicatesDiagnostic(),
        new VolumeShiftDiagnostic()
    ];

    private static readonly IReadOnlyDictionary<string, IDiagnosticDefinition> ById =
        AllDefinitions.ToDictionary(d => d.Metadata.Id, StringComparer.Ordinal);

    public static IReadOnlyList<IDiagnosticDefinition> All => AllDefinitions;

    public static bool TryGet(string id, out IDiagnosticDefinition definition)
        => ById.TryGetValue(id, out definition!);

    public static string ReadEmbeddedSql(string fileName)
    {
        var assembly = Assembly.GetExecutingAssembly();
        var suffix = $".Diagnostics.Sql.{fileName}";
        var fullName = assembly.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith(suffix, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"Embedded diagnostic SQL '{fileName}' not found.");

        using var stream = assembly.GetManifestResourceStream(fullName)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    internal static double ToDouble(IReadOnlyDictionary<string, object?> row, string key)
        => row.TryGetValue(key, out var v) && v is not null ? Convert.ToDouble(v, CultureInfo.InvariantCulture) : 0.0;

    internal static long ToLong(IReadOnlyDictionary<string, object?> row, string key)
        => row.TryGetValue(key, out var v) && v is not null ? Convert.ToInt64(v, CultureInfo.InvariantCulture) : 0L;

    internal static string ToStr(IReadOnlyDictionary<string, object?> row, string key)
        => row.TryGetValue(key, out var v) && v is not null ? Convert.ToString(v, CultureInfo.InvariantCulture) ?? string.Empty : string.Empty;
}

public sealed class BlockingDiagnostic : IDiagnosticDefinition
{
    public DiagnosticMetadata Metadata { get; } = new(
        Id: "DIAG-BLOCKING",
        Title: "Active Blocking Sessions",
        Description: "Finds currently blocked SQL Server sessions, wait types, wait durations, and blocking session IDs.",
        Parameters:
        [
            new DiagnosticParameterDefinition(
                Name: "minWaitSeconds",
                Type: ParameterType.Int,
                Required: false,
                Description: "Minimum wait time in seconds to include a blocked session.",
                DefaultValue: 1,
                MinInt: 1,
                MaxInt: 600)
        ],
        RequiredPermissions: ["VIEW SERVER PERFORMANCE STATE"]);

    public string SqlResourceName => "diag-blocking.sql";
    public string ReadSql() => DiagnosticCatalog.ReadEmbeddedSql(SqlResourceName);

    public DiagnosticFinding Interpret(IReadOnlyList<IReadOnlyDictionary<string, object?>> rows, bool truncated)
    {
        if (rows.Count == 0)
        {
            return new DiagnosticFinding(FindingSeverity.None, "No active blocking sessions found.", []);
        }

        var maxWaitMs = rows.Max(r => DiagnosticCatalog.ToLong(r, "WaitTimeMs"));
        var blockers = rows.Select(r => DiagnosticCatalog.ToLong(r, "BlockingSessionId")).Distinct().Count();
        var severity = maxWaitMs >= 5000 || rows.Count >= 3 ? FindingSeverity.Critical : FindingSeverity.Warning;
        var facts = rows.Take(5)
            .Select(r => $"Session {DiagnosticCatalog.ToLong(r, "BlockedSessionId")} blocked by {DiagnosticCatalog.ToLong(r, "BlockingSessionId")} ({DiagnosticCatalog.ToLong(r, "WaitTimeMs")} ms, {DiagnosticCatalog.ToStr(r, "WaitType")}).")
            .ToList();

        return new DiagnosticFinding(
            severity,
            $"Detected {rows.Count} blocked session(s) across {blockers} blocker(s); longest wait {maxWaitMs} ms.",
            facts);
    }
}

public sealed class SlowQueriesDiagnostic : IDiagnosticDefinition
{
    public DiagnosticMetadata Metadata { get; } = new(
        Id: "DIAG-SLOW-QUERIES",
        Title: "Slowest Queries (Query Store)",
        Description: "Lists the slowest queries recorded in Query Store within the lookback window.",
        Parameters:
        [
            new DiagnosticParameterDefinition("lookbackMinutes", ParameterType.Int, false, "Minutes to look back in Query Store.", DefaultValue: 60, MinInt: 1, MaxInt: 10080),
            new DiagnosticParameterDefinition("top", ParameterType.Int, false, "Maximum number of queries to return.", DefaultValue: 10, MinInt: 1, MaxInt: 20)
        ],
        RequiredPermissions: ["VIEW DATABASE PERFORMANCE STATE"]);

    public string SqlResourceName => "diag-slow-queries.sql";
    public string ReadSql() => DiagnosticCatalog.ReadEmbeddedSql(SqlResourceName);

    public DiagnosticFinding Interpret(IReadOnlyList<IReadOnlyDictionary<string, object?>> rows, bool truncated)
    {
        if (rows.Count == 0)
        {
            return new DiagnosticFinding(FindingSeverity.None, "No queries recorded in Query Store for the selected window.", []);
        }

        var worst = rows.Max(r => DiagnosticCatalog.ToDouble(r, "AvgDurationMs"));
        if (worst < 200.0)
        {
            return new DiagnosticFinding(
                FindingSeverity.None,
                $"All {rows.Count} captured queries averaged under 200 ms (worst {worst:F1} ms).",
                []);
        }

        var severity = worst >= 1000.0 ? FindingSeverity.Critical : FindingSeverity.Warning;
        var facts = rows.Where(r => DiagnosticCatalog.ToDouble(r, "AvgDurationMs") >= 200.0)
            .Take(5)
            .Select(r => $"QueryId {DiagnosticCatalog.ToLong(r, "QueryId")}: avg {DiagnosticCatalog.ToDouble(r, "AvgDurationMs"):F1} ms, max {DiagnosticCatalog.ToDouble(r, "MaxDurationMs"):F1} ms, execs {DiagnosticCatalog.ToLong(r, "ExecutionCount")}.")
            .ToList();

        return new DiagnosticFinding(
            severity,
            $"Detected {facts.Count} slow query(ies); highest average duration {worst:F1} ms.",
            facts);
    }
}

public sealed class MissingIndexDiagnostic : IDiagnosticDefinition
{
    public DiagnosticMetadata Metadata { get; } = new(
        Id: "DIAG-MISSING-INDEX",
        Title: "Missing Index Suggestions",
        Description: "Returns SQL Server missing-index DMV recommendations excluding columns already covered by a leading index.",
        Parameters:
        [
            new DiagnosticParameterDefinition("top", ParameterType.Int, false, "Maximum recommendations to return.", DefaultValue: 10, MinInt: 1, MaxInt: 20)
        ],
        RequiredPermissions: ["VIEW SERVER PERFORMANCE STATE"]);

    public string SqlResourceName => "diag-missing-index.sql";
    public string ReadSql() => DiagnosticCatalog.ReadEmbeddedSql(SqlResourceName);

    public DiagnosticFinding Interpret(IReadOnlyList<IReadOnlyDictionary<string, object?>> rows, bool truncated)
    {
        if (rows.Count == 0)
        {
            return new DiagnosticFinding(FindingSeverity.None, "No uncovered missing-index recommendations found.", []);
        }

        var significant = rows.Where(r => DiagnosticCatalog.ToDouble(r, "ImpactScore") >= 500.0).ToList();
        if (significant.Count == 0)
        {
            var maxNoise = rows.Max(r => DiagnosticCatalog.ToDouble(r, "ImpactScore"));
            return new DiagnosticFinding(
                FindingSeverity.None,
                $"Only low-impact missing-index hint(s) found (highest impact score {maxNoise:F1}, below threshold 500).",
                []);
        }

        var topImpact = significant.Max(r => DiagnosticCatalog.ToDouble(r, "ImpactScore"));
        var severity = topImpact >= 5000.0 ? FindingSeverity.Critical : FindingSeverity.Warning;
        var facts = significant.Take(5)
            .Select(r => $"{DiagnosticCatalog.ToStr(r, "TableName")} on {DiagnosticCatalog.ToStr(r, "EqualityColumns")} (impact score {DiagnosticCatalog.ToDouble(r, "ImpactScore"):F1}, seeks {DiagnosticCatalog.ToLong(r, "UserSeeks")}).")
            .ToList();

        return new DiagnosticFinding(
            severity,
            $"Found {significant.Count} significant missing-index recommendation(s); highest impact score {topImpact:F1}.",
            facts);
    }
}

public sealed class TableGrowthDiagnostic : IDiagnosticDefinition
{
    public DiagnosticMetadata Metadata { get; } = new(
        Id: "DIAG-TABLE-GROWTH",
        Title: "Abnormal Table Growth",
        Description: "Compares earliest and latest snapshots in ops.TableSizeSnapshots (simulated snapshot history in the BrightCart sandbox, not live sys.dm_db_partition_stats) to detect rapid table growth.",
        Parameters:
        [
            new DiagnosticParameterDefinition("lookbackDays", ParameterType.Int, false, "Days of snapshot history to inspect.", DefaultValue: 7, MinInt: 1, MaxInt: 90),
            new DiagnosticParameterDefinition("minGrowthPct", ParameterType.Int, false, "Minimum growth percentage to flag.", DefaultValue: 50, MinInt: 1, MaxInt: 1000)
        ],
        RequiredPermissions: ["SELECT on ops.TableSizeSnapshots", "SELECT on ops.SimulationClock"]);

    public string SqlResourceName => "diag-table-growth.sql";
    public string ReadSql() => DiagnosticCatalog.ReadEmbeddedSql(SqlResourceName);

    public DiagnosticFinding Interpret(IReadOnlyList<IReadOnlyDictionary<string, object?>> rows, bool truncated)
    {
        if (rows.Count == 0)
        {
            return new DiagnosticFinding(FindingSeverity.None, "No tables exceeded the abnormal growth threshold.", []);
        }

        var maxGrowth = rows.Max(r => DiagnosticCatalog.ToDouble(r, "GrowthPct"));
        var severity = maxGrowth >= 200.0 ? FindingSeverity.Critical : FindingSeverity.Warning;
        var facts = rows.Take(5)
            .Select(r => $"{DiagnosticCatalog.ToStr(r, "TableName")} grew {DiagnosticCatalog.ToDouble(r, "GrowthPct"):F1}% ({DiagnosticCatalog.ToDouble(r, "StartMb"):F2} MB -> {DiagnosticCatalog.ToDouble(r, "EndMb"):F2} MB).")
            .ToList();

        return new DiagnosticFinding(
            severity,
            $"Detected abnormal growth on {rows.Count} table(s); peak growth {maxGrowth:F1}%.",
            facts);
    }
}

public sealed class JobFailuresDiagnostic : IDiagnosticDefinition
{
    public DiagnosticMetadata Metadata { get; } = new(
        Id: "DIAG-JOB-FAILURES",
        Title: "Store Routine Failures and Missed Schedules",
        Description: "Checks ops.JobRuns and ops.JobSchedules for failed or overdue BrightCart application jobs (not SQL Agent).",
        Parameters:
        [
            new DiagnosticParameterDefinition("lookbackHours", ParameterType.Int, false, "Hours to look back for failed runs.", DefaultValue: 24, MinInt: 1, MaxInt: 168),
            new DiagnosticParameterDefinition("jobName", ParameterType.String, false, "Optional exact job name filter.", DefaultValue: "", MaxLength: 80)
        ],
        RequiredPermissions: ["SELECT on ops.JobSchedules", "SELECT on ops.JobRuns", "SELECT on ops.SimulationClock"]);

    public string SqlResourceName => "diag-job-failures.sql";
    public string ReadSql() => DiagnosticCatalog.ReadEmbeddedSql(SqlResourceName);

    public DiagnosticFinding Interpret(IReadOnlyList<IReadOnlyDictionary<string, object?>> rows, bool truncated)
    {
        if (rows.Count == 0)
        {
            return new DiagnosticFinding(FindingSeverity.None, "All scheduled jobs are healthy with no recent failures.", []);
        }

        var failed = rows.Count(r => string.Equals(DiagnosticCatalog.ToStr(r, "IssueType"), "FailedRun", StringComparison.OrdinalIgnoreCase));
        var overdue = rows.Count(r => string.Equals(DiagnosticCatalog.ToStr(r, "IssueType"), "OverdueJob", StringComparison.OrdinalIgnoreCase));
        var severity = failed >= 2 || overdue >= 1 ? FindingSeverity.Critical : FindingSeverity.Warning;
        var facts = rows.Take(5)
            .Select(r => $"{DiagnosticCatalog.ToStr(r, "IssueType")}: {DiagnosticCatalog.ToStr(r, "JobName")} at {DiagnosticCatalog.ToStr(r, "OccurredAt")}.")
            .ToList();

        return new DiagnosticFinding(
            severity,
            $"Detected {failed} failed job run(s) and {overdue} overdue job(s).",
            facts);
    }
}

public sealed class StockPaymentMismatchDiagnostic : IDiagnosticDefinition
{
    public DiagnosticMetadata Metadata { get; } = new(
        Id: "DIAG-STOCK-PAYMENT-MISMATCH",
        Title: "Payment vs Inventory Movement Mismatches",
        Description: "Finds paid orders lacking Sale inventory movements and cancelled orders that have Sale movements.",
        Parameters:
        [
            new DiagnosticParameterDefinition("lookbackHours", ParameterType.Int, false, "Hours to inspect relative to simulation clock.", DefaultValue: 72, MinInt: 1, MaxInt: 720)
        ],
        RequiredPermissions: ["SELECT on dbo.Orders", "SELECT on dbo.Payments", "SELECT on dbo.InventoryMovements", "SELECT on ops.SimulationClock"]);

    public string SqlResourceName => "diag-stock-payment-mismatch.sql";
    public string ReadSql() => DiagnosticCatalog.ReadEmbeddedSql(SqlResourceName);

    public DiagnosticFinding Interpret(IReadOnlyList<IReadOnlyDictionary<string, object?>> rows, bool truncated)
    {
        if (rows.Count == 0)
        {
            return new DiagnosticFinding(FindingSeverity.None, "No payment/inventory movement mismatches found.", []);
        }

        var paidNoMove = rows.Count(r => string.Equals(DiagnosticCatalog.ToStr(r, "MismatchType"), "PaidWithoutStockMovement", StringComparison.OrdinalIgnoreCase));
        var cancelledWithMove = rows.Count(r => string.Equals(DiagnosticCatalog.ToStr(r, "MismatchType"), "CancelledWithSaleMovement", StringComparison.OrdinalIgnoreCase));
        var severity = rows.Count >= 5 ? FindingSeverity.Critical : FindingSeverity.Warning;
        var facts = new List<string>
        {
            $"Paid orders without Sale movement: {paidNoMove}",
            $"Cancelled orders with Sale movement: {cancelledWithMove}"
        };

        return new DiagnosticFinding(
            severity,
            $"Found {rows.Count} stock/payment inconsistency record(s){(truncated ? " (truncated)" : string.Empty)}.",
            facts);
    }
}

public sealed class DuplicatesDiagnostic : IDiagnosticDefinition
{
    public DiagnosticMetadata Metadata { get; } = new(
        Id: "DIAG-DUPLICATES",
        Title: "Duplicate Business Keys",
        Description: "Detects duplicate Payments.ProviderTransactionId and duplicate Customers.Email entries.",
        Parameters:
        [
            new DiagnosticParameterDefinition("top", ParameterType.Int, false, "Maximum duplicate key rows to return.", DefaultValue: 20, MinInt: 1, MaxInt: 50)
        ],
        RequiredPermissions: ["SELECT on dbo.Payments", "SELECT on dbo.Customers"]);

    public string SqlResourceName => "diag-duplicates.sql";
    public string ReadSql() => DiagnosticCatalog.ReadEmbeddedSql(SqlResourceName);

    public DiagnosticFinding Interpret(IReadOnlyList<IReadOnlyDictionary<string, object?>> rows, bool truncated)
    {
        if (rows.Count == 0)
        {
            return new DiagnosticFinding(FindingSeverity.None, "No duplicate payment transaction IDs or customer emails found.", []);
        }

        var severity = rows.Count >= 5 ? FindingSeverity.Critical : FindingSeverity.Warning;
        var facts = rows.Take(5)
            .Select(r => $"{DiagnosticCatalog.ToStr(r, "EntityName")} has {DiagnosticCatalog.ToLong(r, "DuplicateCount")} rows for key '{DiagnosticCatalog.ToStr(r, "DuplicateKey")}'.")
            .ToList();

        return new DiagnosticFinding(
            severity,
            $"Found {rows.Count} duplicate business key group(s){(truncated ? " (truncated)" : string.Empty)}.",
            facts);
    }
}

public sealed class VolumeShiftDiagnostic : IDiagnosticDefinition
{
    public DiagnosticMetadata Metadata { get; } = new(
        Id: "DIAG-VOLUME-SHIFT",
        Title: "Order Volume or Error Rate Shift",
        Description: "Compares recent hourly order volume and error counts against the preceding baseline window.",
        Parameters:
        [
            new DiagnosticParameterDefinition("recentHours", ParameterType.Int, false, "Length of recent window in hours.", DefaultValue: 2, MinInt: 1, MaxInt: 24),
            new DiagnosticParameterDefinition("baselineHours", ParameterType.Int, false, "Length of preceding baseline window in hours.", DefaultValue: 72, MinInt: 24, MaxInt: 168)
        ],
        RequiredPermissions: ["SELECT on dbo.Orders", "SELECT on ops.ErrorLog", "SELECT on ops.SimulationClock"]);

    public string SqlResourceName => "diag-volume-shift.sql";
    public string ReadSql() => DiagnosticCatalog.ReadEmbeddedSql(SqlResourceName);

    public DiagnosticFinding Interpret(IReadOnlyList<IReadOnlyDictionary<string, object?>> rows, bool truncated)
    {
        if (rows.Count == 0)
        {
            return new DiagnosticFinding(FindingSeverity.None, "No volume metrics returned.", []);
        }

        var row = rows[0];
        var orderChangePct = DiagnosticCatalog.ToDouble(row, "OrderChangePct");
        var errorRatio = DiagnosticCatalog.ToDouble(row, "ErrorSpikeRatio");
        var recentOrders = DiagnosticCatalog.ToLong(row, "RecentOrders");
        var recentErrors = DiagnosticCatalog.ToLong(row, "RecentErrors");

        var orderDrop = orderChangePct <= -50.0;
        var errorSpike = errorRatio >= 5.0 && recentErrors >= 10;

        if (!orderDrop && !errorSpike)
        {
            return new DiagnosticFinding(
                FindingSeverity.None,
                $"Order volume change ({orderChangePct:F1}%) and error ratio ({errorRatio:F1}x) are within normal range.",
                []);
        }

        var severity = orderDrop && errorSpike ? FindingSeverity.Critical : FindingSeverity.Warning;
        var facts = new List<string>
        {
            $"Recent orders: {recentOrders} ({orderChangePct:F1}% vs baseline hourly rate).",
            $"Recent errors: {recentErrors} ({errorRatio:F1}x baseline hourly rate)."
        };

        return new DiagnosticFinding(
            severity,
            $"Abnormal volume/error shift detected: orders {orderChangePct:F1}%, errors {errorRatio:F1}x baseline.",
            facts);
    }
}
