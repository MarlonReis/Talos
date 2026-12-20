using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Core;

namespace TalosStep.Tests;

/// <summary>
/// The portable runner against an in-memory application and an exact clock. These checks need no desktop. They cover a delayed result,
/// every status, the limits, cancellation and the order of failures.
/// </summary>
[TestClass]
public sealed class PlanRunnerTests
{
    private static readonly AttemptId Attempt = new("run-1", "XML-001", 1);
    private static readonly Command Fill = new(Operation.Fill, "#XmlPath", "a.xml", [], new("Given", "I have a valid XML document"));
    private static readonly Command Click = new(Operation.Click, "#Validate", null, [], new("When", "I validate the file"));
    private static readonly Command Display = new(Operation.Display, "Accepted", null, [], new("Then", "the document is accepted"));
    private static readonly RunLimits Limits = new() { Poll = TimeSpan.FromMilliseconds(100) };

    private static PlanRunner Runner(InMemorySessions sessions, TimeProvider clock, RunLimits? limits = null, IWaitStrategy? wait = null) =>
        new(sessions, limits ?? Limits, clock, wait);

    [TestMethod]
    public async Task ExecuteAsync_AResultThatAppearsAfterThreeChecks_SendsTheClickOnceAndObservesTheResult()
    {
        var clock = new ManualClock();
        var session = InMemorySession.Delayed(Operation.Display, 2);
        var sessions = new InMemorySessions(session);
        var task = Runner(sessions, clock).ExecuteAsync(Attempt, [Fill, Click, Display], CancellationToken.None).Finishes();
        clock.Advance(TimeSpan.FromSeconds(1));
        var result = await task;
        Assert.AreEqual(Outcome.Passed, result.Status);
        Assert.IsNull(result.Error);
        Assert.AreEqual(1, session.Calls(Operation.Click));
        Assert.AreEqual(3, session.Calls(Operation.Display));
        CollectionAssert.AreEqual(new[] { 1, 2, 3 }, result.Steps.Select(s => s.Order).ToArray());
        Assert.IsTrue(result.Steps.All(s => s.State == "Passed"));
        Assert.AreEqual(200, result.Steps[2].DurationMs);
        Assert.IsTrue(result.Steps[2].DurationMs < Limits.Step.TotalMilliseconds);
        Assert.AreEqual(1, session.Disposals);
        Assert.AreEqual(1, sessions.Opened);
        Assert.AreEqual(0, result.Warnings.Count);
        Assert.AreEqual(Attempt, result.Attempt);
    }

    [TestMethod]
    public async Task ExecuteAsync_Events_CarryTheOperationSelectorOriginAndTheStartTimeOfEachStep()
    {
        var clock = new ManualClock();
        var first = new Command(Operation.Display, "First", null, [], new("Then", "first"));
        var session = new InMemorySession((command, number, _) => command.Selector == "First" && number <= 2 ? Probe.Retry : Probe.Complete);
        var task = Runner(new InMemorySessions(session), clock).ExecuteAsync(Attempt, [first, Click], CancellationToken.None).Finishes();
        clock.Advance(TimeSpan.FromSeconds(1));
        var result = await task;
        Assert.AreEqual(DateTimeOffset.UnixEpoch, result.Steps[0].Utc);
        Assert.AreEqual(DateTimeOffset.UnixEpoch.AddMilliseconds(200), result.Steps[1].Utc);
        Assert.AreEqual((Operation.Display, "First", first.Origin), (result.Steps[0].Operation, result.Steps[0].Selector, result.Steps[0].Origin));
        Assert.AreEqual((Operation.Click, "#Validate", Click.Origin), (result.Steps[1].Operation, result.Steps[1].Selector, result.Steps[1].Origin));
        Assert.AreEqual(200, result.Steps[0].DurationMs);
        Assert.AreEqual(0, result.Steps[1].DurationMs);
    }

