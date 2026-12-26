using System.Threading.Channels;

namespace TalosStep.Core;

/// <summary>What a <see cref="RunEvent"/> says.</summary>
public enum RunEventKind
{
    /// <summary>The attempt began. No step ran yet.</summary>
    AttemptStarted,
    /// <summary>A step is about to run. <see cref="RunEvent.Step"/> has its data, a duration of zero and the state <c>Started</c>.</summary>
    StepStarted,
    /// <summary>A step ended. <see cref="RunEvent.Step"/> is the same event that the result will have.</summary>
    StepFinished,
    /// <summary>A command, a dependency or the application changed its state. <see cref="RunEvent.Phase"/> has the data.</summary>
    Lifecycle,
    /// <summary>The attempt ended. It is the last event of the attempt.</summary>
    AttemptFinished,
}

/// <summary>What happened around the application, without arguments and folders.</summary>
/// <param name="Phase">Before, Application, After or Cleanup.</param>
/// <param name="Order">The position inside the phase, starting at 1.</param>
/// <param name="State">What happened, for example <c>Passed</c>, <c>Started</c> or the type name of an exception.</param>
/// <param name="DurationMs">How long it took, in milliseconds.</param>
/// <param name="FileName">The name of the file that ran, without its folder, or null for a wait.</param>
/// <param name="ProcessId">The process, or null.</param>
/// <param name="ExitCode">The exit code, or null while it is not known.</param>
/// <param name="Cause">The fixed code of a known failure, for example <c>CommandTimeout</c>, or null.</param>
public sealed record PhaseEvent(string Phase, int Order, string State, double DurationMs, string? FileName, int? ProcessId, int? ExitCode, string? Cause);

/// <summary>One thing that happened during an attempt.</summary>
/// <param name="Kind">What happened. It decides which of the other properties have a value.</param>
/// <param name="Attempt">The identity of the attempt.</param>
/// <param name="Sequence">The position in the attempt, starting at 1. A gap means that events were dropped.</param>
/// <param name="Utc">When it happened, in UTC.</param>
/// <remarks>
/// <b>Tip:</b> The argument of a command is never here, but the selector and the sentence of a step are. Filter them before you write an
/// event outside the process.
/// </remarks>
public sealed record RunEvent(RunEventKind Kind, AttemptId Attempt, long Sequence, DateTimeOffset Utc)
{
    /// <summary>The step, for the two kinds of step events.</summary>
    public StepEvent? Step { get; init; }
    /// <summary>The time limit of the step that started, or null when it has none of its own.</summary>
    public TimeSpan? Limit { get; init; }
    /// <summary>The position of the step in the recording, in milliseconds, or null without a recording.</summary>
    public double? VideoOffsetMs { get; init; }
    /// <summary>The data of a <see cref="RunEventKind.Lifecycle"/> event.</summary>
    public PhaseEvent? Phase { get; init; }
    /// <summary>The result, for the last event.</summary>
    public RunResult? Result { get; init; }
    /// <summary>How many earlier events the observer did not receive.</summary>
    public int Dropped { get; init; }
}

/// <summary>Follows an attempt while it runs. It only watches: nothing it does changes the attempt or its result.</summary>
/// <remarks>
/// <para>
/// The events of one attempt arrive in order and one at a time, outside the thread of the test. Events of different attempts can arrive
/// together.
/// </para>
/// <para>
/// A slow observer loses events, because the test never waits for it. An exception is ignored and its event counts as dropped. The attempt
/// can return its result before the last events were delivered.
/// </para>
/// </remarks>
/// <example>
/// Write each step when it starts.
/// <code language="csharp">
/// public sealed class Progress : IRunObserver
/// {
///     public void Observe(RunEvent value)
///     {
///         if (value.Kind == RunEventKind.StepStarted) Console.WriteLine($"{value.Step!.Order}. {value.Step.Operation}");
///     }
/// }
/// </code>
/// </example>
public interface IRunObserver
{
    /// <summary>Receives one event.</summary>
    /// <param name="value">What happened.</param>
    void Observe(RunEvent value);
}

/// <summary>
/// Stands between an executor and its observer for one attempt. The executor only adds to a limited queue and goes on. A background task
/// calls the observer. An attempt without an observer has no notifier.
/// </summary>
internal sealed class RunNotifier
{
    /// <summary>The number of events that can wait for a slow observer.</summary>
    internal const int Capacity = 256;

