using System.Data;
using Microsoft.Data.SqlClient;

namespace IncidentCopilot.Infrastructure.ShopDb;

public sealed class ShopDbSeeder
{
    public static async Task SeedAsync(
        string shopConnectionString,
        SeedScale? scale = null,
        CancellationToken cancellationToken = default)
    {
        scale ??= SeedScale.Default;

        await using var conn = new SqlConnection(shopConnectionString);
        await conn.OpenAsync(cancellationToken);

        await using (var checkCmd = new SqlCommand("SELECT COUNT(1) FROM dbo.Customers;", conn))
        {
            var count = (int)(await checkCmd.ExecuteScalarAsync(cancellationToken) ?? 0);
            if (count > 0)
            {
                return;
            }
        }

        var rng = new Random(42);
        var now = SimulationClock.UtcNow;

        var customers = BuildCustomers(scale.Customers, rng, now);
        await BulkInsertAsync(conn, "dbo.Customers", customers, cancellationToken);

        var products = BuildProducts(scale.Products, rng, out var productPrices);
        await BulkInsertAsync(conn, "dbo.Products", products, cancellationToken);

        var inventory = BuildInventory(scale.Products, rng, now);
        await BulkInsertAsync(conn, "dbo.Inventory", inventory, cancellationToken);

        await SeedOrdersAndChildrenAsync(conn, scale, rng, now, productPrices, cancellationToken);

        var audit = BuildAuditEvents(scale.AuditEvents, rng, now);
        await BulkInsertAsync(conn, "dbo.AuditEvents", audit, cancellationToken);

        await SeedOpsTablesAsync(conn, now, rng, scale.Orders, cancellationToken);
    }

    private static DataTable BuildCustomers(int count, Random rng, DateTime now)
    {
        var table = new DataTable();
        table.Columns.Add("CustomerId", typeof(int));
        table.Columns.Add("Email", typeof(string));
        table.Columns.Add("FullName", typeof(string));
        table.Columns.Add("Tier", typeof(string));
        table.Columns.Add("CreatedAt", typeof(DateTime));

        string[] tiers = ["standard", "standard", "standard", "silver", "gold"];
        string[] firstNames = ["Alex", "Jordan", "Taylor", "Morgan", "Casey", "Riley", "Sam", "Chris", "Jamie", "Avery"];
        string[] lastNames = ["Rivera", "Brooks", "Hayes", "Cooper", "Bennett", "Parker", "Reed", "Foster", "Price", "Cole"];

        for (var i = 1; i <= count; i++)
        {
            var first = firstNames[rng.Next(firstNames.Length)];
            var last = lastNames[rng.Next(lastNames.Length)];
            var tier = tiers[rng.Next(tiers.Length)];
            var createdAt = now.AddDays(-rng.Next(31, 400)).AddMinutes(-rng.Next(1440));
            table.Rows.Add(i, $"customer.{i}@brightcart.example", $"{first} {last}", tier, createdAt);
        }

        return table;
    }

    private static DataTable BuildProducts(int count, Random rng, out decimal[] prices)
    {
        var table = new DataTable();
        table.Columns.Add("ProductId", typeof(int));
        table.Columns.Add("Sku", typeof(string));
        table.Columns.Add("Name", typeof(string));
        table.Columns.Add("Category", typeof(string));
        table.Columns.Add("Price", typeof(decimal));
        table.Columns.Add("Active", typeof(bool));

        string[] categories = ["electronics", "home", "kitchen", "apparel", "books", "fitness", "garden", "office"];
        prices = new decimal[count + 1];

        for (var i = 1; i <= count; i++)
        {
            var category = categories[rng.Next(categories.Length)];
            var price = Math.Round((decimal)(9.90 + rng.NextDouble() * 390.0), 2);
            prices[i] = price;
            table.Rows.Add(i, $"BC-{category[..3].ToUpperInvariant()}-{i:D5}", $"BrightCart {category} item {i}", category, price, true);
        }

        return table;
    }

    private static DataTable BuildInventory(int productCount, Random rng, DateTime now)
    {
        var table = new DataTable();
        table.Columns.Add("ProductId", typeof(int));
        table.Columns.Add("QuantityOnHand", typeof(int));
        table.Columns.Add("ReservedQuantity", typeof(int));
        table.Columns.Add("UpdatedAt", typeof(DateTime));

        for (var i = 1; i <= productCount; i++)
        {
            table.Rows.Add(i, rng.Next(200, 5000), rng.Next(0, 20), now.AddMinutes(-rng.Next(5, 180)));
        }

        return table;
    }

