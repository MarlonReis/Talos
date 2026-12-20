using TalosStep.Core;

namespace TalosStep.Tests;

/// <summary>
/// An application that lives in memory. Each query returns what a script says, so a test can make a result appear after any number of checks.
/// It records every query, so a test can count how many times an action was sent.
/// </summary>
internal sealed class InMemorySession : IUiSession
{
    private readonly Func<Command, int, CancellationToken, Probe> _script;
    private readonly Dictionary<Operation, int> _calls = [];

    public InMemorySession(Func<Command, int, CancellationToken, Probe> script) => _script = script;

    /// <summary>Every command is complete at the first query.</summary>
    public static InMemorySession Immediate() => new((_, _, _) => Probe.Complete);

    /// <summary>The given operation answers Retry for its first <paramref name="times"/> queries and Complete after that.</summary>
    public static InMemorySession Delayed(Operation operation, int times) =>
        new((command, number, _) => command.Operation == operation && number <= times ? Probe.Retry : Probe.Complete);

    public List<Command> Seen { get; } = [];
    public int Disposals { get; private set; }
    public Exception? DisposeFailure { get; init; }
    /// <summary>When set, releasing the session waits for this task.</summary>
    public Task? DisposeGate { get; init; }

    /// <summary>How many times this operation was queried. For an action, each query is one send.</summary>
    public int Calls(Operation operation) => _calls.GetValueOrDefault(operation);

    public ValueTask<Probe> TryAsync(Command command, CancellationToken token)
    {
        Seen.Add(command);
        _calls[command.Operation] = _calls.GetValueOrDefault(command.Operation) + 1;
        return ValueTask.FromResult(_script(command, _calls[command.Operation], token));
    }

    public ValueTask DisposeAsync()
    {
        Disposals++;
        if (DisposeGate != null) return new ValueTask(DisposeGate);
        return DisposeFailure == null ? ValueTask.CompletedTask : ValueTask.FromException(DisposeFailure);
    }
}

/// <summary>Opens one in-memory session per attempt. A test can also make opening slow or failing.</summary>
internal sealed class InMemorySessions(InMemorySession session, Func<AttemptId, CancellationToken, Task>? beforeOpen = null) : IUiSessionFactory
{
    public int Opened { get; private set; }
    public List<AttemptId> Attempts { get; } = [];

    public async ValueTask<IUiSession> OpenAsync(AttemptId attempt, CancellationToken token)
    {
        Attempts.Add(attempt);
        if (beforeOpen != null) await beforeOpen(attempt, token).ConfigureAwait(false);
        Opened++;
        return session;
    }
}

/// <summary>Time moves because a test says so, but timers never fire. It shows what happens when the clock passes a limit before its timer is noticed.</summary>
internal sealed class SilentClock : TimeProvider
{
    private long _now;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => _now;
    public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddTicks(_now);
    public void Set(TimeSpan time) => _now = time.Ticks;
    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) => new Quiet();

    private sealed class Quiet : ITimer
    {
        public bool Change(TimeSpan dueTime, TimeSpan period) => true;
        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
