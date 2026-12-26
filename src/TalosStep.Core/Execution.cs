namespace TalosStep.Core;

/// <summary>The kinds of step a plan can hold. The fluent API creates them, and an <see cref="IUiDriver"/> carries them out.</summary>
/// <remarks>
/// The meaning of <see cref="Command.Argument"/> depends on the operation. Actions send input once. Checks only read, so they can be
/// repeated.
/// </remarks>
public enum Operation
{
    /// <summary>Replaces the text of a control. The argument is the new text.</summary>
    Fill,
    /// <summary>Invokes a control such as a button. There is no argument.</summary>
    Click,
    /// <summary>Selects one item inside a control. The argument names the item.</summary>
    Select,
    /// <summary>Puts a check box in one state. The argument is <c>True</c> or <c>False</c>.</summary>
    SetChecked,
    /// <summary>Scrolls a control vertically. The argument is a percentage from 0 to 100.</summary>
    Scroll,
    /// <summary>Waits until a control is on the screen. There is no argument.</summary>
    Display,
    /// <summary>Waits until no matching control is on the screen. There is no argument.</summary>
    Missing,
    /// <summary>Waits until a control accepts input. There is no argument.</summary>
    Enabled,
    /// <summary>Waits until a control holds an exact text. The argument is the expected text.</summary>
    Value,
    /// <summary>Saves a picture of the window. The selector holds the name of the picture.</summary>
    Screenshot,
    /// <summary>Runs a callback of the test instead of touching the screen. The callback is <see cref="Command.Fixture"/>.</summary>
    Fixture,
    /// <summary>Waits for another top-level window of the application and makes it the main window. The selector names the window.</summary>
    Window,
}

/// <summary>How an attempt ended. <see cref="OutcomeMap"/> derives it from the first failure.</summary>
/// <remarks>
/// <b>Tip:</b> Treat <see cref="InfrastructureError"/> apart from <see cref="Failed"/> in reports. It says that the environment broke,
/// not that the application is wrong.
/// </remarks>
public enum Outcome
{
    /// <summary>Every step completed.</summary>
    Passed,
    /// <summary>A step or the application failed. This is the outcome for any failure without a more specific one.</summary>
    Failed,
    /// <summary>The time to open, the time of a step or the time of the attempt ran out.</summary>
    TimedOut,
    /// <summary>The caller cancelled the token.</summary>
    Cancelled,
    /// <summary>The environment failed: the desktop is locked, the evidence could not be written or a file operation failed.</summary>
    InfrastructureError,
}

/// <summary>The answer of a driver to one query. It tells <see cref="PollingEngine"/> whether to ask again.</summary>
/// <remarks>
/// <para>How each answer moves a step:</para>
/// <code language="text">
/// TryAsync --> Retry           --> pause --> TryAsync
///          --> Complete        --> next step
///          --> DispatchUnknown --> DispatchException (never repeated)
/// </code>
/// </remarks>
public enum Probe
{
    /// <summary>The condition is not true yet and nothing was sent. It is safe to ask again.</summary>
    Retry,
    /// <summary>The step is done.</summary>
    Complete,
    /// <summary>Input may already have been sent and its effect is unknown. The step stops and is never repeated.</summary>
    DispatchUnknown,
}

/// <summary>A panel or dialog that must contain the control of a command.</summary>
/// <param name="Selector">The name of the panel or dialog, or its automation ID when it starts with <c>#</c>.</param>
/// <param name="Dialog">True for a dialog window owned by the main window. False for a panel inside the current window.</param>
public sealed record Scope(string Selector, bool Dialog);

