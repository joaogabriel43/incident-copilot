namespace IncidentCopilot.Infrastructure.Scenarios;

public interface IShopScenario
{
    string Name { get; }
    string Description { get; }
    Task EnableAsync(string shopConnectionString, CancellationToken cancellationToken = default);
    Task DisableAsync(string shopConnectionString, CancellationToken cancellationToken = default);
}

public sealed class BlockingScenarioHandle : IAsyncDisposable
{
    private readonly Microsoft.Data.SqlClient.SqlConnection _blockerConn;
    private readonly Microsoft.Data.SqlClient.SqlTransaction _blockerTx;
    private readonly Microsoft.Data.SqlClient.SqlConnection _waiterConn;
    private readonly CancellationTokenSource _waiterCts;
    private readonly Task _waiterTask;

    public BlockingScenarioHandle(
        Microsoft.Data.SqlClient.SqlConnection blockerConn,
        Microsoft.Data.SqlClient.SqlTransaction blockerTx,
        Microsoft.Data.SqlClient.SqlConnection waiterConn,
        CancellationTokenSource waiterCts,
        Task waiterTask)
    {
        _blockerConn = blockerConn;
        _blockerTx = blockerTx;
        _waiterConn = waiterConn;
        _waiterCts = waiterCts;
        _waiterTask = waiterTask;
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await _waiterCts.CancelAsync();
        }
        catch
        {
            // Ignore cancellation race on cleanup.
        }

        try
        {
            await _blockerTx.RollbackAsync();
        }
        catch
        {
            // Connection may already be closed.
        }

        try
        {
            await _waiterTask;
        }
        catch
        {
            // Expected cancellation/timeout on waiter task.
        }

        await _blockerTx.DisposeAsync();
        await _blockerConn.DisposeAsync();
        await _waiterConn.DisposeAsync();
        _waiterCts.Dispose();
    }
}
