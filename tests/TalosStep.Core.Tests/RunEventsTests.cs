using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Core;
using TalosStep.Lifecycle;

namespace TalosStep.Tests;

/// <summary>An observer sees every step in order, and nothing that it does changes the attempt.</summary>
[TestClass]
public sealed class RunEventsTests
{
    private static readonly AttemptId Attempt = new("run-1", "XML-001", 1);
    private static readonly Command Click = new(Operation.Click, "#Validate", null, [], new("When", "I validate the file"));
    private static readonly Command Display = new(Operation.Display, "Accepted", null, [], new("Then", "the document is accepted"));
    private static readonly Command Callback = new(Operation.Fixture, "fixture", null, [], new("Given", "a file"), _ => Task.CompletedTask);

    private static PlanRunner Runner(IRunObserver? observer, InMemorySession? session = null) =>
        new(new InMemorySessions(session ?? InMemorySession.Immediate()), new RunLimits { Step = TimeSpan.FromSeconds(3) }, TimeProvider.System) { Observer = observer };

    private sealed class Script(Action<RunEvent> action) : IRunObserver
    {
        public void Observe(RunEvent value) => action(value);
    }

    [TestMethod]
    public async Task ExecuteAsync_WithAnObserver_ReportsEveryStepAtItsStartAndItsEnd()
    {
        var observer = new RecordingObserver();
        var result = await Runner(observer).ExecuteAsync(Attempt, [Callback, Click, Display], CancellationToken.None).Finishes();
        await observer.Finished.Finishes();
        RunEvent[] events = [.. observer.Events];
        RunEventContract.Verify(events, result);
        Assert.AreEqual(8, events.Length);
        CollectionAssert.AreEqual(new TimeSpan?[] { null, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(3) },
            events.Where(e => e.Kind == RunEventKind.StepStarted).Select(e => e.Limit).ToArray());
    }

    [TestMethod]
    public async Task ExecuteAsync_AStepThatFails_ReportsTheTypeOfTheFailureAndNoLaterStep()
    {
        var observer = new RecordingObserver();
        var session = new InMemorySession((command, _, _) => command.Operation == Operation.Click ? throw new InvalidDataException("secret") : Probe.Complete);
        var result = await Runner(observer, session).ExecuteAsync(Attempt, [Callback, Click, Display], CancellationToken.None).Finishes();
        await observer.Finished.Finishes();
        RunEvent[] events = [.. observer.Events];
        RunEventContract.Verify(events, result);
        Assert.AreEqual(6, events.Length);
        Assert.AreEqual("InvalidDataException", events[^2].Step!.State);
    }

    [TestMethod]
    public async Task ExecuteAsync_AStepStart_ArrivesWhileTheStepStillRuns()
    {
        var started = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        var waiting = Callback with { Fixture = _ => release.Task };
        var task = Runner(new Script(e => { if (e.Kind == RunEventKind.StepStarted) started.TrySetResult(); }))
            .ExecuteAsync(Attempt, [waiting], CancellationToken.None);
        await started.Task.Finishes();
        Assert.IsFalse(task.IsCompleted);
        release.SetResult();
        Assert.AreEqual(Outcome.Passed, (await task.Finishes()).Status);
    }

    [TestMethod]
    public async Task ExecuteAsync_AnObserverThatThrows_ChangesNothingAndTheLossIsCounted()
    {
        var last = new TaskCompletionSource<RunEvent>();
        var observer = new Script(e =>
        {
            if (e.Kind == RunEventKind.AttemptFinished) last.SetResult(e);
            throw new InvalidOperationException("observer");
        });
        var release = new TaskCompletionSource();
        var session = InMemorySession.Immediate();
        var task = Runner(observer, session).ExecuteAsync(Attempt, [Click, Callback with { Fixture = _ => release.Task }], CancellationToken.None);
        await Task.Delay(100);
        release.SetResult();
        var result = await task.Finishes();
        Same(await Runner(null).ExecuteAsync(Attempt, [Click, Callback], CancellationToken.None), result);
        Assert.AreEqual(1, session.Calls(Operation.Click));
        Assert.IsTrue((await last.Task.Finishes()).Dropped > 0);
    }

