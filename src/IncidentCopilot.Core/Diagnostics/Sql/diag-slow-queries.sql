SELECT TOP (CASE WHEN @top < @maxRows THEN @top ELSE @maxRows END)
    q.query_id AS QueryId,
    p.plan_id AS PlanId,
    SUM(rs.count_executions) AS ExecutionCount,
    CAST(AVG(rs.avg_duration) / 1000.0 AS DECIMAL(18, 2)) AS AvgDurationMs,
    CAST(MAX(rs.max_duration) / 1000.0 AS DECIMAL(18, 2)) AS MaxDurationMs,
    CAST(AVG(rs.avg_logical_io_reads) AS DECIMAL(18, 2)) AS AvgLogicalReads,
    SUBSTRING(qt.query_sql_text, 1, 512) AS QueryText
FROM sys.query_store_runtime_stats rs
INNER JOIN sys.query_store_plan p ON p.plan_id = rs.plan_id
INNER JOIN sys.query_store_query q ON q.query_id = p.query_id
INNER JOIN sys.query_store_query_text qt ON qt.query_text_id = q.query_text_id
WHERE rs.last_execution_time >= DATEADD(MINUTE, -@lookbackMinutes, SYSUTCDATETIME())
GROUP BY q.query_id, p.plan_id, qt.query_sql_text
ORDER BY AvgDurationMs DESC;