    [TestMethod]
    public async Task ExecuteAsync_ACommandThatMayHaveSentInput_IsNeverRepeatedAndStopsThePlan()
    {
        var session = new InMemorySession((command, _, _) => command.Operation == Operation.Click ? Probe.DispatchUnknown : Probe.Complete);
        var clock = new ManualClock();
        var task = Runner(new InMemorySessions(session), clock).ExecuteAsync(Attempt, [Click, Display], CancellationToken.None).Finishes();
        clock.Advance(TimeSpan.FromSeconds(11));
        var result = await task;
        Assert.AreEqual(Outcome.Failed, result.Status);
        Assert.IsInstanceOfType<DispatchException>(result.Error);
        Assert.AreEqual(1, session.Calls(Operation.Click));
        Assert.AreEqual(0, session.Calls(Operation.Display));
        Assert.AreEqual(1, result.Steps.Count);
        Assert.AreEqual("DispatchException", result.Steps[0].State);
        Assert.AreEqual(1, session.Disposals);
    }

    [TestMethod]
    public async Task ExecuteAsync_AStepThatNeverCompletes_TimesOutAtTheStepLimitAndLaterStepsDoNotRun()
    {
        var clock = new ManualClock();
        var session = new InMemorySession((command, _, _) => command.Operation == Operation.Display ? Probe.Retry : Probe.Complete);
        var limits = Limits with { Step = TimeSpan.FromMilliseconds(250) };
        var task = Runner(new InMemorySessions(session), clock, limits).ExecuteAsync(Attempt, [Display, Click], CancellationToken.None).Finishes();
        clock.Advance(TimeSpan.FromMilliseconds(250));
        var result = await task;
        Assert.AreEqual(Outcome.TimedOut, result.Status);
        Assert.IsInstanceOfType<TimeoutException>(result.Error);
        Assert.AreEqual("TimeoutException", result.Steps.Single().State);
        Assert.AreEqual(250, result.Steps[0].DurationMs);
        Assert.AreEqual(0, session.Calls(Operation.Click));
    }

    [TestMethod]
    public async Task ExecuteAsync_AStepNearTheEndOfTheAttempt_GetsOnlyTheTimeThatIsLeft()
    {
        var clock = new ManualClock();
        var session = new InMemorySession((command, number, _) => command.Selector == "First" && number > 2 ? Probe.Complete : Probe.Retry);
        var first = new Command(Operation.Display, "First", null, [], new("Then", "first"));
        var second = new Command(Operation.Display, "Second", null, [], new("Then", "second"));
        var limits = Limits with { Attempt = TimeSpan.FromMilliseconds(500) };
        var task = Runner(new InMemorySessions(session), clock, limits).ExecuteAsync(Attempt, [first, second], CancellationToken.None).Finishes();
        clock.Advance(TimeSpan.FromMilliseconds(500));
        var result = await task;
        Assert.AreEqual(Outcome.TimedOut, result.Status);
        Assert.AreEqual("Attempt deadline exceeded.", result.Error!.Message);
        Assert.AreEqual(300, result.Steps[1].DurationMs);
        Assert.IsTrue(clock.GetTimestamp() >= TimeSpan.FromMilliseconds(500).Ticks);
    }

    [TestMethod]
    public async Task ExecuteAsync_ACheckThatWouldCompleteExactlyAtTheAttemptLimit_TimesOut()
    {
        var clock = new ManualClock();
        var limits = Limits with { Attempt = TimeSpan.FromMilliseconds(300) };
        var task = Runner(new InMemorySessions(InMemorySession.Delayed(Operation.Display, 3)), clock, limits).ExecuteAsync(Attempt, [Display], CancellationToken.None).Finishes();
        clock.Advance(TimeSpan.FromMilliseconds(300));
        Assert.AreEqual(Outcome.TimedOut, (await task).Status);
    }

    [TestMethod]
    public async Task ExecuteAsync_ACheckThatCompletesOneMillisecondBeforeTheAttemptLimit_Passes()
    {
        var clock = new ManualClock();
        var limits = Limits with { Attempt = TimeSpan.FromMilliseconds(301) };
        var task = Runner(new InMemorySessions(InMemorySession.Delayed(Operation.Display, 3)), clock, limits).ExecuteAsync(Attempt, [Display], CancellationToken.None).Finishes();
        clock.Advance(TimeSpan.FromMilliseconds(301));
        Assert.AreEqual(Outcome.Passed, (await task).Status);
    }

