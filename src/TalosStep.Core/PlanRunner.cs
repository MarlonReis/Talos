namespace TalosStep.Core;

/// <summary>One open connection to the application under test. Disposing it releases everything the runner opened.</summary>
public interface IUiSession : IUiDriver, IAsyncDisposable { }

/// <summary>Opens a session for one attempt. The Windows desktop and an in-memory test double both implement it.</summary>
public interface IUiSessionFactory
{
    ValueTask<IUiSession> OpenAsync(AttemptId attempt, CancellationToken token);
}

/// <summary>
/// Runs the commands of one plan against a session, in order, within the configured limits. It owns the clock, the deadlines, the ordered events and
/// the final status, and it knows nothing about Windows. The first failure is kept as the cause. Later failures become warnings.
/// </summary>
public sealed class PlanRunner : IPlanExecutor
{
    private readonly IUiSessionFactory _sessions;
    private readonly RunLimits _limits;
    private readonly TimeProvider _clock;
    private readonly PollingEngine _engine;

    public PlanRunner(IUiSessionFactory sessions, RunLimits limits, TimeProvider clock, IWaitStrategy? wait = null)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentNullException.ThrowIfNull(clock);
        var problems = limits.Problems();
        if (problems.Length > 0) throw new ArgumentException("Invalid limits: " + string.Join(", ", problems));
        (_sessions, _limits, _clock) = (sessions, limits, clock);
        _engine = new PollingEngine(clock, limits.Poll, wait);
    }

    public async Task<RunResult> ExecuteAsync(AttemptId attempt, IReadOnlyList<Command> commands, CancellationToken token)
    {
        var steps = new List<StepEvent>();
        var warnings = new List<string>();
        Exception? error = null;
        void Record(Exception failure)
        {
            if (error == null) error = failure;
            else warnings.Add(failure.GetType().Name);
        }

        long started = _clock.GetTimestamp();
        using var deadline = new CancellationTokenSource(_limits.Attempt, _clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, deadline.Token);
        IUiSession? session = null;
        try
        {
            linked.Token.ThrowIfCancellationRequested();
            session = await OpenAsync(attempt, linked.Token).ConfigureAwait(false);
            foreach (var command in commands)
            {
                linked.Token.ThrowIfCancellationRequested();
                await RunStepAsync(session, command, started, steps, linked.Token).ConfigureAwait(false);
            }
        }
        catch (Exception failure)
        {
            Record(failure);
        }
        if (session != null)
        {
            try
            {
                await session.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception failure)
            {
                Record(failure);
            }
        }
        // The attempt limit cancels the same token the caller can cancel. Only the caller's token means the caller cancelled.
        if (error is OperationCanceledException && !token.IsCancellationRequested)
            error = new TimeoutException("Attempt deadline exceeded.", error);
        return new RunResult(attempt, OutcomeMap.From(error), steps, null, error, warnings);
    }

    private async Task<IUiSession> OpenAsync(AttemptId attempt, CancellationToken token)
    {
        using var limit = new CancellationTokenSource(_limits.Open, _clock);
        using var scope = CancellationTokenSource.CreateLinkedTokenSource(token, limit.Token);
        try
        {
            return await _sessions.OpenAsync(attempt, scope.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException failure) when (!token.IsCancellationRequested && limit.IsCancellationRequested)
        {
            throw new TimeoutException("Open deadline exceeded.", failure);
        }
    }

    private async Task RunStepAsync(IUiSession session, Command command, long attemptStart, List<StepEvent> steps, CancellationToken token)
    {
        // A step never gets more time than the attempt has left.
        var remaining = _limits.Attempt - _clock.GetElapsedTime(attemptStart);
        if (remaining <= TimeSpan.Zero) throw new TimeoutException("Attempt deadline exceeded.");
        var budget = RunLimits.Shorter(remaining, _limits.Step);
        long start = _clock.GetTimestamp();
        var utc = _clock.GetUtcNow();
        string state = "Passed";
        try
        {
            if (command.Fixture != null) await command.Fixture(token).ConfigureAwait(false);
            else await _engine.ExecuteAsync(session, command, budget, token).ConfigureAwait(false);
        }
        catch (Exception failure)
        {
            state = failure.GetType().Name;
            throw;
        }
        finally
        {
            steps.Add(new StepEvent(steps.Count + 1, utc, command.Operation, command.Selector, command.Origin,
                _clock.GetElapsedTime(start).TotalMilliseconds, state));
        }
    }
}