/// <summary>Where a step came from, so a report can point back at the test or at the feature file.</summary>
/// <param name="Keyword">The phase or keyword, for example <c>Given</c> or <c>Direct</c>.</param>
/// <param name="Text">The sentence of the step. Evidence files never contain it, because it may hold a secret.</param>
/// <param name="Source">The feature file, or null for a test written in code. Evidence keeps the file name only.</param>
/// <param name="Line">The line of the scenario step, starting at 1, or null.</param>
/// <param name="Row">The line of the examples row that produced the case, or null.</param>
/// <param name="TemplateLine">The line of the scenario or outline that holds the step, or null.</param>
/// <example>
/// Describe a step that was read from a feature file.
/// <code language="csharp">
/// var origin = new StepOrigin("When", "I validate the file", "XmlValidation.feature", Line: 12);
/// </code>
/// </example>
public sealed record StepOrigin(string Keyword, string Text, string? Source=null, int? Line=null, int? Row=null, int? TemplateLine=null);

/// <summary>One step of a plan. It is only data: nothing happens until an <see cref="IPlanExecutor"/> receives it.</summary>
/// <param name="Operation">What to do.</param>
/// <param name="Selector">The control. Text that starts with <c>#</c> is an automation ID. Any other text is the exact accessible name.</param>
/// <param name="Argument">The value of the operation, or null. See <see cref="TalosStep.Core.Operation"/> for the meaning in each case.</param>
/// <param name="Scopes">The panels and dialogs that contain the control, from the outside in. Empty means the main window.</param>
/// <param name="Origin">Where the step came from.</param>
/// <param name="Fixture">The callback of an <see cref="Operation.Fixture"/> step. It is null for every other operation.</param>
/// <remarks>
/// <b>Tip:</b> Tests normally use the fluent API of the <c>TalosStep</c> package. Create commands by hand only to test a driver or an
/// executor.
/// </remarks>
public sealed record Command(Operation Operation,string Selector,string? Argument, IReadOnlyList<Scope> Scopes,StepOrigin Origin, Func<CancellationToken,Task>? Fixture=null);

/// <summary>What happened to one step. The events of an attempt are kept in the order the steps ran.</summary>
/// <param name="Order">The position of the step, starting at 1.</param>
/// <param name="Utc">When the step started, in UTC.</param>
/// <param name="Operation">What the step did.</param>
/// <param name="Selector">The control of the step. The Windows executor replaces a selector that may be sensitive with <c>[redacted]</c>.</param>
/// <param name="Origin">Where the step came from.</param>
/// <param name="DurationMs">How long the step took, in milliseconds, with its retries.</param>
/// <param name="State"><c>Passed</c>, or the type name of the exception that ended the step.</param>
public sealed record StepEvent(int Order, DateTimeOffset Utc, Operation Operation, string Selector, StepOrigin Origin,
    double DurationMs, string State);