    [TestMethod]
    public async Task ExecuteAsync_TheAttemptLimitPassingBetweenSteps_TimesOutAndTheNextStepDoesNotRun()
    {
        var clock = new ManualClock();
        var session = InMemorySession.Immediate();
        var slow = new Command(Operation.Fixture, "fixture", null, [], new("Given", "a slow setup"), _ =>
        {
            clock.Advance(TimeSpan.FromSeconds(2));
            return Task.CompletedTask;
        });
        var limits = Limits with { Attempt = TimeSpan.FromSeconds(1) };
        var result = await Runner(new InMemorySessions(session), clock, limits).ExecuteAsync(Attempt, [slow, Click], CancellationToken.None).Finishes();
        Assert.AreEqual(Outcome.TimedOut, result.Status);
        Assert.IsInstanceOfType<TimeoutException>(result.Error);
        Assert.IsInstanceOfType<OperationCanceledException>(result.Error!.InnerException);
        Assert.AreEqual(0, session.Calls(Operation.Click));
        Assert.AreEqual(1, result.Steps.Count);
    }

    [TestMethod]
    public async Task ExecuteAsync_AClockPastTheAttemptLimitBeforeItsTimerIsNoticed_TimesOutWithoutSendingTheNextStep()
    {
        var clock = new SilentClock();
        var session = InMemorySession.Immediate();
        var limits = Limits with { Attempt = TimeSpan.FromSeconds(1) };
        var late = new Command(Operation.Fixture, "fixture", null, [], new("Given", "setup"), _ =>
        {
            clock.Set(TimeSpan.FromSeconds(1));
            return Task.CompletedTask;
        });
        var result = await Runner(new InMemorySessions(session), clock, limits).ExecuteAsync(Attempt, [late, Click], CancellationToken.None).Finishes();
        Assert.AreEqual(Outcome.TimedOut, result.Status);
        Assert.AreEqual("Attempt deadline exceeded.", result.Error!.Message);
        Assert.AreEqual(0, session.Calls(Operation.Click));
        Assert.AreEqual(1, result.Steps.Count);
    }

    [TestMethod]
    public async Task ExecuteAsync_AClockOneTickBeforeTheAttemptLimit_StillRunsTheNextStep()
    {
        var clock = new SilentClock();
        var session = InMemorySession.Immediate();
        var limits = Limits with { Attempt = TimeSpan.FromSeconds(1) };
        var late = new Command(Operation.Fixture, "fixture", null, [], new("Given", "setup"), _ =>
        {
            clock.Set(TimeSpan.FromSeconds(1) - TimeSpan.FromTicks(1));
            return Task.CompletedTask;
        });
        var result = await Runner(new InMemorySessions(session), clock, limits).ExecuteAsync(Attempt, [late, Click], CancellationToken.None).Finishes();
        Assert.AreEqual(Outcome.Passed, result.Status);
        Assert.AreEqual(1, session.Calls(Operation.Click));
    }

    [TestMethod]
    public async Task ExecuteAsync_AStepThatEndsExactlyWhenTheAttemptEnds_TimesOutEvenThoughTheStepLimitIsLonger()
    {
        // The clock moves but no timer fires, so only the time that was given to the step can stop it.
        var clock = new SilentClock();
        var session = new InMemorySession((_, _, _) =>
        {
            clock.Set(TimeSpan.FromSeconds(1));
            return Probe.Complete;
        });
        var limits = Limits with { Attempt = TimeSpan.FromSeconds(1), Step = TimeSpan.FromSeconds(10) };
        var early = new Command(Operation.Fixture, "fixture", null, [], new("Given", "setup"), _ =>
        {
            clock.Set(TimeSpan.FromMilliseconds(400));
            return Task.CompletedTask;
        });
        var result = await Runner(new InMemorySessions(session), clock, limits).ExecuteAsync(Attempt, [early, Display], CancellationToken.None).Finishes();
        Assert.AreEqual(Outcome.TimedOut, result.Status);
        Assert.AreEqual("Step deadline exceeded.", result.Error!.Message);
        Assert.AreEqual(600, result.Steps[1].DurationMs);
    }

