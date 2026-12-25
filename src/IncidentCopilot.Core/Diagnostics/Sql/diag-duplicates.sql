SELECT TOP (CASE WHEN @top < @maxRows THEN @top ELSE @maxRows END)
    EntityName,
    DuplicateKey,
    DuplicateCount
FROM (
    SELECT
        'dbo.Payments.ProviderTransactionId' AS EntityName,
        CAST(p.ProviderTransactionId AS NVARCHAR(200)) AS DuplicateKey,
        COUNT(1) AS DuplicateCount
    FROM dbo.Payments p
    GROUP BY p.ProviderTransactionId
    HAVING COUNT(1) > 1

    UNION ALL

    SELECT
        'dbo.Customers.Email' AS EntityName,
        CAST(c.Email AS NVARCHAR(200)) AS DuplicateKey,
        COUNT(1) AS DuplicateCount
    FROM dbo.Customers c
    GROUP BY c.Email
    HAVING COUNT(1) > 1
) dups
ORDER BY DuplicateCount DESC, EntityName ASC;
