namespace IncidentCopilot.Core.Analysis;

public sealed record TransportAttemptSnapshot(int Attempts, int Retries, IReadOnlyList<string> Log);

public static class TransportAttemptTracker
{
    private sealed class State
    {
        public List<string> Log { get; } = [];
        public int Retries { get; set; }
    }

    private static readonly AsyncLocal<State?> CurrentState = new();

    public static IDisposable BeginScope()
    {
        var previous = CurrentState.Value;
        CurrentState.Value = new State();
        return new ScopeHandle(previous);
    }

    public static void Record(string entry, bool isRetry)
    {
        var state = CurrentState.Value;
        if (state is null)
        {
            return;
        }

        lock (state)
        {
            state.Log.Add(entry);
            if (isRetry)
            {
                state.Retries++;
            }
        }
    }

    public static TransportAttemptSnapshot Snapshot()
    {
        var state = CurrentState.Value;
        if (state is null)
        {
            return new TransportAttemptSnapshot(0, 0, []);
        }

        lock (state)
        {
            return new TransportAttemptSnapshot(state.Log.Count, state.Retries, state.Log.ToList());
        }
    }

    private sealed class ScopeHandle(State? previous) : IDisposable
    {
        public void Dispose() => CurrentState.Value = previous;
    }
}