    [TestMethod]
    public async Task ExecuteAsync_CancellationAndTheOpenLimitAtTheSameMoment_IsReportedAsCancellation()
    {
        var clock = new ManualClock();
        using var cancel = new CancellationTokenSource();
        var sessions = new InMemorySessions(InMemorySession.Immediate(), (_, token) =>
        {
            cancel.Cancel();
            clock.Advance(TimeSpan.FromSeconds(2));
            token.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        });
        var limits = Limits with { Open = TimeSpan.FromSeconds(1) };
        var result = await Runner(sessions, clock, limits).ExecuteAsync(Attempt, [Click], cancel.Token).Finishes();
        Assert.AreEqual(Outcome.Cancelled, result.Status);
        Assert.IsInstanceOfType<OperationCanceledException>(result.Error);
    }

    [TestMethod]
    public async Task ExecuteAsync_ACancelledTokenBeforeTheStart_OpensNothingAndSendsNothing()
    {
        var session = InMemorySession.Immediate();
        var sessions = new InMemorySessions(session);
        var result = await Runner(sessions, new ManualClock()).ExecuteAsync(Attempt, [Click], new CancellationToken(true)).Finishes();
        Assert.AreEqual(Outcome.Cancelled, result.Status);
        Assert.AreEqual(0, sessions.Opened);
        Assert.AreEqual(0, session.Seen.Count);
        Assert.AreEqual(0, result.Steps.Count);
        Assert.AreEqual(0, session.Disposals);
    }

    [TestMethod]
    public async Task ExecuteAsync_CancellationDuringAStep_IsReportedAsCancelledAndPropagatesAsCancellation()
    {
        using var cancel = new CancellationTokenSource();
        var session = new InMemorySession((command, _, _) =>
        {
            if (command.Operation == Operation.Display) cancel.Cancel();
            return command.Operation == Operation.Display ? Probe.Retry : Probe.Complete;
        });
        var result = await Runner(new InMemorySessions(session), new ManualClock()).ExecuteAsync(Attempt, [Click, Display, Click], cancel.Token).Finishes();
        Assert.AreEqual(Outcome.Cancelled, result.Status);
        Assert.AreEqual(1, session.Calls(Operation.Click));
        Assert.AreEqual(1, session.Calls(Operation.Display));
        Assert.AreEqual("OperationCanceledException", result.Steps[1].State);
        Assert.AreEqual(1, session.Disposals);
        Assert.ThrowsExactly<OperationCanceledException>(() => result.EnsureSuccess());
    }

    [TestMethod]
    public async Task ExecuteAsync_CancellationBetweenSteps_StopsBeforeTheNextStep()
    {
        using var cancel = new CancellationTokenSource();
        var session = InMemorySession.Immediate();
        var stop = new Command(Operation.Fixture, "fixture", null, [], new("Given", "setup"), _ =>
        {
            cancel.Cancel();
            return Task.CompletedTask;
        });
        var result = await Runner(new InMemorySessions(session), new ManualClock()).ExecuteAsync(Attempt, [stop, Click], cancel.Token).Finishes();
        Assert.AreEqual(Outcome.Cancelled, result.Status);
        Assert.AreEqual(0, session.Calls(Operation.Click));
        Assert.AreEqual(1, session.Disposals);
    }

    [TestMethod]
    public async Task ExecuteAsync_CancellationWhileOpening_IsCancelledAndThereIsNothingToRelease()
    {
        using var cancel = new CancellationTokenSource();
        var session = InMemorySession.Immediate();
        var sessions = new InMemorySessions(session, (_, token) =>
        {
            cancel.Cancel();
            token.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        });
        var result = await Runner(sessions, new ManualClock()).ExecuteAsync(Attempt, [Click], cancel.Token).Finishes();
        Assert.AreEqual(Outcome.Cancelled, result.Status);
        Assert.AreEqual(0, sessions.Opened);
        Assert.AreEqual(0, session.Disposals);
        Assert.AreEqual(0, session.Seen.Count);
    }