    private static async Task SeedOrdersAndChildrenAsync(
        SqlConnection conn,
        SeedScale scale,
        Random rng,
        DateTime now,
        decimal[] productPrices,
        CancellationToken cancellationToken)
    {
        const int batchSize = 25_000;
        const int totalWindowMinutes = 30 * 24 * 60; // 30 days

        long itemId = 1;
        long movementId = 1;

        for (var start = 1; start <= scale.Orders; start += batchSize)
        {
            var end = Math.Min(start + batchSize - 1, scale.Orders);

            var orders = new DataTable();
            orders.Columns.Add("OrderId", typeof(int));
            orders.Columns.Add("CustomerId", typeof(int));
            orders.Columns.Add("Status", typeof(string));
            orders.Columns.Add("TotalAmount", typeof(decimal));
            orders.Columns.Add("CreatedAt", typeof(DateTime));
            orders.Columns.Add("Notes", typeof(string));

            var items = new DataTable();
            items.Columns.Add("OrderItemId", typeof(long));
            items.Columns.Add("OrderId", typeof(int));
            items.Columns.Add("ProductId", typeof(int));
            items.Columns.Add("Quantity", typeof(int));
            items.Columns.Add("UnitPrice", typeof(decimal));

            var payments = new DataTable();
            payments.Columns.Add("PaymentId", typeof(int));
            payments.Columns.Add("OrderId", typeof(int));
            payments.Columns.Add("ProviderTransactionId", typeof(string));
            payments.Columns.Add("Status", typeof(string));
            payments.Columns.Add("Amount", typeof(decimal));
            payments.Columns.Add("PaidAt", typeof(DateTime));

            var movements = new DataTable();
            movements.Columns.Add("MovementId", typeof(long));
            movements.Columns.Add("OrderId", typeof(int));
            movements.Columns.Add("ProductId", typeof(int));
            movements.Columns.Add("DeltaQuantity", typeof(int));
            movements.Columns.Add("MovementType", typeof(string));
            movements.Columns.Add("CreatedAt", typeof(DateTime));

            for (var orderId = start; orderId <= end; orderId++)
            {
                var customerId = rng.Next(1, scale.Customers + 1);
                var minutesAgo = (int)((long)(orderId - 1) * totalWindowMinutes / scale.Orders);
                var createdAt = now.AddMinutes(-minutesAgo);
                var statusRoll = rng.Next(100);
                var status = statusRoll < 80 ? "Paid" : statusRoll < 92 ? "Shipped" : statusRoll < 97 ? "Pending" : "Cancelled";

                var itemCount = rng.Next(1, 4);
                decimal total = 0m;
                for (var j = 0; j < itemCount; j++)
                {
                    var productId = rng.Next(1, scale.Products + 1);
                    var qty = rng.Next(1, 4);
                    var price = productPrices[productId];
                    total += price * qty;
                    items.Rows.Add(itemId++, orderId, productId, qty, price);

                    if (status is "Paid" or "Shipped")
                    {
                        movements.Rows.Add(movementId++, orderId, productId, -qty, "Sale", createdAt.AddMinutes(1));
                    }
                }

                var notes = orderId % 50 == 0 ? "gift wrap requested" : (orderId % 37 == 0 ? "express delivery" : null);
                orders.Rows.Add(orderId, customerId, status, total, createdAt, (object?)notes ?? DBNull.Value);

                var payStatus = status is "Paid" or "Shipped" ? "Paid" : status == "Cancelled" ? "Refunded" : "Pending";
                var paidAt = payStatus == "Paid" ? (object)createdAt.AddSeconds(30) : DBNull.Value;
                payments.Rows.Add(orderId, orderId, $"TX-{orderId:D8}", payStatus, total, paidAt);
            }

            await BulkInsertAsync(conn, "dbo.Orders", orders, cancellationToken);
            await BulkInsertAsync(conn, "dbo.OrderItems", items, cancellationToken);
            await BulkInsertAsync(conn, "dbo.Payments", payments, cancellationToken);
            await BulkInsertAsync(conn, "dbo.InventoryMovements", movements, cancellationToken);
        }
    }

    private static DataTable BuildAuditEvents(int count, Random rng, DateTime now)
    {
        var table = new DataTable();
        table.Columns.Add("EntityType", typeof(string));
        table.Columns.Add("EntityId", typeof(string));
        table.Columns.Add("Action", typeof(string));
        table.Columns.Add("Payload", typeof(string));
        table.Columns.Add("CreatedAt", typeof(DateTime));

        string[] entities = ["Order", "Payment", "Customer", "Inventory"];
        string[] actions = ["Created", "Updated", "Verified"];

        for (var i = 1; i <= count; i++)
        {
            table.Rows.Add(
                entities[rng.Next(entities.Length)],
                rng.Next(1, 50_000).ToString(),
                actions[rng.Next(actions.Length)],
                "{\"source\":\"seed\",\"level\":\"info\"}",
                now.AddMinutes(-rng.Next(1, 30 * 24 * 60)));
        }

        return table;
    }

