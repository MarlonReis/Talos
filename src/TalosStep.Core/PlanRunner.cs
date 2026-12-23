namespace TalosStep.Core;

/// <summary>One open connection to the application under test. Disposing it releases everything the runner opened.</summary>
/// <remarks><b>Tip:</b> Close in <see cref="IAsyncDisposable.DisposeAsync"/> only what the session opened itself.</remarks>
public interface IUiSession : IUiDriver, IAsyncDisposable { }

/// <summary>
/// Opens a session for one attempt. Implement it to run plans against something other than the Windows desktop, for example an
/// in-memory screen.
/// </summary>
/// <example>
/// A session that accepts every step. It is useful to test the plan itself.
/// <code language="csharp">
/// public sealed class AlwaysReady : IUiSessionFactory, IUiSession
/// {
///     public ValueTask&lt;IUiSession> OpenAsync(AttemptId attempt, CancellationToken token) => new(this);
///     public ValueTask&lt;Probe> TryAsync(Command command, CancellationToken token) => new(Probe.Complete);
///     public ValueTask DisposeAsync() => ValueTask.CompletedTask;
/// }
/// </code>
/// </example>
public interface IUiSessionFactory
{
    /// <summary>Opens the application, or the double that replaces it, and returns when it is ready for the first step.</summary>
    /// <param name="attempt">The identity of the attempt that needs the session.</param>
    /// <param name="token">Cancelled when <see cref="RunLimits.Open"/> or the attempt runs out of time, or when the caller cancels.</param>
    /// <returns>A session that the runner disposes at the end of the attempt.</returns>
    ValueTask<IUiSession> OpenAsync(AttemptId attempt, CancellationToken token);
}

/// <summary>
/// Runs the commands of one plan against a session, in order, within the configured limits. It owns the clock, the deadlines, the ordered events and
/// the final status, and it knows nothing about Windows. The first failure is kept as the cause. Later failures become warnings.
/// </summary>
/// <remarks>
/// <para>The order of one attempt:</para>
/// <code language="text">
/// OpenAsync --> step 1 --> step 2 --> ... --> DisposeAsync --> RunResult
///     |            |                               ^
///     +-- failure -+-- the other steps are skipped-+   (a session that never opened is not disposed)
/// </code>
/// <para>Set <see cref="Observer"/> to follow the steps while they run. It cannot change the attempt.</para>
/// <para>It writes no evidence, so <see cref="RunResult.Manifest"/> is always null.</para>
/// <para>
/// <b>Tip:</b> Most tests do not create it. Pass the sessions to <c>SuiteBuilder.WithSessions</c> and the suite creates the runner with
/// its own limits.
/// </para>
/// </remarks>
public sealed class PlanRunner : IPlanExecutor
{
    /// <summary>Opens the session of each attempt.</summary>
    private readonly IUiSessionFactory _sessions;
    /// <summary>The limits of each attempt, already checked.</summary>
    private readonly RunLimits _limits;
    /// <summary>The only source of time, for deadlines and for events.</summary>
    private readonly TimeProvider _clock;
    /// <summary>Repeats the query of each step.</summary>
    private readonly PollingEngine _engine;

    /// <summary>Creates a runner. It can be used for several attempts.</summary>
    /// <param name="sessions">Opens one session for each attempt.</param>
    /// <param name="limits">The time limits of each attempt.</param>
    /// <param name="clock">The source of time. Use <see cref="TimeProvider.System"/> outside tests.</param>
    /// <param name="wait">Chooses the pause between two queries. Null means <see cref="FixedWait"/>.</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="sessions"/>, <paramref name="limits"/> or <paramref name="clock"/> is null.
    /// </exception>
    /// <exception cref="ArgumentException">A limit is out of range. The message names every one of them.</exception>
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

    /// <summary>Receives each step when it starts and when it ends, or null.</summary>
    public IRunObserver? Observer { get; init; }

    /// <inheritdoc/>
    public async Task<RunResult> ExecuteAsync(AttemptId attempt, IReadOnlyList<Command> commands, CancellationToken token)
    {
        var notifier = RunNotifier.For(Observer, attempt, _clock);
        notifier?.AttemptStarted();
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
                await RunStepAsync(session, command, started, steps, notifier, linked.Token).ConfigureAwait(false);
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
        var result = new RunResult(attempt, OutcomeMap.From(error), steps, null, error, warnings);
        notifier?.AttemptFinished(result);
        return result;
    }

    /// <summary>Opens the session within the opening limit.</summary>
    /// <param name="attempt">The identity of the attempt.</param>
    /// <param name="token">The token of the attempt.</param>
    /// <returns>The open session.</returns>
    /// <exception cref="TimeoutException">The opening limit ran out while the attempt still had time.</exception>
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

    /// <summary>Runs one step within the time that is left and records its event, whether it passes or fails.</summary>
    /// <param name="session">The open session.</param>
    /// <param name="command">The step to run.</param>
    /// <param name="attemptStart">The timestamp at which the attempt started.</param>
    /// <param name="steps">Receives the event of the step.</param>
    /// <param name="notifier">Tells the observer when the step starts and ends, or null.</param>
    /// <param name="token">The token of the attempt.</param>
    /// <returns>A task that ends when the step is complete.</returns>
    /// <exception cref="TimeoutException">The attempt or the step has no time left.</exception>
    private async Task RunStepAsync(IUiSession session, Command command, long attemptStart, List<StepEvent> steps, RunNotifier? notifier,
        CancellationToken token)
    {
        // A step never gets more time than the attempt has left.
        var remaining = _limits.Attempt - _clock.GetElapsedTime(attemptStart);
        if (remaining <= TimeSpan.Zero) throw new TimeoutException("Attempt deadline exceeded.");
        var budget = RunLimits.Shorter(remaining, _limits.Step);
        long start = _clock.GetTimestamp();
        var utc = _clock.GetUtcNow();
        string state = "Passed";
        StepEvent Event(double duration, string value) =>
            new(steps.Count + 1, utc, command.Operation, command.Selector, command.Origin, duration, value);
        // Only the time limit of the attempt applies to a callback of the test.
        notifier?.StepStarted(Event(0, "Started"), command.Fixture == null ? budget : null);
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
            var done = Event(_clock.GetElapsedTime(start).TotalMilliseconds, state);
            steps.Add(done);
            notifier?.StepFinished(done);
        }
    }
}
