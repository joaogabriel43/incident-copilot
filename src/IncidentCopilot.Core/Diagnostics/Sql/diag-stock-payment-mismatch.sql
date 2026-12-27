DECLARE @cutoff DATETIME2(3) = (
    SELECT DATEADD(HOUR, -@lookbackHours, UtcNow)
    FROM ops.SimulationClock
);

SELECT TOP (@maxRows)
    MismatchType,
    OrderId,
    OrderStatus,
    CreatedAt
FROM (
    SELECT
        'PaidWithoutStockMovement' AS MismatchType,
        o.OrderId,
        o.Status AS OrderStatus,
        o.CreatedAt
    FROM dbo.Orders o
    INNER JOIN dbo.Payments p ON p.OrderId = o.OrderId AND p.Status = 'Paid'
    WHERE o.CreatedAt >= @cutoff
      AND NOT EXISTS (
          SELECT 1
          FROM dbo.InventoryMovements m
          WHERE m.OrderId = o.OrderId AND m.MovementType = 'Sale'
      )

    UNION ALL

    SELECT
        'CancelledWithSaleMovement' AS MismatchType,
        o.OrderId,
        o.Status AS OrderStatus,
        o.CreatedAt
    FROM dbo.Orders o
    INNER JOIN dbo.InventoryMovements m ON m.OrderId = o.OrderId AND m.MovementType = 'Sale'
    WHERE o.Status = 'Cancelled'
      AND o.CreatedAt >= @cutoff
) mismatches
ORDER BY CreatedAt DESC;