    private static async Task SeedOpsTablesAsync(
        SqlConnection conn,
        DateTime now,
        Random rng,
        int orderCount,
        CancellationToken cancellationToken)
    {
        const string schedulesSql = """
            INSERT INTO ops.JobSchedules (JobName, IntervalMinutes, MaxAllowedDelayMinutes, IsEnabled)
            VALUES
                ('InventorySync', 60, 90, 1),
                ('PaymentReconciliation', 30, 60, 1),
                ('CatalogIndexer', 120, 180, 1),
                ('DailySalesSummary', 1440, 1560, 1);
            """;
        await using (var cmd = new SqlCommand(schedulesSql, conn))
        {
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        var jobRuns = new DataTable();
        jobRuns.Columns.Add("JobName", typeof(string));
        jobRuns.Columns.Add("StartedAt", typeof(DateTime));
        jobRuns.Columns.Add("FinishedAt", typeof(DateTime));
        jobRuns.Columns.Add("Status", typeof(string));
        jobRuns.Columns.Add("ErrorMessage", typeof(string));

        for (var i = 0; i < 48; i++)
        {
            var t = now.AddMinutes(-15 - i * 60);
            jobRuns.Rows.Add("InventorySync", t, t.AddSeconds(45), "Succeeded", DBNull.Value);
        }
        for (var i = 0; i < 48; i++)
        {
            var t = now.AddMinutes(-10 - i * 30);
            jobRuns.Rows.Add("PaymentReconciliation", t, t.AddSeconds(20), "Succeeded", DBNull.Value);
        }
        for (var i = 0; i < 24; i++)
        {
            var t = now.AddMinutes(-20 - i * 120);
            jobRuns.Rows.Add("CatalogIndexer", t, t.AddSeconds(90), "Succeeded", DBNull.Value);
        }
        for (var i = 0; i < 7; i++)
        {
            var t = now.AddMinutes(-120 - i * 1440);
            jobRuns.Rows.Add("DailySalesSummary", t, t.AddMinutes(3), "Succeeded", DBNull.Value);
        }
        await BulkInsertAsync(conn, "ops.JobRuns", jobRuns, cancellationToken);

        var errors = new DataTable();
        errors.Columns.Add("Service", typeof(string));
        errors.Columns.Add("Severity", typeof(string));
        errors.Columns.Add("ErrorCode", typeof(string));
        errors.Columns.Add("Message", typeof(string));
        errors.Columns.Add("OccurredAt", typeof(DateTime));

        const int hours = 30 * 24;
        for (var h = 0; h < hours; h++)
        {
            var countInHour = 1 + (h % 3 == 0 ? 1 : 0);
            for (var e = 0; e < countInHour; e++)
            {
                errors.Rows.Add(
                    "checkout-api",
                    "Warning",
                    "TRANSIENT_RETRY",
                    "Transient gateway retry succeeded on attempt 2.",
                    now.AddHours(-h).AddMinutes(-rng.Next(0, 60)));
            }
        }
        await BulkInsertAsync(conn, "ops.ErrorLog", errors, cancellationToken);

        var snapshots = new DataTable();
        snapshots.Columns.Add("TableName", typeof(string));
        snapshots.Columns.Add("RowCountEstimate", typeof(long));
        snapshots.Columns.Add("ReservedMb", typeof(decimal));
        snapshots.Columns.Add("CapturedAt", typeof(DateTime));

        for (var d = 14; d >= 0; d--)
        {
            var capturedAt = now.AddDays(-d).AddHours(-1);
            var progress = 1.0 - (d * 0.01);
            snapshots.Rows.Add("dbo.Orders", (long)(orderCount * progress), Math.Round((decimal)(85.0 * progress), 2), capturedAt);
            snapshots.Rows.Add("dbo.AuditEvents", (long)(5000 + (14 - d) * 80), Math.Round((decimal)(2.5 + (14 - d) * 0.05), 2), capturedAt);
            snapshots.Rows.Add("dbo.Payments", (long)(orderCount * progress), Math.Round((decimal)(48.0 * progress), 2), capturedAt);
            snapshots.Rows.Add("dbo.OrderItems", (long)(orderCount * 2.0 * progress), Math.Round((decimal)(110.0 * progress), 2), capturedAt);
        }
        await BulkInsertAsync(conn, "ops.TableSizeSnapshots", snapshots, cancellationToken);
    }

    private static async Task BulkInsertAsync(SqlConnection conn, string destinationTable, DataTable table, CancellationToken cancellationToken)
    {
        using var bulk = new SqlBulkCopy(conn)
        {
            DestinationTableName = destinationTable,
            BulkCopyTimeout = 120,
            BatchSize = 10_000
        };

        foreach (DataColumn col in table.Columns)
        {
            bulk.ColumnMappings.Add(col.ColumnName, col.ColumnName);
        }

        await bulk.WriteToServerAsync(table, cancellationToken);
    }
}