    [TestMethod]
    public async Task ExecuteAsync_AnObserverThatNeverReturns_DoesNotDelayTheAttempt()
    {
        using var gate = new ManualResetEventSlim();
        try
        {
            var session = InMemorySession.Immediate();
            var result = await Runner(new Script(_ => gate.Wait()), session).ExecuteAsync(Attempt, [Click, Display], CancellationToken.None).Finishes();
            Same(await Runner(null).ExecuteAsync(Attempt, [Click, Display], CancellationToken.None), result);
            Assert.AreEqual(1, session.Calls(Operation.Click));
        }
        finally { gate.Set(); }
    }

    [TestMethod]
    public async Task ExecuteAsync_MoreEventsThanTheQueueHolds_DropsTheRestAndKeepsTheResult()
    {
        using var gate = new ManualResetEventSlim();
        var seen = new RecordingObserver();
        int steps = RunNotifier.Capacity;
        var result = await Runner(new Script(e => { gate.Wait(); seen.Observe(e); }))
            .ExecuteAsync(Attempt, [.. Enumerable.Repeat(Click, steps)], CancellationToken.None).Finishes();
        Assert.AreEqual(Outcome.Passed, result.Status);
        Assert.AreEqual(steps, result.Steps.Count);
        gate.Set();
        for (int i = 0; seen.Events.Count < RunNotifier.Capacity && i < 500; i++) await Task.Delay(10);
        Assert.IsTrue(seen.Events.Count is RunNotifier.Capacity or RunNotifier.Capacity + 1, "Only what fits in the queue arrives.");
        Assert.IsFalse(seen.Finished.IsCompleted);
    }

    [TestMethod]
    public async Task Notifier_ALossBeforeAnEvent_IsPartOfTheNextEvent()
    {
        using var gate = new ManualResetEventSlim();
        var seen = new RecordingObserver();
        var notifier = RunNotifier.For(new Script(e => { gate.Wait(); seen.Observe(e); }), Attempt, TimeProvider.System)!;
        for (int i = 0; i < RunNotifier.Capacity + 10; i++) notifier.AttemptStarted();
        gate.Set();
        for (int i = 0; seen.Events.Count < RunNotifier.Capacity && i < 500; i++) await Task.Delay(10);
        await Task.Delay(50);
        notifier.PhaseChanged(new PhaseEvent("Before", 1, "Passed", 5, "seed.exe", 7, 0, null));
        notifier.AttemptFinished(new RunResult(Attempt, Outcome.Passed, [], null, null, []));
        notifier.AttemptStarted();
        await notifier.Delivery.Finishes();
        var last = seen.Events.Last();
        Assert.AreEqual(RunEventKind.AttemptFinished, last.Kind);
        Assert.IsTrue(last.Dropped is 9 or 10);
        Assert.AreEqual(RunNotifier.Capacity + 12, last.Sequence);
        Assert.AreEqual("seed.exe", seen.Events.Single(e => e.Phase != null).Phase!.FileName);
    }

    [TestMethod]
    public void Notifier_WithoutAnObserver_DoesNotExist() => Assert.IsNull(RunNotifier.For(null, Attempt, TimeProvider.System));

    [TestMethod]
    [DataRow("CommandTimeout", "CommandTimeout")]
    [DataRow("CommandFailed (exit code 3).", "CommandFailed")]
    [DataRow("ApplicationAlreadyRunning", "ApplicationAlreadyRunning")]
    [DataRow("CommandFailedBecause secret", null)]
    [DataRow("the password is CommandFailed", null)]
    public void CauseOf_AMessage_IsAFixedCodeOrNothing(string message, string? expected) =>
        Assert.AreEqual(expected, LifecycleCause.Of(new InvalidOperationException(message)));

    [TestMethod]
    public void CauseOf_NoFailure_IsNothing() => Assert.IsNull(LifecycleCause.Of(null));

    private static void Same(RunResult expected, RunResult actual)
    {
        Assert.AreEqual(expected.Status, actual.Status);
        Assert.IsNull(actual.Error);
        Assert.AreEqual(0, actual.Warnings.Count);
        CollectionAssert.AreEqual(expected.Steps.Select(s => (s.Order, s.Operation, s.State)).ToArray(), actual.Steps.Select(s => (s.Order, s.Operation, s.State)).ToArray());
    }
}
