WITH Windowed AS (
    SELECT
        s.TableName,
        s.ReservedMb,
        s.RowCountEstimate,
        s.CapturedAt,
        ROW_NUMBER() OVER (PARTITION BY s.TableName ORDER BY s.CapturedAt ASC) AS RnAsc,
        ROW_NUMBER() OVER (PARTITION BY s.TableName ORDER BY s.CapturedAt DESC) AS RnDesc
    FROM ops.TableSizeSnapshots s
    CROSS JOIN ops.SimulationClock c
    WHERE s.CapturedAt >= DATEADD(DAY, -@lookbackDays, c.UtcNow)
),
Summary AS (
    SELECT
        w.TableName,
        MIN(CASE WHEN w.RnAsc = 1 THEN w.ReservedMb END) AS StartMb,
        MAX(CASE WHEN w.RnDesc = 1 THEN w.ReservedMb END) AS EndMb,
        MIN(CASE WHEN w.RnAsc = 1 THEN w.RowCountEstimate END) AS StartRows,
        MAX(CASE WHEN w.RnDesc = 1 THEN w.RowCountEstimate END) AS EndRows
    FROM Windowed w
    GROUP BY w.TableName
)
SELECT TOP (@maxRows)
    TableName,
    StartMb,
    EndMb,
    StartRows,
    EndRows,
    CAST(CASE WHEN StartMb > 0 THEN ((EndMb - StartMb) * 100.0 / StartMb) ELSE 0 END AS DECIMAL(18, 2)) AS GrowthPct
FROM Summary
WHERE StartMb > 0
  AND ((EndMb - StartMb) * 100.0 / StartMb) >= @minGrowthPct
ORDER BY GrowthPct DESC;
