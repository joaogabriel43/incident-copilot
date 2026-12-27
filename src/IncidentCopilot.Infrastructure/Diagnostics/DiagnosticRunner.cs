using System.Data;
using System.Diagnostics;
using System.Text.Json;
using IncidentCopilot.Core.Abstractions;
using IncidentCopilot.Core.Contracts;
using IncidentCopilot.Core.Diagnostics;
using IncidentCopilot.Core.Domain;
using IncidentCopilot.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace IncidentCopilot.Infrastructure.Diagnostics;

public sealed class DiagnosticRunner(
    string shopDiagReaderConnectionString,
    Func<CopilotDbContext> copilotDbFactory) : IDiagnosticRunner
{
    public const int DefaultLockTimeoutMs = 2000;

    public async Task<DiagnosticExecutionResult> RunAsync(
        string diagnosticId,
        IReadOnlyDictionary<string, object?>? parameters,
        int? timeoutSeconds = null,
        Guid? analysisId = null,
        CancellationToken cancellationToken = default)
    {
        if (!DiagnosticCatalog.TryGet(diagnosticId, out var definition))
        {
            throw new ArgumentException($"Unknown diagnostic ID '{diagnosticId}'.", nameof(diagnosticId));
        }

        return await RunDefinitionAsync(
            definition,
            parameters,
            timeoutSeconds,
            DefaultLockTimeoutMs,
            DiagnosticCatalog.MaxDiagnosticRows,
            analysisId,
            cancellationToken);
    }

    public async Task<DiagnosticExecutionResult> RunDefinitionAsync(
        IDiagnosticDefinition definition,
        IReadOnlyDictionary<string, object?>? parameters,
        int? timeoutSeconds = null,
        int lockTimeoutMs = DefaultLockTimeoutMs,
        int maxRows = DiagnosticCatalog.MaxDiagnosticRows,
        Guid? analysisId = null,
        CancellationToken cancellationToken = default)
    {
        var validation = DiagnosticParameters.Validate(definition.Metadata, parameters);
        if (!validation.IsValid)
        {
            throw new ArgumentException(
                $"Invalid parameters for '{definition.Metadata.Id}': {string.Join("; ", validation.Errors)}",
                nameof(parameters));
        }

        var effectiveTimeout = Math.Clamp(
            timeoutSeconds ?? DiagnosticCatalog.DefaultTimeoutSeconds,
            1,
            DiagnosticCatalog.MaxTimeoutSeconds);
        var effectiveMaxRows = Math.Clamp(maxRows, 1, DiagnosticCatalog.MaxDiagnosticRows);
        var effectiveLockTimeoutMs = Math.Clamp(lockTimeoutMs, 100, 10_000);

        var runId = Guid.NewGuid();
        var startedAt = DateTimeOffset.UtcNow;
        var paramsJson = JsonSerializer.Serialize(validation.Values);

        // Audit BEFORE execution so crashes/timeouts remain traceable.
        await using (var auditDb = copilotDbFactory())
        {
            auditDb.DiagnosticRuns.Add(new DiagnosticRunEntity
            {
                Id = runId,
                AnalysisId = analysisId,
                DiagnosticId = definition.Metadata.Id,
                ParametersJson = paramsJson.Length > 2000 ? paramsJson[..2000] : paramsJson,
                Status = "Running",
                StartedAtUtc = startedAt
            });
            await auditDb.SaveChangesAsync(cancellationToken);
        }

        var sw = Stopwatch.StartNew();
        var rows = new List<IReadOnlyDictionary<string, object?>>();
        var truncated = false;
        var status = DiagnosticRunStatus.Ok;
        string? errorMessage = null;

        try
        {
            await using var conn = new SqlConnection(shopDiagReaderConnectionString);
            await conn.OpenAsync(cancellationToken);

            // Set session guardrails before running the fixed diagnostic query.
            await using (var preamble = new SqlCommand(
                $"SET LOCK_TIMEOUT {effectiveLockTimeoutMs}; SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED;",
                conn)
            { CommandTimeout = effectiveTimeout })
            {
                await preamble.ExecuteNonQueryAsync(cancellationToken);
            }

            await using var cmd = new SqlCommand(definition.ReadSql(), conn)
            {
                CommandTimeout = effectiveTimeout,
                CommandType = CommandType.Text
            };

            // Request one extra row so we can reliably detect truncation past effectiveMaxRows.
            cmd.Parameters.Add(new SqlParameter("@maxRows", SqlDbType.Int) { Value = effectiveMaxRows + 1 });

            foreach (var pDef in definition.Metadata.Parameters)
            {
                var val = validation.Values[pDef.Name];
                if (pDef.Type == ParameterType.Int)
                {
                    cmd.Parameters.Add(new SqlParameter($"@{pDef.Name}", SqlDbType.Int) { Value = val ?? DBNull.Value });
                }
                else
                {
                    var strVal = val as string ?? string.Empty;
                    var maxLen = pDef.MaxLength ?? 200;
                    cmd.Parameters.Add(new SqlParameter($"@{pDef.Name}", SqlDbType.NVarChar, maxLen) { Value = strVal });
                }
            }

            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                if (rows.Count >= effectiveMaxRows)
                {
                    truncated = true;
                    status = DiagnosticRunStatus.RowLimit;
                    break;
                }

                var row = new Dictionary<string, object?>(reader.FieldCount, StringComparer.OrdinalIgnoreCase);
                for (var i = 0; i < reader.FieldCount; i++)
                {
                    var value = reader.IsDBNull(i) ? null : reader.GetValue(i);
                    if (value is string s && s.Length > DiagnosticCatalog.MaxCellLength)
                    {
                        value = s[..DiagnosticCatalog.MaxCellLength];
                    }
                    else if (value is DateTime dt)
                    {
                        value = dt.ToString("O");
                    }

                    row[reader.GetName(i)] = value;
                }

                rows.Add(row);
            }
        }
        catch (SqlException ex) when (ex.Number == -2)
        {
            status = DiagnosticRunStatus.Timeout;
            errorMessage = Truncate($"Command timeout after {effectiveTimeout}s.", 1000);
        }
        catch (SqlException ex) when (ex.Number == 1222)
        {
            status = DiagnosticRunStatus.Timeout;
            errorMessage = Truncate($"Lock timeout exceeded ({effectiveLockTimeoutMs} ms).", 1000);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            status = DiagnosticRunStatus.Timeout;
            errorMessage = "Execution cancelled.";
        }
        catch (Exception ex)
        {
            status = DiagnosticRunStatus.Error;
            errorMessage = Truncate(ex.Message, 1000);
        }

        sw.Stop();
        var finding = status is DiagnosticRunStatus.Ok or DiagnosticRunStatus.RowLimit
            ? definition.Interpret(rows, truncated)
            : new DiagnosticFinding(FindingSeverity.None, $"Diagnostic did not complete ({status}): {errorMessage}", []);

        // Audit AFTER execution.
        await using (var auditDb = copilotDbFactory())
        {
            var entity = await auditDb.DiagnosticRuns.FirstOrDefaultAsync(e => e.Id == runId, CancellationToken.None);
            if (entity is not null)
            {
                entity.Status = status.ToString();
                entity.CompletedAtUtc = DateTimeOffset.UtcNow;
                entity.DurationMs = sw.ElapsedMilliseconds;
                entity.RowCount = rows.Count;
                entity.Truncated = truncated;
                entity.Severity = finding.Severity.ToString();
                entity.Summary = Truncate(finding.Summary, 1000);
                entity.ErrorMessage = errorMessage;
                await auditDb.SaveChangesAsync(CancellationToken.None);
            }
        }

        return new DiagnosticExecutionResult(
            Id: definition.Metadata.Id,
            RunId: runId,
            Parameters: validation.Values,
            Status: status,
            DurationMs: sw.ElapsedMilliseconds,
            RowCount: rows.Count,
            Truncated: truncated,
            Finding: finding,
            Rows: rows,
            ErrorMessage: errorMessage);
    }

    private static string Truncate(string text, int max)
        => text.Length <= max ? text : text[..max];
}
