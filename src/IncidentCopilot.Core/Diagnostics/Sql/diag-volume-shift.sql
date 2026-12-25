WITH ClockRef AS (
    SELECT UtcNow FROM ops.SimulationClock
),
OrdersAgg AS (
    SELECT
        SUM(CASE WHEN o.CreatedAt >= DATEADD(HOUR, -@recentHours, c.UtcNow) THEN 1 ELSE 0 END) AS RecentOrders,
        SUM(CASE WHEN o.CreatedAt < DATEADD(HOUR, -@recentHours, c.UtcNow)
                  AND o.CreatedAt >= DATEADD(HOUR, -(@recentHours + @baselineHours), c.UtcNow) THEN 1 ELSE 0 END) AS BaselineOrders
    FROM dbo.Orders o
    CROSS JOIN ClockRef c
    WHERE o.CreatedAt >= DATEADD(HOUR, -(@recentHours + @baselineHours), c.UtcNow)
),
ErrorsAgg AS (
    SELECT
        SUM(CASE WHEN e.OccurredAt >= DATEADD(HOUR, -@recentHours, c.UtcNow) THEN 1 ELSE 0 END) AS RecentErrors,
        SUM(CASE WHEN e.OccurredAt < DATEADD(HOUR, -@recentHours, c.UtcNow)
                  AND e.OccurredAt >= DATEADD(HOUR, -(@recentHours + @baselineHours), c.UtcNow) THEN 1 ELSE 0 END) AS BaselineErrors
    FROM ops.ErrorLog e
    CROSS JOIN ClockRef c
    WHERE e.OccurredAt >= DATEADD(HOUR, -(@recentHours + @baselineHours), c.UtcNow)
)
SELECT TOP (@maxRows)
    o.RecentOrders,
    o.BaselineOrders,
    CAST(o.RecentOrders * 1.0 / @recentHours AS DECIMAL(18, 2)) AS RecentOrdersPerHour,
    CAST(o.BaselineOrders * 1.0 / @baselineHours AS DECIMAL(18, 2)) AS BaselineOrdersPerHour,
    CAST(CASE WHEN o.BaselineOrders > 0
              THEN ((o.RecentOrders * 1.0 / @recentHours) - (o.BaselineOrders * 1.0 / @baselineHours)) * 100.0
                   / (o.BaselineOrders * 1.0 / @baselineHours)
              ELSE 0 END AS DECIMAL(18, 2)) AS OrderChangePct,
    e.RecentErrors,
    e.BaselineErrors,
    CAST(e.RecentErrors * 1.0 / @recentHours AS DECIMAL(18, 2)) AS RecentErrorsPerHour,
    CAST(e.BaselineErrors * 1.0 / @baselineHours AS DECIMAL(18, 2)) AS BaselineErrorsPerHour,
    CAST(CASE WHEN e.BaselineErrors > 0
              THEN (e.RecentErrors * 1.0 / @recentHours) / (e.BaselineErrors * 1.0 / @baselineHours)
              ELSE e.RecentErrors * 1.0 END AS DECIMAL(18, 2)) AS ErrorSpikeRatio
FROM OrdersAgg o
CROSS JOIN ErrorsAgg e;