    [TestMethod]
    public async Task ExecuteAsync_AnApplicationThatDoesNotOpenInTime_TimesOutWithoutSendingAnything()
    {
        var clock = new ManualClock();
        var session = InMemorySession.Immediate();
        var sessions = new InMemorySessions(session, (_, token) => Task.Delay(Timeout.InfiniteTimeSpan, token));
        var limits = Limits with { Open = TimeSpan.FromSeconds(1) };
        var task = Runner(sessions, clock, limits).ExecuteAsync(Attempt, [Click], CancellationToken.None).Finishes();
        clock.Advance(TimeSpan.FromSeconds(1));
        var result = await task;
        Assert.AreEqual(Outcome.TimedOut, result.Status);
        Assert.AreEqual("Open deadline exceeded.", result.Error!.Message);
        Assert.AreEqual(0, session.Seen.Count);
        Assert.AreEqual(0, session.Disposals);
    }

    [TestMethod]
    public async Task ExecuteAsync_AnApplicationThatCannotBeOpened_IsAnInfrastructureError()
    {
        var sessions = new InMemorySessions(InMemorySession.Immediate(), (_, _) => throw new InfrastructureException("The window did not appear."));
        var result = await Runner(sessions, new ManualClock()).ExecuteAsync(Attempt, [Click], CancellationToken.None).Finishes();
        Assert.AreEqual(Outcome.InfrastructureError, result.Status);
        Assert.AreEqual("The window did not appear.", result.Error!.Message);
    }

    [TestMethod]
    public async Task ExecuteAsync_AFailureThenAFailureWhileReleasing_KeepsTheFirstCauseAndReportsTheOtherAsAWarning()
    {
        var session = new InMemorySession((command, _, _) => command.Operation == Operation.Click ? throw new InvalidOperationException("first") : Probe.Complete)
        {
            DisposeFailure = new IOException("second")
        };
        var sessions = new InMemorySessions(session);
        var result = await Runner(sessions, new ManualClock()).ExecuteAsync(Attempt, [Click, Display], CancellationToken.None).Finishes();
        Assert.AreEqual(Outcome.Failed, result.Status);
        Assert.AreEqual("first", result.Error!.Message);
        CollectionAssert.AreEqual(new[] { "IOException" }, result.Warnings.ToArray());
        Assert.AreEqual(1, session.Calls(Operation.Click));
        Assert.AreEqual(1, sessions.Opened);
        Assert.AreEqual(1, session.Disposals);
        Assert.AreEqual("InvalidOperationException", result.Steps.Single().State);
    }

    [TestMethod]
    public async Task ExecuteAsync_AFailureOnlyWhileReleasing_BecomesTheCause()
    {
        var session = new InMemorySession((_, _, _) => Probe.Complete) { DisposeFailure = new IOException("release failed") };
        var result = await Runner(new InMemorySessions(session), new ManualClock()).ExecuteAsync(Attempt, [Click], CancellationToken.None).Finishes();
        Assert.AreEqual(Outcome.InfrastructureError, result.Status);
        Assert.AreEqual("release failed", result.Error!.Message);
        Assert.AreEqual("Passed", result.Steps.Single().State);
        Assert.AreEqual(0, result.Warnings.Count);
    }

    [TestMethod]
    public async Task ExecuteAsync_AFailingPlan_IsRunOnceWithTheSameAttemptAndNeverRetried()
    {
        var session = new InMemorySession((_, _, _) => Probe.DispatchUnknown);
        var sessions = new InMemorySessions(session);
        var clock = new ManualClock();
        var task = Runner(sessions, clock).ExecuteAsync(Attempt, [Click], CancellationToken.None).Finishes();
        clock.Advance(TimeSpan.FromSeconds(11));
        var result = await task;
        Assert.AreEqual(Outcome.Failed, result.Status);
        Assert.AreEqual(1, sessions.Opened);
        CollectionAssert.AreEqual(new[] { Attempt }, sessions.Attempts);
        Assert.AreEqual(1, session.Calls(Operation.Click));
    }

    [TestMethod]
    public async Task ExecuteAsync_AFixtureStep_RunsWithoutQueryingTheApplicationAndIsRecorded()
    {
        int ran = 0;
        var session = InMemorySession.Immediate();
        var fixture = new Command(Operation.Fixture, "fixture", null, [], new("Given", "a prepared file"), _ =>
        {
            ran++;
            return Task.CompletedTask;
        });
        var result = await Runner(new InMemorySessions(session), new ManualClock()).ExecuteAsync(Attempt, [fixture], CancellationToken.None).Finishes();
        Assert.AreEqual(Outcome.Passed, result.Status);
        Assert.AreEqual(1, ran);
        Assert.AreEqual(0, session.Seen.Count);
        Assert.AreEqual(Operation.Fixture, result.Steps.Single().Operation);
    }

