using System.Diagnostics;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Lifecycle;
using TalosStep.Tests;

namespace TalosStep.Integration;

/// <summary>
/// Single decisions of the lifecycle that a full run passes without showing: where a cancellation is noticed, how a process is started, how often a
/// condition is asked, the number of each event, and that no wait continues on the thread of the caller.
/// </summary>
[TestClass]
public sealed class LifecycleDecisionTests
{
    public TestContext TestContext { get; set; } = null!;

    private static string Helper => Fixture.Helper;
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Moment = TimeSpan.FromMilliseconds(1);

    private static SetupStep[] Steps(Func<SetupBuilder, SetupBuilder> configure)
    {
        var builder = new SetupBuilder();
        configure(builder);
        return [.. builder.Steps];
    }

    private static ApplicationLifecycle Build(SetupStep[]? before = null, ProcessCommand[]? after = null, TimeSpan? attempt = null, TimeSpan? command = null,
        Action<Process>? terminate = null, Func<Process, CancellationToken, Task>? wait = null) =>
        new(before ?? [], after ?? [], null, attempt ?? Long, command ?? Long, TimeSpan.FromSeconds(10))
        {
            Terminate = terminate ?? (process => process.Kill(entireProcessTree: true)),
            WaitForExit = wait ?? ((process, token) => process.WaitForExitAsync(token))
        };

    private static void Kill(int id)
    {
        using var process = Process.GetProcessById(id);
        process.Kill(true);
        process.WaitForExit();
    }

    private static string Temporary() => Path.Combine(Path.GetTempPath(), "talos-" + Guid.NewGuid().ToString("N"));

    // ---- Cancellation ----

    [TestMethod]
    public async Task RunAsync_ATokenThatIsAlreadyCancelled_IsNoticedBeforeAnythingIsChecked()
    {
        // The path is invalid too. Cancellation is the reason that is reported, because nothing was looked at yet.
        await Assert.ThrowsAsync<OperationCanceledException>(() => Build().RunAsync("relative.exe", cancellationToken: new CancellationToken(true)));
    }

    [TestMethod]
    public async Task RunAsync_CancelledBetweenTwoSetupSteps_NeverStartsTheSecondOne()
    {
        using var source = new CancellationTokenSource();
        var events = new List<LifecycleEvent>();
        var plan = Build(before: Steps(s => s.Run(Helper, "exit", "0").Run(Helper, "exit", "0")));
        await Assert.ThrowsAsync<OperationCanceledException>(() => plan.RunAsync(Helper, ["exit", "0"], cancellationToken: source.Token, onEvent: e =>
        {
            events.Add(e);
            source.Cancel();
        }));
        Assert.AreEqual(1, events.Count, "Only the first step ran.");
        Assert.AreEqual("Passed", events[0].State);
    }

    [TestMethod]
    public async Task RunAsync_CancelledAfterTheLastSetupStep_NeverStartsTheApplication()
    {
        using var source = new CancellationTokenSource();
        var events = new List<LifecycleEvent>();
        var plan = Build(before: Steps(s => s.WaitFor(Moment)));
        await Assert.ThrowsAsync<OperationCanceledException>(() => plan.RunAsync(Helper, ["exit", "0"], cancellationToken: source.Token, onEvent: e =>
        {
            events.Add(e);
            source.Cancel();
        }));
        CollectionAssert.AreEqual(new[] { "Before" }, events.Select(e => e.Phase).ToArray());
    }

    [TestMethod]
    public async Task RunAsync_ATestThatIgnoresTheDeadlineAndReturns_IsStillAnAttemptTimeout()
    {
        var plan = Build(attempt: TimeSpan.FromMilliseconds(1500));
        var failure = await Assert.ThrowsExactlyAsync<TimeoutException>(() => plan.RunAsync(Helper, ["pause"],
            test: (_, _) => Task.Delay(TimeSpan.FromMilliseconds(2000), TestContext.CancellationToken), cancellationToken: TestContext.CancellationToken));
        Assert.AreEqual("AttemptTimeout", failure.Message);
    }

    // ---- Setup steps ----