/// <summary>The result of one attempt: its status, its steps, its evidence and its first failure.</summary>
/// <param name="Attempt">The identity of the attempt.</param>
/// <param name="Status">How the attempt ended.</param>
/// <param name="Steps">The steps that ran, in order. Steps after a failure are not listed.</param>
/// <param name="Manifest">The full path of <c>manifest.json</c>, or null when no evidence was written.</param>
/// <param name="Error">The first failure, or null when the attempt passed.</param>
/// <param name="Warnings">Later problems, for example a failure while closing the application. They never replace <paramref name="Error"/>.</param>
/// <remarks><b>Tip:</b> Write <see cref="Manifest"/> to the test output. It is the shortest way from a red test to its evidence.</remarks>
/// <example>
/// Inspect a result instead of letting it throw.
/// <code language="csharp">
/// static void Report(RunResult result)
/// {
///     Console.WriteLine($"{result.Attempt}: {result.Status}");
///     foreach (var step in result.Steps)
///         Console.WriteLine($"  {step.Order}. {step.Operation} {step.Selector} {step.State} ({step.DurationMs:F0} ms)");
///     if (result.Manifest != null) Console.WriteLine($"Evidence: {result.Manifest}");
/// }
/// </code>
/// </example>
public sealed record RunResult(AttemptId Attempt,Outcome Status,IReadOnlyList<StepEvent> Steps,
    string? Manifest, Exception? Error, IReadOnlyList<string> Warnings)
{
    /// <summary>Throws when the attempt did not pass. The original exception is thrown with its original stack trace.</summary>
    /// <returns>This result, when the attempt passed.</returns>
    /// <exception cref="InvalidOperationException">
    /// The attempt did not pass and has no exception. The message is the status. When <see cref="Error"/> is set, that exception is
    /// thrown instead.
    /// </exception>
    /// <example>
    /// Log the result first and fail the test afterwards.
    /// <code language="csharp">
    /// static void LogAndCheck(RunResult result)
    /// {
    ///     Console.WriteLine(result.Status);
    ///     result.EnsureSuccess();
    /// }
    /// </code>
    /// </example>
    public RunResult EnsureSuccess()
    {
        if (Error != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(Error).Throw();
        if (Status != Outcome.Passed) throw new InvalidOperationException(Status.ToString());
        return this;
    }
}

/// <summary>The one rule that turns the first failure of an attempt into its status. Every executor uses it, so they agree.</summary>
/// <remarks><b>Tip:</b> Use it in your own <see cref="IPlanExecutor"/> so that its results can be compared with the built-in ones.</remarks>
public static class OutcomeMap
{
    /// <summary>Returns the status that belongs to a failure.</summary>
    /// <param name="error">The first failure of the attempt, or null when nothing failed.</param>
    /// <returns>
    /// <see cref="Outcome.Passed"/> for null, <see cref="Outcome.TimedOut"/> for <see cref="TimeoutException"/>, <see
    /// cref="Outcome.Cancelled"/> for <see cref="OperationCanceledException"/>, <see cref="Outcome.InfrastructureError"/> for <see
    /// cref="InfrastructureException"/> and <see cref="IOException"/>, and <see cref="Outcome.Failed"/> for anything else.
    /// </returns>
    /// <example>
    /// Map a time limit to a status.
    /// <code language="csharp">
    /// Outcome status = OutcomeMap.From(new TimeoutException());   // Outcome.TimedOut
    /// </code>
    /// </example>
    public static Outcome From(Exception? error) => error switch
    {
        null => Outcome.Passed,
        TimeoutException => Outcome.TimedOut,
        OperationCanceledException => Outcome.Cancelled,
        InfrastructureException or IOException => Outcome.InfrastructureError,
        _ => Outcome.Failed
    };
}

/// <summary>Carries out one query or action on the application under test. <see cref="PollingEngine"/> decides when to ask again.</summary>
/// <remarks><b>Tip:</b> Do not wait or loop inside a driver. Look once and answer. The engine owns the time.</remarks>
public interface IUiDriver
{
    /// <summary>Tries a command once.</summary>
    /// <param name="command">The step to try.</param>
    /// <param name="token">Cancelled when the step or the attempt runs out of time, or when the caller cancels.</param>
    /// <returns>
    /// <see cref="Probe.Retry"/> only when nothing was sent, <see cref="Probe.Complete"/> when the step is done, or <see
    /// cref="Probe.DispatchUnknown"/> when input may have been sent and its effect is unknown.
    /// </returns>
    ValueTask<Probe> TryAsync(Command command,CancellationToken token);
}

/// <summary>
/// Runs a whole plan and reports one result. <see cref="PlanRunner"/> is the portable executor and the <c>TalosStep.Windows</c> package
/// has the one for the desktop.
/// </summary>
public interface IPlanExecutor
{
    /// <summary>Runs the commands in order and stops at the first failure.</summary>
    /// <param name="attempt">The identity of the attempt.</param>
    /// <param name="commands">The steps, in order.</param>
    /// <param name="token">Cancels the attempt.</param>
    /// <returns>The result of the attempt. Failures of the steps are reported in <see cref="RunResult.Error"/> and are not thrown.</returns>
    Task<RunResult> ExecuteAsync(AttemptId attempt, IReadOnlyList<Command> commands, CancellationToken token);
}

/// <summary>Input may already have been sent when a step failed, so its effect is unknown. The framework never sends it again.</summary>
/// <remarks>
/// <b>Tip:</b> Do not catch it to repeat the action. Check the effect with a step that only reads, such as <c>ShouldDisplay</c>, in a
/// new plan.
/// </remarks>
public sealed class DispatchException() : Exception("DispatchUnknown: input may already have been sent.") { }

/// <summary>The environment of the test failed, not the application. The outcome is <see cref="Outcome.InfrastructureError"/>.</summary>
/// <param name="message">A fixed English message that holds no value from the application.</param>
/// <param name="inner">The original failure, or null.</param>
/// <remarks>Common causes are a locked desktop, missing evidence support and a UI Automation provider that does not answer.</remarks>
public sealed class InfrastructureException(string message,Exception? inner=null) : Exception(message,inner) { }

/// <summary>
/// Runs one command until it completes or its time runs out. A command that may already have sent input is never repeated.
/// A step that finishes exactly at its limit counts as timed out, so the limit is exclusive.
/// </summary>
/// <param name="clock">The source of time. Tests can pass a clock they move by hand.</param>
/// <param name="interval">The pause between two queries. It must be above zero and at most <see cref="RunLimits.LongestPoll"/>.</param>
/// <param name="wait">Chooses each pause. Null means <see cref="FixedWait"/>.</param>
/// <remarks>
/// <para>One step:</para>
/// <code language="text">
/// start --> TryAsync --> Complete --> done
///              ^    \--> DispatchUnknown --> DispatchException
///              |     \-> Retry
///              +-- pause &lt;--+        time is up at any point --> TimeoutException
/// </code>
/// </remarks>
public sealed class PollingEngine(TimeProvider clock, TimeSpan interval, IWaitStrategy? wait=null)
{
    /// <summary>Chooses the pause after each query.</summary>
    private readonly IWaitStrategy _wait=wait ?? new FixedWait();

    /// <summary>Asks the driver until the command completes, fails or runs out of time.</summary>
    /// <param name="driver">Receives the command at every query.</param>
    /// <param name="command">The step to run.</param>
    /// <param name="timeout">The time for the step with all its retries. It must be above zero.</param>
    /// <param name="token">Cancels the step from outside.</param>
    /// <returns>A task that ends when the command is complete.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="timeout"/> is not above zero, or the interval of this engine is out of range.
    /// </exception>
    /// <exception cref="TimeoutException">The time ran out before the command completed.</exception>
    /// <exception cref="DispatchException">The driver answered <see cref="Probe.DispatchUnknown"/>.</exception>
    /// <exception cref="InvalidOperationException">The wait strategy returned a pause that is not allowed.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="token"/> was cancelled.</exception>
    public async Task ExecuteAsync(IUiDriver driver, Command command, TimeSpan timeout,CancellationToken token)
    {
        if (!RunLimits.IsPoll(interval) || timeout<=TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(timeout));
        long start=clock.GetTimestamp();
        int checks=0;
        using var timer = new CancellationTokenSource(timeout,clock);
        using var scope = CancellationTokenSource.CreateLinkedTokenSource(token,timer.Token);
        try
        {
            while (true)
            {
                scope.Token.ThrowIfCancellationRequested();
                var response=await driver.TryAsync(command,scope.Token).ConfigureAwait(false);
                checks++;
                if (response==Probe.DispatchUnknown) throw new DispatchException();
                token.ThrowIfCancellationRequested();
                var left=timeout-clock.GetElapsedTime(start);
                if (left<=TimeSpan.Zero || timer.IsCancellationRequested) throw new TimeoutException("Step deadline exceeded.");
                if (response==Probe.Complete) return;
                var pause=_wait.Next(checks,interval);
                if (pause<=TimeSpan.Zero || pause>interval) throw new InvalidOperationException("The wait strategy returned a pause outside the allowed range.");
                // Every wait is cut to the time that is left, so a wait never reaches past the limit.
                await Task.Delay(RunLimits.Shorter(left,pause),clock,scope.Token).ConfigureAwait(false);
            }
        }
        catch(OperationCanceledException ex) when (!token.IsCancellationRequested && timer.IsCancellationRequested)
        {
            throw new TimeoutException("Step deadline exceeded.",ex);
        }
    }
}
