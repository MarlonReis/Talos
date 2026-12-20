namespace TalosStep.Core;

public enum Operation { Fill, Click, Select, SetChecked, Scroll, Display, Missing, Enabled, Value, Screenshot, Fixture }
public enum Outcome { Passed, Failed, TimedOut, Cancelled, InfrastructureError }
public enum Probe { Retry, Complete, DispatchUnknown }
public sealed record Scope(string Selector, bool Dialog);
public sealed record StepOrigin(string Keyword, string Text, string? Source=null, int? Line=null, int? Row=null, int? TemplateLine=null);
public sealed record Command(Operation Operation,string Selector,string? Argument, IReadOnlyList<Scope> Scopes,StepOrigin Origin, Func<CancellationToken,Task>? Fixture=null);
public sealed record StepEvent(int Order, DateTimeOffset Utc, Operation Operation, string Selector, StepOrigin Origin,
    double DurationMs, string State);
public sealed record RunResult(AttemptId Attempt,Outcome Status,IReadOnlyList<StepEvent> Steps,
    string? Manifest, Exception? Error, IReadOnlyList<string> Warnings)
{
    public RunResult EnsureSuccess()
    {
        if (Error != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(Error).Throw();
        if (Status != Outcome.Passed) throw new InvalidOperationException(Status.ToString());
        return this;
    }
}

/// <summary>The one rule that turns the first failure of an attempt into its status. Every executor uses it, so they agree.</summary>
public static class OutcomeMap
{
    public static Outcome From(Exception? error) => error switch
    {
        null => Outcome.Passed,
        TimeoutException => Outcome.TimedOut,
        OperationCanceledException => Outcome.Cancelled,
        InfrastructureException or IOException => Outcome.InfrastructureError,
        _ => Outcome.Failed
    };
}

public interface IUiDriver
{
    ValueTask<Probe> TryAsync(Command command,CancellationToken token);
}

public interface IPlanExecutor
{
    Task<RunResult> ExecuteAsync(AttemptId attempt, IReadOnlyList<Command> commands, CancellationToken token);
}

public sealed class DispatchException() : Exception("DispatchUnknown: input may already have been sent.") { }
public sealed class InfrastructureException(string message,Exception? inner=null) : Exception(message,inner) { }

/// <summary>
/// Runs one command until it completes or its time runs out. A command that may already have sent input is never repeated.
/// A step that finishes exactly at its limit counts as timed out, so the limit is exclusive.
/// </summary>
public sealed class PollingEngine(TimeProvider clock, TimeSpan interval, IWaitStrategy? wait=null)
{
    private readonly IWaitStrategy _wait=wait ?? new FixedWait();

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