    [TestMethod]
    public async Task RunAsync_ADependencyThatDiesAfterItWasReady_StopsTheNextCommandBeforeItStarts()
    {
        string file = Temporary();
        var plan = Build(before: Steps(s => s.Start(Helper, "pause").WaitFor(Moment).Run(Helper, "write", file, "x")));
        try
        {
            var failure = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => plan.RunAsync(Helper, ["exit", "0"],
                cancellationToken: TestContext.CancellationToken, onEvent: e => { if (e.State == "Ready") Kill(e.ProcessId!.Value); }));
            StringAssert.StartsWith(failure.Message, "DependencyExited (PID ");
            Assert.IsFalse(File.Exists(file), "The next command must not run without its dependency.");
        }
        finally { File.Delete(file); }
    }

    [TestMethod]
    public async Task RunAsync_EverySetupStep_ReportsItsOwnPosition()
    {
        var events = new List<LifecycleEvent>();
        var plan = Build(before: Steps(s => s.WaitFor(Moment).WaitFor(Moment).WaitUntil(() => throw new FormatException("broken check"), Long)));
        await Assert.ThrowsExactlyAsync<FormatException>(() => plan.RunAsync(Helper, ["exit", "0"], cancellationToken: TestContext.CancellationToken, onEvent: events.Add));
        CollectionAssert.AreEqual(new[] { "1 Ready", "2 Ready", "3 FormatException" }, events.Select(e => e.Order + " " + e.State).ToArray());
    }

    [TestMethod]
    public async Task RunAsync_DependenciesAndCleanup_AreReleasedInReverseWithTheirPositions()
    {
        var events = new List<LifecycleEvent>();
        var plan = Build(before: Steps(s => s.Start(Helper, "pause").WaitFor(Moment).Start(Helper, "pause").WaitFor(Moment)),
            after: [ProcessCommand.Create(Helper, ["exit", "0"]), ProcessCommand.Create(Helper, ["exit", "0"])]);
        await Expect.SucceedsAsync(() => plan.RunAsync(Helper, ["exit", "0"], cancellationToken: TestContext.CancellationToken, onEvent: events.Add));
        CollectionAssert.AreEqual(new[] { "Before 1 Ready", "Before 2 Ready", "Application 1 Started", "Application 1 Exited", "After 1 Passed", "After 2 Passed",
            "Cleanup 2 ForcedExit", "Cleanup 1 ForcedExit" }, events.Select(e => e.Phase + " " + e.Order + " " + e.State).ToArray());
    }

    [TestMethod]
    public async Task RunAsync_ProcessesThatCannotBeStopped_AreReportedWithTheirOwnPositions()
    {
        static void Refuse(Process process)
        {
            process.Kill(true);
            process.WaitForExit();
            throw new FormatException("refused");
        }
        var events = new List<LifecycleEvent>();
        var plan = Build(before: Steps(s => s.Start(Helper, "pause").WaitFor(Moment).Start(Helper, "pause").WaitFor(Moment)), terminate: Refuse);
        await Assert.ThrowsExactlyAsync<FormatException>(() => plan.RunAsync(Helper, ["pause"], test: (_, _) => Task.CompletedTask,
            cancellationToken: TestContext.CancellationToken, onEvent: events.Add));
        CollectionAssert.AreEqual(new[] { "Application 1", "Cleanup 2", "Cleanup 1" },
            events.Where(e => e.State == "ExitUnconfirmed").Select(e => e.Phase + " " + e.Order).ToArray());
    }

    [TestMethod]
    public async Task RunAsync_CancelledWhenEverythingAlreadyPassed_IsStillReportedAsACancellation()
    {
        using var source = new CancellationTokenSource();
        await Assert.ThrowsAsync<OperationCanceledException>(() => Build().RunAsync(Helper, ["exit", "0"], cancellationToken: source.Token,
            onEvent: e => { if (e is { Phase: "Application", State: "Exited" }) source.Cancel(); }));
    }

    // ---- Readiness ----

    [TestMethod]
    [DataRow(9, 10, false)]
    [DataRow(10, 10, true)]
    [DataRow(11, 10, true)]
    public void IsExpired_IsTrueFromTheExactLimit(int elapsed, int limit, bool expected) =>
        Assert.AreEqual(expected, Readiness.IsExpired(TimeSpan.FromTicks(elapsed), TimeSpan.FromTicks(limit)));

    [TestMethod]
    [DataRow(50, 50)]
    [DataRow(200, 200)]
    [DataRow(900, 200)]
    public void Pause_IsThePollIntervalButNeverLongerThanTheTimeLeft(int remaining, int expected) =>
        Assert.AreEqual(TimeSpan.FromMilliseconds(expected), Readiness.Pause(TimeSpan.FromMilliseconds(remaining)));

    [TestMethod]
    public async Task WaitAsync_ATokenThatIsAlreadyCancelled_NeverAsksTheCondition()
    {
        int asked = 0;
        var step = Steps(s => s.WaitUntil(() => ++asked > 0, Long)).Single();
        await Assert.ThrowsAsync<OperationCanceledException>(() => Readiness.WaitAsync(step, null, [], new CancellationToken(true)));
        Assert.AreEqual(0, asked);
    }

    [TestMethod]
    public async Task WaitAsync_CancelledWhileTheConditionAnswersYes_IsACancellation()
    {
        using var source = new CancellationTokenSource();
        var step = Steps(s => s.WaitUntil(() =>
        {
            source.Cancel();
            return true;
        }, Long)).Single();
        await Assert.ThrowsAsync<OperationCanceledException>(() => Readiness.WaitAsync(step, null, [], source.Token));
    }

    // ---- How a process is started and stopped ----

    private static (bool Hidden, bool Output, bool Error) Describe(Process process) =>
        (process.StartInfo.CreateNoWindow, process.StartInfo.RedirectStandardOutput, process.StartInfo.RedirectStandardError);

    [TestMethod]
    public async Task RunAsync_HelpersAreHiddenAndDrainedAndTheApplicationIsLeftAlone()
    {
        var seen = new List<(bool, bool, bool)>();
        void Terminate(Process process)
        {
            seen.Add(Describe(process));
            process.Kill(true);
        }
        var plan = Build(before: Steps(s => s.Start(Helper, "pause").WaitFor(Moment)), terminate: Terminate);
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => plan.RunAsync(Helper, ["pause"], test: (_, _) => Task.CompletedTask,
            cancellationToken: TestContext.CancellationToken));
        CollectionAssert.AreEqual(new[] { (false, false, false), (true, true, true) }, seen, "The application first, then the dependency.");
        seen.Clear();
        var command = Build(before: Steps(s => s.Run(Helper, "pause")), command: TimeSpan.FromMilliseconds(300), terminate: Terminate);
        await Assert.ThrowsExactlyAsync<TimeoutException>(() => command.RunAsync(Helper, ["exit", "0"], cancellationToken: TestContext.CancellationToken));
        CollectionAssert.AreEqual(new[] { (true, true, true) }, seen);
    }

    [TestMethod]
    public async Task RunAsync_AForcedStop_AlsoStopsTheProcessesTheApplicationStarted()
    {
        string file = Temporary();
        int child = 0;
        try
        {
            // The plan is built the way a consumer builds it, so the default way of stopping is the one under test.
            var failure = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => ApplicationLifecycle.Configure().Build().RunAsync(Helper, ["tree", file],
                test: async (_, token) =>
                {
                    while (!File.Exists(file)) await Task.Delay(50, token);
                    child = int.Parse(await File.ReadAllTextAsync(file, token), System.Globalization.CultureInfo.InvariantCulture);
                }, cancellationToken: TestContext.CancellationToken));
            Assert.AreEqual("ApplicationForcedExit", failure.Message);
            bool gone = false;
            for (int i = 0; i < 50 && !gone; i++)
            {
                try
                {
                    using var process = Process.GetProcessById(child);
                    gone = process.HasExited;
                }
                catch (ArgumentException) { gone = true; }
                if (!gone) await Task.Delay(50, TestContext.CancellationToken);
            }
            Assert.IsTrue(gone, "The child of the application must not survive it.");
        }
        finally
        {
            File.Delete(file);
            if (child != 0) try { Kill(child); } catch (ArgumentException) { }
        }
    }

    [TestMethod]
    public async Task RunAsync_AProcessWithoutAWindow_IsStoppedOnceWithoutAGracePeriod()
    {
        int waits = 0;
        var plan = Build(wait: (process, token) =>
        {
            waits++;
            return process.WaitForExitAsync(token);
        });
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => plan.RunAsync(Helper, ["pause"], test: (_, _) => Task.CompletedTask,
            cancellationToken: TestContext.CancellationToken));
        Assert.AreEqual(1, waits);
    }

    // ---- Console output ----

    [TestMethod]
    [DataRow("x")]
    [DataRow("two words")]
    public async Task RunConsoleAsync_AnyAmountOfOutput_IsReadToTheEnd(string text)
    {
        var result = await Expect.SucceedsAsync(() => Fixture.Prompt().RunConsoleAsync(Helper, ["print", text],
            cancellationToken: TestContext.CancellationToken));
        Assert.AreEqual(new ConsoleResult(0, text, "", false), result);
    }

    // ---- The thread of the caller ----

    private static async Task Ignore<T>(Task work) where T : Exception
    {
        try { await work.ConfigureAwait(false); }
        catch (T) { return; }
        Assert.Fail("The run was expected to fail.");
    }

    [TestMethod]
    public async Task RunAsync_AFullPlan_NeverContinuesOnTheCaller()
    {
        var plan = Build(before: Steps(s => s.Run(Helper, "exit", "0").WaitFor(TimeSpan.FromMilliseconds(250)).Start(Helper, "pause")
                .WaitUntil(_ => Task.Delay(20, CancellationToken.None).ContinueWith(_ => true, TaskScheduler.Default), Long)),
            after: [ProcessCommand.Create(Helper, ["exit", "0"])]);
        Assert.AreEqual(0, await CallerContext.CountAllContinuationsAsync(() => plan.RunAsync(Helper, ["exit", "0"])));
    }

    [TestMethod]
    public async Task RunAsync_WithATestAndAForcedExit_NeverContinuesOnTheCaller()
    {
        var plan = Build();
        Assert.AreEqual(0, await CallerContext.CountAllContinuationsAsync(() =>
            Ignore<InvalidOperationException>(plan.RunAsync(Helper, ["pause"], test: (_, _) => Task.Delay(20)))));
    }

    [TestMethod]
    public async Task RunAsync_ACommandThatIsStopped_NeverContinuesOnTheCaller()
    {
        var plan = Build(before: Steps(s => s.Run(Helper, "pause")), command: TimeSpan.FromMilliseconds(300));
        Assert.AreEqual(0, await CallerContext.CountAllContinuationsAsync(() => Ignore<TimeoutException>(plan.RunAsync(Helper, ["exit", "0"]))));
    }

    [TestMethod]
    public async Task RunConsoleAsync_NeverContinuesOnTheCaller()
    {
        Assert.AreEqual(0, await CallerContext.CountAllContinuationsAsync(() => Fixture.Prompt().RunConsoleAsync(Helper, ["print", "x"])));
    }

    [TestMethod]
    public async Task DrainAsync_NeverContinuesOnTheCaller()
    {
        using var pipe = new System.IO.Pipes.AnonymousPipeServerStream(System.IO.Pipes.PipeDirection.In);
        using var writer = new System.IO.Pipes.AnonymousPipeClientStream(System.IO.Pipes.PipeDirection.Out, pipe.ClientSafePipeHandle);
        Assert.AreEqual(0, await CallerContext.CountContinuationsAsync(() => ProcessLauncher.DrainAsync(pipe), writer.Dispose));
    }

    [TestMethod]
    public async Task RunAsync_AWindowThatMustBeClosed_NeverContinuesOnTheCaller()
    {
        var plan = Build();
        Assert.AreEqual(0, await CallerContext.CountAllContinuationsAsync(() => plan.RunAsync(Helper, ["close-code", "Close " + Guid.NewGuid().ToString("N"), "0"],
            test: (id, token) => Task.Run(() =>
            {
                using var process = Process.GetProcessById(id);
                while (process.MainWindowHandle == 0)
                {
                    token.ThrowIfCancellationRequested();
                    Thread.Sleep(50);
                    process.Refresh();
                }
            }, token))));
    }
}
