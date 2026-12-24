using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Core;
using TalosStep.Lifecycle;
using TalosStep.Tests;

namespace TalosStep.Integration;

/// <summary>The Windows executor keeps the same promises to an observer as the portable runner, on the real demo application.</summary>
[TestClass]
public sealed class RunEventsDesktopTests
{
    public TestContext TestContext { get; set; } = null!;

    private static AttemptId Attempt() => new(Guid.NewGuid().ToString("N"), "events", 1);

    private static Settings Options() => new()
    {
        Application = Fixture.Demo, MainWindow = "XML Validator", ReadyControl = "#XmlPath",
        EvidenceDirectory = Fixture.Evidence, StepTimeoutMs = 1500, FinalizationTimeoutMs = 20000
    };

    private static Command Display(string selector) => new(Operation.Display, selector, null, [], new StepOrigin("Then", "Observe"));

    private static WindowsExecutor Executor(IRunObserver? observer) =>
        new(Options(), [], false, ApplicationLifecycle.Configure().Build(), [], TimeProvider.System) { Observer = observer };

    [TestMethod]
    [DataRow("#Validate", Outcome.Passed)]
    [DataRow("Never shown", Outcome.TimedOut)]
    public async Task Run_WithAnObserver_KeepsTheContractOfEveryExecutor(string last, Outcome expected)
    {
        var observer = new RecordingObserver();
        var result = await Executor(observer).ExecuteAsync(Attempt(), [Display("#XmlPath"), Display(last)], TestContext.CancellationToken);
        await observer.Finished.WaitAsync(TimeSpan.FromSeconds(10), TestContext.CancellationToken);
        Assert.AreEqual(expected, result.Status, result.Error?.ToString());
        RunEvent[] events = [.. observer.Events];
        RunEventContract.Verify(events, result);
        CollectionAssert.AreEqual(new[] { "Started", "Exited" }, events.Where(e => e.Phase != null).Select(e => e.Phase!.State).ToArray());
        Assert.IsTrue(events.Where(e => e.Phase != null).All(e => e.Phase!.FileName == Path.GetFileName(Fixture.Demo)));
    }

    [TestMethod]
    public async Task Run_AFixtureAndAScreenshot_StartWithoutALimit()
    {
        var observer = new RecordingObserver();
        var origin = new StepOrigin("When", "Observe");
        Command[] commands = [new(Operation.Fixture, "fixture", null, [], origin, _ => Task.CompletedTask), new(Operation.Screenshot, "window", null, [], origin), Display("#XmlPath")];
        var result = await Executor(observer).ExecuteAsync(Attempt(), commands, TestContext.CancellationToken);
        await observer.Finished.WaitAsync(TimeSpan.FromSeconds(10), TestContext.CancellationToken);
        Assert.AreEqual(Outcome.Passed, result.Status, result.Error?.ToString());
        CollectionAssert.AreEqual(
            new TimeSpan?[] { null, null, TimeSpan.FromMilliseconds(1500) },
            observer.Events.Where(e => e.Kind == RunEventKind.StepStarted).Select(e => e.Limit).ToArray());
    }

    [TestMethod]
    public async Task Run_AnObserverThatNeverReturns_DoesNotDelayTheAttempt()
    {
        using var gate = new ManualResetEventSlim();
        try
        {
            var result = await Executor(new Stuck(gate)).ExecuteAsync(Attempt(), [Display("#XmlPath")], TestContext.CancellationToken);
            Assert.AreEqual(Outcome.Passed, result.Status, result.Error?.ToString());
        }
        finally { gate.Set(); }
    }

    [TestMethod]
    public async Task RunAsync_ACommandThatFails_ReportsItsFileNameAndItsCodeButNotItsArguments()
    {
        var events = new List<LifecycleEvent>();
        var plan = ApplicationLifecycle.Configure().BeforeLaunch(setup => setup.Run(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/c", "exit 3")).Build();
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => plan.RunAsync(Fixture.Demo, onEvent: events.Add));
        var failure = events.Single();
        Assert.AreEqual(("cmd.exe", "CommandFailed", 3), (failure.FileName, failure.Cause, failure.ExitCode));
        Assert.IsFalse(failure.ToString().Contains("exit 3", StringComparison.Ordinal));
    }

    private sealed class Stuck(ManualResetEventSlim gate) : IRunObserver
    {
        public void Observe(RunEvent value) => gate.Wait();
    }
}
