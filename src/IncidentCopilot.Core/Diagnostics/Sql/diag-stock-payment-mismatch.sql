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
    CROSS JOIN ops.SimulationClock c
    WHERE o.CreatedAt >= DATEADD(HOUR, -@lookbackHours, c.UtcNow)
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
    CROSS JOIN ops.SimulationClock c
    WHERE o.Status = 'Cancelled'
      AND o.CreatedAt >= DATEADD(HOUR, -@lookbackHours, c.UtcNow)
) mismatches
ORDER BY CreatedAt DESC;