    [TestMethod]
    public async Task ExecuteAsync_ACustomWaitStrategy_ChoosesThePauseBetweenQueries()
    {
        var clock = new ManualClock();
        var session = InMemorySession.Delayed(Operation.Display, 1);
        var task = Runner(new InMemorySessions(session), clock, wait: new Quick()).ExecuteAsync(Attempt, [Display], CancellationToken.None).Finishes();
        clock.Advance(TimeSpan.FromSeconds(1));
        await task;
        CollectionAssert.Contains(clock.DueTimes, TimeSpan.FromMilliseconds(10));
        CollectionAssert.DoesNotContain(clock.DueTimes, Limits.Poll);
    }

    [TestMethod]
    public async Task ExecuteAsync_TheSameRunnerForTwoAttempts_KeepsTheResultsIndependent()
    {
        var failing = new InMemorySession((_, _, _) => Probe.DispatchUnknown);
        var passing = InMemorySession.Immediate();
        var clock = new ManualClock();
        var firstTask = Runner(new InMemorySessions(failing), clock).ExecuteAsync(Attempt, [Click], CancellationToken.None).Finishes();
        clock.Advance(TimeSpan.FromSeconds(11));
        var first = await firstTask;
        var second = await Runner(new InMemorySessions(passing), clock).ExecuteAsync(new AttemptId("run-1", "XML-001", 2), [Click, Display], CancellationToken.None).Finishes();
        Assert.AreEqual(Outcome.Failed, first.Status);
        Assert.AreEqual(Outcome.Passed, second.Status);
        Assert.AreEqual(1, first.Steps.Count);
        Assert.AreEqual(2, second.Steps.Count);
        Assert.AreEqual(2, second.Attempt.Number);
    }

    [TestMethod]
    public void Constructor_WithAMissingPartOrAnInvalidLimit_IsRefused()
    {
        var sessions = new InMemorySessions(InMemorySession.Immediate());
        Assert.ThrowsExactly<ArgumentNullException>(() => new PlanRunner(null!, Limits, TimeProvider.System));
        Assert.ThrowsExactly<ArgumentNullException>(() => new PlanRunner(sessions, null!, TimeProvider.System));
        Assert.ThrowsExactly<ArgumentNullException>(() => new PlanRunner(sessions, Limits, null!));
        var failure = Assert.ThrowsExactly<ArgumentException>(() =>
            new PlanRunner(sessions, new RunLimits { Step = TimeSpan.Zero, Poll = TimeSpan.FromSeconds(1) }, TimeProvider.System));
        Assert.AreEqual("Invalid limits: step, poll", failure.Message);
        var single = Assert.ThrowsExactly<ArgumentException>(() => new PlanRunner(sessions, Limits with { Open = TimeSpan.Zero }, TimeProvider.System));
        Assert.AreEqual("Invalid limits: open", single.Message);
    }

    [TestMethod]
    public void Constructor_WithValidLimits_IsAccepted()
    {
        Assert.IsNotNull(Expect.Succeeds(() => new PlanRunner(new InMemorySessions(InMemorySession.Immediate()), Limits, TimeProvider.System)));
    }

    [TestMethod]
    public void EnsureSuccess_ForEachStatus_ThrowsTheFirstCauseOrReturnsThePassedResult()
    {
        var passed = new RunResult(Attempt, Outcome.Passed, [], null, null, []);
        Assert.AreSame(passed, passed.EnsureSuccess());
        var cause = new FormatException("kept");
        Assert.AreSame(cause, Assert.ThrowsExactly<FormatException>(() => new RunResult(Attempt, Outcome.Failed, [], null, cause, []).EnsureSuccess()));
        var bare = Assert.ThrowsExactly<InvalidOperationException>(() => new RunResult(Attempt, Outcome.TimedOut, [], null, null, []).EnsureSuccess());
        Assert.AreEqual("TimedOut", bare.Message);
    }

    private sealed class Quick : IWaitStrategy
    {
        public TimeSpan Next(int check, TimeSpan interval) => TimeSpan.FromMilliseconds(10);
    }
}