    /// <summary>The attempt that every event names.</summary>
    private readonly AttemptId _attempt;
    /// <summary>The source of time of the executor.</summary>
    private readonly TimeProvider _clock;
    /// <summary>The events that wait.</summary>
    private readonly Channel<RunEvent> _queue = Channel.CreateBounded<RunEvent>(Capacity);
    /// <summary>Keeps the numbers in the order of the queue.</summary>
    private readonly Lock _gate = new();
    /// <summary>The number of the last event.</summary>
    private long _sequence;
    /// <summary>The number of events that the observer did not receive.</summary>
    private int _dropped;

    /// <summary>Prepares the events of one attempt.</summary>
    /// <param name="observer">Receives the events.</param>
    /// <param name="attempt">The identity of the attempt.</param>
    /// <param name="clock">The source of time.</param>
    private RunNotifier(IRunObserver observer, AttemptId attempt, TimeProvider clock)
    {
        (_attempt, _clock) = (attempt, clock);
        Delivery = Task.Run(() => DeliverAsync(observer, _queue.Reader));
    }

    /// <summary>Creates the notifier of one attempt.</summary>
    /// <param name="observer">Receives the events, or null.</param>
    /// <param name="attempt">The identity of the attempt.</param>
    /// <param name="clock">The source of time.</param>
    /// <returns>The notifier, or null without an observer.</returns>
    internal static RunNotifier? For(IRunObserver? observer, AttemptId attempt, TimeProvider clock) =>
        observer is { } receiver ? new RunNotifier(receiver, attempt, clock) : null;

    /// <summary>Ends when the observer received the last event. An executor never waits for it.</summary>
    internal Task Delivery { get; }

    /// <summary>Says that the attempt began.</summary>
    internal void AttemptStarted() => Publish(RunEventKind.AttemptStarted, value => value);

    /// <summary>Says that a step is about to run.</summary>
    /// <param name="step">The step, with a duration of zero.</param>
    /// <param name="limit">Its time limit, or null.</param>
    /// <param name="videoOffsetMs">Its position in the recording, or null.</param>
    internal void StepStarted(StepEvent step, TimeSpan? limit, double? videoOffsetMs = null) =>
        Publish(RunEventKind.StepStarted, value => value with { Step = step, Limit = limit, VideoOffsetMs = videoOffsetMs });

    /// <summary>Says that a step ended.</summary>
    /// <param name="step">The event of the result.</param>
    /// <param name="videoOffsetMs">Its position in the recording, or null.</param>
    internal void StepFinished(StepEvent step, double? videoOffsetMs = null) =>
        Publish(RunEventKind.StepFinished, value => value with { Step = step, VideoOffsetMs = videoOffsetMs });

    /// <summary>Says that something happened around the application.</summary>
    /// <param name="phase">What happened.</param>
    internal void PhaseChanged(PhaseEvent phase) => Publish(RunEventKind.Lifecycle, value => value with { Phase = phase });

    /// <summary>Says that the attempt ended. Later calls do nothing.</summary>
    /// <param name="result">The result of the attempt.</param>
    internal void AttemptFinished(RunResult result)
    {
        Publish(RunEventKind.AttemptFinished, value => value with { Result = result });
        _queue.Writer.TryComplete();
    }

    /// <summary>Gives an event its number and adds it to the queue, or counts it when the queue is full.</summary>
    /// <param name="kind">What happened.</param>
    /// <param name="fill">Adds the data of the kind.</param>
    private void Publish(RunEventKind kind, Func<RunEvent, RunEvent> fill)
    {
        lock (_gate)
        {
            var value = new RunEvent(kind, _attempt, ++_sequence, _clock.GetUtcNow()) { Dropped = Volatile.Read(ref _dropped) };
            if (!_queue.Writer.TryWrite(fill(value))) Interlocked.Increment(ref _dropped);
        }
    }

    /// <summary>Calls the observer for each event until the attempt ends.</summary>
    /// <param name="observer">Receives the events.</param>
    /// <param name="events">The queue.</param>
    /// <returns>A task that ends after the last event.</returns>
    private async Task DeliverAsync(IRunObserver observer, ChannelReader<RunEvent> events)
    {
        // Task.Run started this method, so there is no caller context to leave.
        await foreach (var value in events.ReadAllAsync())
        {
            try { observer.Observe(value); }
            // An observer only watches, so its failure must not reach the test. The count shows that it happened.
            catch (Exception) { Interlocked.Increment(ref _dropped); }
        }
    }
}
