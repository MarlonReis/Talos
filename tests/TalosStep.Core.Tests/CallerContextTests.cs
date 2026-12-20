using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Core;
using TalosStep.Gherkin;

namespace TalosStep.Tests;

/// <summary>
/// A caller may own a single thread and block it while a plan runs. Each test leaves one wait of the framework pending and checks that the framework
/// does not ask that caller to run the rest.
/// </summary>
[TestClass]
public sealed class CallerContextTests
{
    private static readonly AttemptId Attempt = new("run-1", "CTX-001", 1);
    private static readonly Command Display = new(Operation.Display, "Accepted", null, [], new("Then", "accepted"));
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(100);

    private static TaskCompletionSource Gate() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The first answer arrives when the gate opens. Every later answer is immediate.</summary>
    private sealed class SlowSession(Task gate) : IUiSession
    {
        public async ValueTask<Probe> TryAsync(Command command, CancellationToken token)
        {
            await gate.ConfigureAwait(false);
            return Probe.Complete;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class SlowSessions(Task gate) : IUiSessionFactory
    {
        public ValueTask<IUiSession> OpenAsync(AttemptId attempt, CancellationToken token) => ValueTask.FromResult<IUiSession>(new SlowSession(gate));
    }

    private static PlanRunner Runner(IUiSessionFactory sessions) => new(sessions, new RunLimits(), new ManualClock());

    /// <summary>The other tests trust the counter, so the counter itself must see a wait that does ask for the caller, however deep it is.</summary>
    [TestMethod]
    [DataRow(true, 2)]
    [DataRow(false, 0)]
    public async Task CountAllContinuations_SeesEveryWaitThatAsksForTheCaller(bool asks, int expected)
    {
        async Task Inner()
        {
            await Task.Delay(10).ConfigureAwait(false);
            await Task.Delay(10).ConfigureAwait(asks);
        }
        async Task Outer()
        {
            await Task.Delay(10).ConfigureAwait(false);
            await Inner().ConfigureAwait(asks);
        }
        Assert.AreEqual(expected, await CallerContext.CountAllContinuationsAsync(Outer));
    }

    [TestMethod]
    public async Task PollingEngine_WhileAQueryIsPending_DoesNotContinueOnTheCaller()
    {
        var gate = Gate();
        var engine = new PollingEngine(new ManualClock(), Interval);
        Assert.AreEqual(0, await CallerContext.CountContinuationsAsync(
            () => engine.ExecuteAsync(new SlowSession(gate.Task), Display, TimeSpan.FromSeconds(1), CancellationToken.None), gate.SetResult));
    }

    [TestMethod]
    public async Task PollingEngine_WhileItPausesBetweenQueries_DoesNotContinueOnTheCaller()
    {
        var clock = new ManualClock();
        var engine = new PollingEngine(clock, Interval);
        Assert.AreEqual(0, await CallerContext.CountContinuationsAsync(
            () => engine.ExecuteAsync(InMemorySession.Delayed(Operation.Display, 1), Display, TimeSpan.FromSeconds(1), CancellationToken.None),
            () => clock.Advance(Interval)));
    }

    [TestMethod]
    public async Task PlanRunner_WhileTheApplicationOpens_DoesNotContinueOnTheCaller()
    {
        var gate = Gate();
        var sessions = new InMemorySessions(InMemorySession.Immediate(), (_, _) => gate.Task);
        Assert.AreEqual(0, await CallerContext.CountContinuationsAsync(
            () => Runner(sessions).ExecuteAsync(Attempt, [Display], CancellationToken.None), gate.SetResult));
    }

    [TestMethod]
    public async Task PlanRunner_WhileAStepQueryIsPending_DoesNotContinueOnTheCaller()
    {
        var gate = Gate();
        Assert.AreEqual(0, await CallerContext.CountContinuationsAsync(
            () => Runner(new SlowSessions(gate.Task)).ExecuteAsync(Attempt, [Display], CancellationToken.None), gate.SetResult));
    }

    [TestMethod]
    public async Task PlanRunner_WhileAFixtureIsPending_DoesNotContinueOnTheCaller()
    {
        var gate = Gate();
        var fixture = new Command(Operation.Fixture, "fixture", null, [], new("Given", "setup"), _ => gate.Task);
        Assert.AreEqual(0, await CallerContext.CountContinuationsAsync(
            () => Runner(new InMemorySessions(InMemorySession.Immediate())).ExecuteAsync(Attempt, [fixture], CancellationToken.None), gate.SetResult));
    }

    [TestMethod]
    public async Task PlanRunner_WhileTheSessionIsReleased_DoesNotContinueOnTheCaller()
    {
        var gate = Gate();
        var session = new InMemorySession((_, _, _) => Probe.Complete) { DisposeGate = gate.Task };
        Assert.AreEqual(0, await CallerContext.CountContinuationsAsync(
            () => Runner(new InMemorySessions(session)).ExecuteAsync(Attempt, [Display], CancellationToken.None), gate.SetResult));
        Assert.AreEqual(1, session.Disposals);
    }

    [TestMethod]
    public async Task StepExecution_WhileAStepIsPending_DoesNotContinueOnTheCaller()
    {
        var gate = Gate();
        var item = FeatureReader.Parse("Feature: F\nScenario: S\nGiven a").Single();
        var execution = new Bindings<object>().DefineAsync("a", (_, _, _) => gate.Task).Bind(item);
        Assert.AreEqual(0, await CallerContext.CountContinuationsAsync(() => execution.RunAsync(new(), CancellationToken.None), gate.SetResult));
    }

    [TestMethod]
    public async Task CountContinuations_ForWorkThatDoesUseTheCaller_SeesIt()
    {
        // Without this check, a counter that never counts would make every test above pass.
        var gate = Gate();
        async Task Careless() => await gate.Task;
        Assert.AreEqual(1, await CallerContext.CountContinuationsAsync(Careless, gate.SetResult));
    }

    [TestMethod]
    public async Task CountAllContinuations_SeesTheWaitsAfterTheFirstOne()
    {
        static async Task CareAsync()
        {
            await Task.Delay(5).ConfigureAwait(false);
            await Task.Delay(5).ConfigureAwait(false);
        }
        static async Task ForgetsAtTheEndAsync()
        {
            await Task.Delay(5).ConfigureAwait(false);
            await Task.Delay(5);
        }
        Assert.AreEqual(0, await CallerContext.CountAllContinuationsAsync(CareAsync));
        Assert.AreEqual(1, await CallerContext.CountAllContinuationsAsync(ForgetsAtTheEndAsync));
    }
}
