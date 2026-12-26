using System.Diagnostics;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Lifecycle;
using TalosStep.Tests;

namespace TalosStep.Integration;

[TestClass]
public sealed class LifecycleCoverageTests
{
    public TestContext TestContext { get; set; } = null!;

    private static string Helper => Fixture.Helper;
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(30);

    private static ProcessCommand Cmd(string path, params string[] args) => ProcessCommand.Create(path, args);

    private static SetupStep[] Steps(Func<SetupBuilder, SetupBuilder> configure)
    {
        var builder = new SetupBuilder();
        configure(builder);
        return builder.Steps.ToArray();
    }

    private static ApplicationLifecycle Build(SetupStep[]? before = null, ProcessCommand[]? after = null, ProcessCommand? bash = null,
        TimeSpan? attempt = null, TimeSpan? command = null, TimeSpan? shutdown = null,
        Action<Process>? terminate = null, Func<Process, CancellationToken, Task>? wait = null) =>
        new(before ?? [], after ?? [], bash, attempt ?? Long, command ?? Long, shutdown ?? TimeSpan.FromSeconds(10))
        {
            Terminate = terminate ?? (process => process.Kill(entireProcessTree: true)),
            WaitForExit = wait ?? ((process, token) => process.WaitForExitAsync(token))
        };

    private static void KillProcesses(IEnumerable<LifecycleEvent> events)
    {
        foreach (int id in events.Select(e => e.ProcessId).OfType<int>().Distinct())
        {
            try
            {
                using var process = Process.GetProcessById(id);
                if (Path.GetFileName(process.MainModule?.FileName) == Path.GetFileName(Helper)) process.Kill(true);
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        }
    }

    private static string TempScript(out DirectoryInfo directory, string name = "task.sh")
    {
        directory = Directory.CreateTempSubdirectory("TalosStep-script-");
        string path = Path.Combine(directory.FullName, name);
        File.WriteAllText(path, "# the fake interpreter never reads this file\n");
        return path;
    }

    // ---- Commands and builders -------------------------------------------------------------

    [TestMethod]
    public void CommandsCopyTheirArgumentsAndAcceptNone()
    {
        Assert.AreEqual(0, ProcessCommand.Create(Helper, null).Args.Length);
        var original = new[] { "a", "b" };
        var command = ProcessCommand.Create(Helper, original);
        original[0] = "changed";
        CollectionAssert.AreEqual(new[] { "a", "b" }, command.Args);
        Assert.AreEqual(Path.GetFullPath(Helper), command.FilePath);
    }

    [TestMethod]
    public void CommandsRejectBadPathsAndArguments()
    {
        Assert.ThrowsExactly<ArgumentNullException>(() => ProcessCommand.Create(null!, null));
        Assert.ThrowsExactly<ArgumentException>(() => ProcessCommand.Create("  ", null));
        Assert.ThrowsExactly<ArgumentException>(() => ProcessCommand.Create(@"tools\x.exe", null));
        Assert.ThrowsExactly<ArgumentException>(() => ProcessCommand.Create(Helper, ["fine", null!]));
        Assert.ThrowsExactly<ArgumentException>(() => ProcessCommand.Create(Helper, ["bad\0value"]));
        ProcessCommand.Create(Helper, [""]);
    }

    [TestMethod]
    public void OnlyExecutablesAndOptionallyShellScriptsAreAccepted()
    {
        string script = TempScript(out var directory, "Task.SH");
        try
        {
            var shell = Cmd(script);
            Assert.IsTrue(shell.IsScript);
            Assert.IsFalse(Cmd(Helper).IsScript);
            Assert.ThrowsExactly<ArgumentException>(() => shell.Validate(false));
            shell.Validate(true);
            string text = Path.Combine(directory.FullName, "notes.txt");
            File.WriteAllText(text, "x");
            Assert.ThrowsExactly<ArgumentException>(() => Cmd(text).Validate(true));
            Assert.ThrowsExactly<ArgumentException>(() => Cmd(text).Validate(false));
            Cmd(Helper).Validate(true);
            Cmd(Helper).Validate(false);
            Assert.ThrowsExactly<FileNotFoundException>(() => Cmd(Path.Combine(directory.FullName, "missing.sh")).Validate(true));
        }
        finally { directory.Delete(true); }
    }

    [TestMethod]
    public void SetupStepsRecordTheirKindDurationAndOwner()
    {
        var pause = Steps(s => s.WaitFor(TimeSpan.FromSeconds(2))).Single();
        Assert.AreEqual(StepKind.Pause, pause.Kind);
        Assert.AreEqual(TimeSpan.FromSeconds(2), pause.Duration);
        Assert.IsNull(pause.Command);

        Func<bool> sync = () => true;
        Func<CancellationToken, Task<bool>> async = _ => Task.FromResult(true);
        var external = Steps(s => s.WaitUntil(sync, TimeSpan.FromSeconds(3)).WaitUntil(async, TimeSpan.FromSeconds(4)));
        Assert.AreEqual(StepKind.Condition, external[0].Kind);
        Assert.AreSame(sync, external[0].Condition);
        Assert.IsNull(external[0].AsyncCondition);
        Assert.AreSame(async, external[1].AsyncCondition);
        Assert.IsNull(external[1].Condition);
        Assert.IsNull(external[1].Command);

        var delay = Steps(s => s.Start(Helper, "pause").WaitFor(TimeSpan.FromSeconds(5))).Single();
        Assert.AreEqual(StepKind.FixedDelay, delay.Kind);
        Assert.AreEqual(Path.GetFullPath(Helper), delay.Command!.FilePath);
        CollectionAssert.AreEqual(new[] { "pause" }, delay.Command.Args);

        var window = Steps(s => s.Start(Helper, "window", "t").WaitForWindow("Title", TimeSpan.FromSeconds(6))).Single();
        Assert.AreEqual(StepKind.Window, window.Kind);
        Assert.AreEqual("Title", window.Title);
        Assert.AreEqual(TimeSpan.FromSeconds(6), window.Duration);

        var owned = Steps(s => s.Start(Helper).WaitUntil(sync, TimeSpan.FromSeconds(7)).Start(Helper).WaitUntil(async, TimeSpan.FromSeconds(8)));
        Assert.AreSame(sync, owned[0].Condition);
        Assert.IsNotNull(owned[0].Command);
        Assert.AreSame(async, owned[1].AsyncCondition);
        Assert.IsNotNull(owned[1].Command);
        Assert.IsNull(owned[1].Condition);
        Assert.IsNull(owned[0].AsyncCondition);
    }

    [TestMethod]
    public void RunStepsAreMandatoryCommands()
    {
        var run = Steps(s => s.Run(Helper, "exit", "0")).Single();
        Assert.AreEqual(StepKind.RunOnce, run.Kind);
        CollectionAssert.AreEqual(new[] { "exit", "0" }, run.Command!.Args);
    }

    [TestMethod]
    public void SetupBuildersRejectMissingCallbacksAndBadTimeouts()
    {
        var builder = new SetupBuilder();
        Assert.ThrowsExactly<ArgumentNullException>(() => builder.WaitUntil((Func<bool>)null!, TimeSpan.FromSeconds(1)));
        Assert.ThrowsExactly<ArgumentNullException>(() => builder.WaitUntil((Func<CancellationToken, Task<bool>>)null!, TimeSpan.FromSeconds(1)));
        Assert.ThrowsExactly<ArgumentNullException>(() => builder.Start(Helper).WaitUntil((Func<bool>)null!, TimeSpan.FromSeconds(1)));
        Assert.ThrowsExactly<ArgumentNullException>(() => builder.Start(Helper).WaitUntil((Func<CancellationToken, Task<bool>>)null!, TimeSpan.FromSeconds(1)));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => builder.WaitUntil(() => true, TimeSpan.Zero));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => builder.WaitUntil(_ => Task.FromResult(true), TimeSpan.FromTicks(-1)));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => builder.Start(Helper).WaitFor(TimeSpan.Zero));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => builder.Start(Helper).WaitUntil(() => true, TimeSpan.Zero));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => builder.Start(Helper).WaitUntil(_ => Task.FromResult(true), TimeSpan.Zero));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => builder.Start(Helper).WaitForWindow("T", TimeSpan.Zero));
        Assert.AreEqual(0, builder.Steps.Count);
    }

    [TestMethod]
    public void TimeoutsAreLimitedToTwentyFourHours()
    {
        Assert.AreEqual(TimeSpan.FromDays(1), Expect.Succeeds(() => LifecycleBuilder.ValidateTimeout(TimeSpan.FromDays(1))));
        Assert.AreEqual(TimeSpan.FromTicks(1), Expect.Succeeds(() => LifecycleBuilder.ValidateTimeout(TimeSpan.FromTicks(1))));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => LifecycleBuilder.ValidateTimeout(TimeSpan.FromDays(1) + TimeSpan.FromTicks(1)));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => LifecycleBuilder.ValidateTimeout(TimeSpan.Zero));
        var ok = TimeSpan.FromSeconds(1);
        var bad = TimeSpan.Zero;
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => ApplicationLifecycle.Configure().Timeouts(bad, ok, ok));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => ApplicationLifecycle.Configure().Timeouts(ok, bad, ok));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => ApplicationLifecycle.Configure().Timeouts(ok, ok, bad));
        var builder = ApplicationLifecycle.Configure();
        Assert.AreSame(builder, builder.Timeouts(ok, ok, ok));
    }

    [TestMethod]
    public void ReadinessRulesCanOnlyBeChosenOnce()
    {
        var builder = new SetupBuilder();
        var readiness = builder.Start(Helper, "pause");
        Expect.Succeeds(() => readiness.WaitFor(TimeSpan.FromSeconds(1)));
        Assert.ThrowsExactly<InvalidOperationException>(() => readiness.WaitFor(TimeSpan.FromSeconds(1)));
        Assert.ThrowsExactly<InvalidOperationException>(() => readiness.WaitForWindow("T", TimeSpan.FromSeconds(1)));
        Assert.ThrowsExactly<InvalidOperationException>(() => readiness.WaitUntil(() => true, TimeSpan.FromSeconds(1)));
        Assert.ThrowsExactly<InvalidOperationException>(() => readiness.WaitUntil(_ => Task.FromResult(true), TimeSpan.FromSeconds(1)));
        Assert.AreEqual(1, builder.Steps.Count);
    }

    [TestMethod]
    public void WindowReadinessNeedsATitleAndAnExecutable()
    {
        var builder = new SetupBuilder();
        Assert.ThrowsExactly<ArgumentException>(() => builder.Start(Helper, "pause").WaitForWindow(" ", TimeSpan.FromSeconds(1)));
        Assert.ThrowsExactly<ArgumentNullException>(() => builder.Start(Helper, "pause").WaitForWindow(null!, TimeSpan.FromSeconds(1)));
        string script = TempScript(out var directory);
        try
        {
            var failure = Assert.ThrowsExactly<ArgumentException>(() => builder.Start(script).WaitForWindow("T", TimeSpan.FromSeconds(1)));
            Assert.IsTrue(failure.Message.StartsWith("Start the executable directly", StringComparison.Ordinal));
        }
        finally { directory.Delete(true); }
        Assert.AreEqual(0, builder.Steps.Count);
    }

    [TestMethod]
    public void BuildersMustReturnTheirOwnArgument()
    {
        var other = new SetupBuilder();
        var setup = Assert.ThrowsExactly<ArgumentException>(() => ApplicationLifecycle.Configure().BeforeLaunch(_ => other));
        Assert.AreEqual("Return the supplied setup builder.", setup.Message);
        var teardown = Assert.ThrowsExactly<ArgumentException>(() => ApplicationLifecycle.Configure().AfterExit(_ => new TeardownBuilder()));
        Assert.AreEqual("Return the supplied teardown builder.", teardown.Message);
    }

    [TestMethod]
    public void TheInterpreterPathMustBeAbsolute()
    {
        Assert.ThrowsExactly<ArgumentException>(() => ApplicationLifecycle.Configure().UseBash("bash.exe"));
        var builder = ApplicationLifecycle.Configure();
        Assert.AreSame(builder, builder.UseBash(Helper));
    }

    [TestMethod]
    public void SeveralConfigurationCallsAreAppendedInOrder()
    {
        var plan = ApplicationLifecycle.Configure()
            .BeforeLaunch(s => s.Run(Helper, "exit", "0")).BeforeLaunch(s => s.Run(Helper, "exit", "0"))
            .AfterExit(s => s.Run(Helper, "exit", "0")).AfterExit(s => s.Run(Helper, "exit", "0")).Build();
        var events = new List<LifecycleEvent>();
        plan.RunAsync(Helper, ["exit", "0"], cancellationToken: TestContext.CancellationToken, onEvent: events.Add).GetAwaiter().GetResult();
        CollectionAssert.AreEqual(new[] { "Before:1", "Before:2", "Application:1", "Application:1", "After:1", "After:2" },
            events.Select(e => e.Phase + ":" + e.Order).ToArray());
    }

    // ---- Console capture ---------------------------------------------------------------------

    [TestMethod]
    [DataRow(0)]
    [DataRow(-1)]
    [DataRow(16777217)]
    public void ConsoleLimitsOutsideTheRangeAreRejected(int limit) =>
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new ConsoleCapture(0, limit));

    [TestMethod]
    [DataRow(1)]
    [DataRow(16777216)]
    public void ConsoleLimitsAtTheEdgesAreAccepted(int limit) => Assert.AreEqual(0, new ConsoleCapture(0, limit).ExpectedExitCode);

    [TestMethod]
    public async Task ErrorOnlyTruncationIsReported()
    {
        var result = await Fixture.Prompt().RunConsoleAsync(Helper, ["errflood"], characterLimit: 256,
            cancellationToken: TestContext.CancellationToken);
        Assert.IsTrue(result.Truncated);
        Assert.AreEqual(256, result.StandardError.Length);
        Assert.AreEqual("done", result.StandardOutput.Trim());
        Assert.AreEqual(0, result.ExitCode);
    }

    [TestMethod]
    public async Task ShortOutputIsNotTruncatedAndKeepsTheExpectedExitCode()
    {
        var result = await Fixture.Prompt().RunConsoleAsync(Helper, ["exit", "3"], expectedExitCode: 3,
            cancellationToken: TestContext.CancellationToken);
        Assert.IsFalse(result.Truncated);
        Assert.AreEqual(3, result.ExitCode);
        Assert.AreEqual(string.Empty, result.StandardOutput);
        Assert.AreEqual(string.Empty, result.StandardError);
        var failure = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => Fixture.Prompt()
            .RunConsoleAsync(Helper, ["exit", "3"], cancellationToken: TestContext.CancellationToken));
        Assert.AreEqual("ApplicationFailed (exit code 3).", failure.Message);
    }

    // ---- Interpreter scripts -----------------------------------------------------------------

    [TestMethod]
    public async Task ScriptsRunThroughTheInterpreterInTheirOwnDirectoryWithTheAttemptToken()
    {
        string script = TempScript(out var directory);
        string log = Path.Combine(directory.FullName, "shell.log");
        Environment.SetEnvironmentVariable("TALOSSTEP_SHELL_LOG", log);
        try
        {
            var events = new List<LifecycleEvent>();
            var plan = ApplicationLifecycle.Configure().UseBash(Helper)
                .BeforeLaunch(s => s.Run(script, "one", "two words")).AfterExit(a => a.Run(script, "done")).Build();
            await plan.RunAsync(Helper, ["exit", "0"], cancellationToken: TestContext.CancellationToken, onEvent: events.Add);
            string token = events[0].AttemptToken!;
            string folder = directory.Name;
            CollectionAssert.AreEqual(new[]
            {
                $"--norc|--|./task.sh|one|two words|cwd={folder}|id={token}",
                $"--norc|--|./task.sh|done|cwd={folder}|id={token}"
            }, File.ReadAllLines(log));
        }
        finally
        {
            Environment.SetEnvironmentVariable("TALOSSTEP_SHELL_LOG", null);
            directory.Delete(true);
        }
    }

    [TestMethod]
    public async Task AFailingScriptReportsItsExitCode()
    {
        string script = TempScript(out var directory);
        Environment.SetEnvironmentVariable("TALOSSTEP_SHELL_LOG", Path.Combine(directory.FullName, "shell.log"));
        Environment.SetEnvironmentVariable("TALOSSTEP_SHELL_EXIT", "5");
        try
        {
            var plan = ApplicationLifecycle.Configure().UseBash(Helper).BeforeLaunch(s => s.Run(script)).Build();
            var failure = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
                plan.RunAsync(Helper, ["exit", "0"], cancellationToken: TestContext.CancellationToken));
            Assert.AreEqual("CommandFailed (exit code 5).", failure.Message);
        }
        finally
        {
            Environment.SetEnvironmentVariable("TALOSSTEP_SHELL_LOG", null);
            Environment.SetEnvironmentVariable("TALOSSTEP_SHELL_EXIT", null);
            directory.Delete(true);
        }
    }

    [TestMethod]
    public async Task TheInterpreterItselfMustBeAnExistingExecutable()
    {
        string script = TempScript(out var directory);
        try
        {
            var events = new List<LifecycleEvent>();
            var notExecutable = ApplicationLifecycle.Configure().UseBash(Path.Combine(directory.FullName, "task.sh"))
                .BeforeLaunch(s => s.Run(script)).Build();
            await Assert.ThrowsExactlyAsync<ArgumentException>(() => notExecutable.RunAsync(Helper, ["exit", "0"], onEvent: events.Add));
            var missing = ApplicationLifecycle.Configure().UseBash(Path.Combine(directory.FullName, "missing.exe"))
                .AfterExit(a => a.Run(script)).Build();
            await Assert.ThrowsExactlyAsync<FileNotFoundException>(() => missing.RunAsync(Helper, ["exit", "0"], onEvent: events.Add));
            Assert.AreEqual(0, events.Count);
        }
        finally { directory.Delete(true); }
    }

    // ---- Dependencies and readiness ------------------------------------------------------------

    [TestMethod]
    public async Task ADependencyThatExitsNamesItsProcessAndExitCode()
    {
        var events = new List<LifecycleEvent>();
        var plan = ApplicationLifecycle.Configure().BeforeLaunch(s => s.Start(Helper, "exit", "3").WaitUntil(() => false, Long)).Build();
        var failure = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            plan.RunAsync(Helper, ["exit", "0"], cancellationToken: TestContext.CancellationToken, onEvent: events.Add));
        StringAssert.Matches(failure.Message, new(@"^DependencyExited \(PID \d+, exit code 3\)\.$"));
        Assert.IsFalse(events.Any(e => e.Phase == "Application"));
        Assert.AreEqual(nameof(InvalidOperationException), events.First(e => e.Phase == "Before").State);
    }

    [TestMethod]
    public async Task ADependencyThatExitsBetweenStepsStopsTheNextStep()
    {
        var events = new List<LifecycleEvent>();
        var plan = ApplicationLifecycle.Configure().BeforeLaunch(s => s.Start(Helper, "exit", "0").WaitFor(TimeSpan.FromMilliseconds(1))
            .Run(Helper, "pause")).Build();
        var failure = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            plan.RunAsync(Helper, ["exit", "0"], cancellationToken: TestContext.CancellationToken, onEvent: events.Add));
        StringAssert.StartsWith(failure.Message, "DependencyExited (PID ");
        Assert.IsFalse(events.Any(e => e.Phase == "Application"));
    }

    [TestMethod]
    [TestCategory("Proof")]
    public async Task AWindowWithTheWrongTitleTimesOut()
    {
        string title = "Other " + Guid.NewGuid().ToString("N");
        var events = new List<LifecycleEvent>();
        var plan = ApplicationLifecycle.Configure().BeforeLaunch(s => s.Start(Helper, "window", title)
            .WaitForWindow("Expected title", TimeSpan.FromSeconds(2))).Build();
        var failure = await Assert.ThrowsExactlyAsync<TimeoutException>(() =>
            plan.RunAsync(Helper, ["exit", "0"], cancellationToken: TestContext.CancellationToken, onEvent: events.Add));
        Assert.AreEqual("DependencyTimeout", failure.Message);
        Assert.IsFalse(events.Any(e => e.Phase == "Application"));
        Assert.AreEqual("Cleanup", events[^1].Phase);
        // Whether the helper had created its window by the deadline depends on machine load. A window that exists is closed
        // politely. One that does not exist yet is stopped by force. Both are correct, so the state must be one of the two.
        CollectionAssert.Contains(new[] { "Exited", "ForcedExit" }, events[^1].State);
    }

    [TestMethod]
    public async Task AWindowThatExistsAndIsClosedPolitelyIsNotForced()
    {
        string title = "Polite " + Guid.NewGuid().ToString("N");
        var events = new List<LifecycleEvent>();
        // The dependency is only left to shut down once its window is known to exist, so the outcome does not depend on load.
        var plan = ApplicationLifecycle.Configure().BeforeLaunch(s => s.Start(Helper, "window", title)
            .WaitForWindow(title, TimeSpan.FromSeconds(30))).Build();
        await plan.RunAsync(Helper, ["exit", "0"], cancellationToken: TestContext.CancellationToken, onEvent: events.Add);
        Assert.AreEqual("Ready", events.First(e => e.Phase == "Before").State);
        Assert.AreEqual("Cleanup", events[^1].Phase);
        Assert.AreEqual("Exited", events[^1].State, "A window accepts the close request, so the dependency is not forced.");
    }

    [TestMethod]
    public async Task AnAsynchronousReadinessCheckCanSucceed()
    {
        int calls = 0;
        var events = new List<LifecycleEvent>();
        var plan = ApplicationLifecycle.Configure().BeforeLaunch(s => s.WaitUntil(async token =>
        {
            await Task.Delay(20, token);
            return ++calls == 2;
        }, TimeSpan.FromSeconds(10))).Build();
        await plan.RunAsync(Helper, ["exit", "0"], cancellationToken: TestContext.CancellationToken, onEvent: events.Add);
        Assert.AreEqual(2, calls);
        Assert.AreEqual("Ready", events[0].State);
        Assert.IsNull(events[0].ProcessId);
    }

    [TestMethod]
    public async Task ASynchronousCheckThatFinishesAfterTheDeadlineIsStillATimeout()
    {
        var events = new List<LifecycleEvent>();
        var plan = ApplicationLifecycle.Configure().BeforeLaunch(s => s.WaitUntil(() =>
        {
            Thread.Sleep(600);
            return true;
        }, TimeSpan.FromMilliseconds(250))).Build();
        var failure = await Assert.ThrowsExactlyAsync<TimeoutException>(() =>
            plan.RunAsync(Helper, ["exit", "0"], cancellationToken: TestContext.CancellationToken, onEvent: events.Add));
        Assert.AreEqual("DependencyTimeout", failure.Message);
        Assert.IsFalse(events.Any(e => e.Phase == "Application"));
    }

    [TestMethod]
    public async Task AnAsynchronousCheckThatNeverReturnsIsReportedAsATimeout()
    {
        var plan = ApplicationLifecycle.Configure().BeforeLaunch(s => s.WaitUntil(async token =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return true;
        }, TimeSpan.FromMilliseconds(300))).Build();
        var failure = await Assert.ThrowsExactlyAsync<TimeoutException>(() =>
            plan.RunAsync(Helper, ["exit", "0"], cancellationToken: TestContext.CancellationToken));
        Assert.AreEqual("DependencyTimeout", failure.Message);
        Assert.IsInstanceOfType<OperationCanceledException>(failure.InnerException);
    }

    [TestMethod]
    public async Task CallerCancellationDuringAReadinessCheckIsNotATimeout()
    {
        using var source = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);
        var plan = ApplicationLifecycle.Configure().BeforeLaunch(s => s.WaitUntil(async token =>
        {
            source.CancelAfter(150);
            await Task.Delay(Timeout.Infinite, token);
            return true;
        }, Long)).Build();
        var failure = await Assert.ThrowsAsync<OperationCanceledException>(() => plan.RunAsync(Helper, ["exit", "0"], cancellationToken: source.Token));
        Assert.IsNotInstanceOfType<TimeoutException>(failure);
    }

    // ---- Attempt, command and application time limits ---------------------------------------------

    [TestMethod]
    public async Task TheAttemptDeadlineStopsTheApplicationAndReportsATimeout()
    {
        var events = new List<LifecycleEvent>();
        var plan = Build(attempt: TimeSpan.FromMilliseconds(600));
        var failure = await Assert.ThrowsExactlyAsync<TimeoutException>(() =>
            plan.RunAsync(Helper, ["pause"], cancellationToken: TestContext.CancellationToken, onEvent: events.Add));
        Assert.AreEqual("AttemptTimeout", failure.Message);
        Assert.IsInstanceOfType<OperationCanceledException>(failure.InnerException);
        Assert.AreEqual("ForcedExit", events[^1].State);
        CollectionAssert.AreEqual(new[] { "ApplicationForcedExit" }, (failure.Data["SecondaryErrors"] as Exception[])?.Select(e => e.Message).ToArray());
    }

    [TestMethod]
    public async Task ACancellationThrownByTheTestItselfIsNotRelabeledAsAnAttemptTimeout()
    {
        var events = new List<LifecycleEvent>();
        var own = new OperationCanceledException("raised by the test callback");
        var failure = await Assert.ThrowsExactlyAsync<OperationCanceledException>(() => Build().RunAsync(Helper, ["exit", "0"],
            test: (_, _) => throw own, cancellationToken: TestContext.CancellationToken, onEvent: events.Add));
        Assert.AreSame(own, failure);
        Assert.IsNotInstanceOfType<TimeoutException>(failure);
    }

    [TestMethod]
    public async Task CallerCancellationIsReportedAsCancellationNotATimeout()
    {
        using var source = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);
        var events = new List<LifecycleEvent>();
        var plan = Build();
        source.CancelAfter(400);
        var failure = await Assert.ThrowsAsync<OperationCanceledException>(() =>
            plan.RunAsync(Helper, ["pause"], cancellationToken: source.Token, onEvent: events.Add));
        Assert.IsNotInstanceOfType<TimeoutException>(failure);
        Assert.AreEqual("ForcedExit", events[^1].State);
    }

    [TestMethod]
    public async Task ACommandThatOutlivesItsLimitIsStoppedAndReported()
    {
        var events = new List<LifecycleEvent>();
        var plan = Build(before: Steps(s => s.Run(Helper, "pause")), command: TimeSpan.FromMilliseconds(400));
        var failure = await Assert.ThrowsExactlyAsync<TimeoutException>(() =>
            plan.RunAsync(Helper, ["exit", "0"], cancellationToken: TestContext.CancellationToken, onEvent: events.Add));
        Assert.AreEqual("CommandTimeout", failure.Message);
        var before = events.Single();
        Assert.AreEqual("Before", before.Phase);
        Assert.AreEqual(nameof(TimeoutException), before.State);
        Assert.IsNotNull(before.ExitCode);
        Assert.IsFalse(events.Any(e => e.Phase == "Application"));
    }

    [TestMethod]
    public async Task ACommandThatCannotBeStoppedKeepsTheTimeoutAsThePrimaryError()
    {
        var events = new List<LifecycleEvent>();
        var plan = Build(before: Steps(s => s.Run(Helper, "pause")), command: TimeSpan.FromMilliseconds(400),
            terminate: _ => throw new IOException("stop failed"));
        try
        {
            var failure = await Assert.ThrowsExactlyAsync<TimeoutException>(() =>
                plan.RunAsync(Helper, ["exit", "0"], cancellationToken: TestContext.CancellationToken, onEvent: events.Add));
            Assert.AreEqual("CommandTimeout", failure.Message);
            var secondary = failure.Data["SecondaryErrors"] as Exception[] ?? [];
            Assert.AreEqual("stop failed", secondary.Single().Message);
            Assert.IsNull(events.Single().ExitCode);
        }
        finally { KillProcesses(events); }
    }

    [TestMethod]
    public async Task CancellingDuringACommandStopsItWithoutATimeout()
    {
        using var source = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);
        var events = new List<LifecycleEvent>();
        var plan = Build(before: Steps(s => s.Run(Helper, "pause")));
        source.CancelAfter(400);
        var failure = await Assert.ThrowsAsync<OperationCanceledException>(() =>
            plan.RunAsync(Helper, ["exit", "0"], cancellationToken: source.Token, onEvent: events.Add));
        Assert.IsNotInstanceOfType<TimeoutException>(failure);
        Assert.IsNotNull(events.Single().ExitCode);
    }

    // ---- Shutdown behavior ---------------------------------------------------------------------

    private static async Task WaitForWindowAsync(int id, CancellationToken token)
    {
        using var process = Process.GetProcessById(id);
        while (process.MainWindowHandle == 0)
        {
            token.ThrowIfCancellationRequested();
            await Task.Delay(50, token);
            process.Refresh();
        }
    }

    [TestMethod]
    public async Task AnExitCodeThatOnlyAppearsDuringShutdownStillFailsTheAttempt()
    {
        string title = "Close " + Guid.NewGuid().ToString("N");
        var events = new List<LifecycleEvent>();
        var failure = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => Build().RunAsync(Helper, ["close-code", title, "3"],
            test: (id, token) => WaitForWindowAsync(id, token), cancellationToken: TestContext.CancellationToken, onEvent: events.Add));
        Assert.AreEqual("ApplicationFailed (exit code 3).", failure.Message);
        Assert.AreEqual("Exited", events[^1].State);
        Assert.AreEqual(3, events[^1].ExitCode);
    }

    [TestMethod]
    public async Task AGracefulCloseWithTheExpectedCodePasses()
    {
        string title = "Close " + Guid.NewGuid().ToString("N");
        var events = new List<LifecycleEvent>();
        await Build().RunAsync(Helper, ["close-code", title, "0"], test: (id, token) => WaitForWindowAsync(id, token),
            cancellationToken: TestContext.CancellationToken, onEvent: events.Add);
        Assert.AreEqual("Exited", events[^1].State);
        Assert.AreEqual(0, events[^1].ExitCode);
    }

    [TestMethod]
    public async Task AWindowThatIgnoresTheCloseRequestIsForcedAfterTheGracePeriod()
    {
        string title = "Stubborn " + Guid.NewGuid().ToString("N");
        var events = new List<LifecycleEvent>();
        var plan = Build(shutdown: TimeSpan.FromMilliseconds(800));
        var watch = Stopwatch.StartNew();
        var failure = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => plan.RunAsync(Helper, ["stubborn", title],
            test: (id, token) => WaitForWindowAsync(id, token), cancellationToken: TestContext.CancellationToken, onEvent: events.Add));
        Assert.AreEqual("ApplicationForcedExit", failure.Message);
        Assert.AreEqual("ForcedExit", events[^1].State);
        Assert.IsTrue(watch.Elapsed >= TimeSpan.FromMilliseconds(400), "The grace period is half of the shutdown limit.");
    }

    [TestMethod]
    public async Task AllowForcedExit_WithAWindowThatIgnoresTheCloseRequest_PassesAndStillReportsIt()
    {
        string title = "Stubborn " + Guid.NewGuid().ToString("N");
        var events = new List<LifecycleEvent>();
        var plan = ApplicationLifecycle.Configure().Timeouts(Long, Long, TimeSpan.FromMilliseconds(800)).AllowForcedExit().Build();
        await plan.RunAsync(Helper, ["stubborn", title],
            test: (id, token) => WaitForWindowAsync(id, token), cancellationToken: TestContext.CancellationToken, onEvent: events.Add);
        Assert.AreEqual("ForcedExit", events[^1].State);
    }

    [TestMethod]
    public async Task AllowForcedExit_WithAFailedTest_KeepsTheFailure()
    {
        string title = "Stubborn " + Guid.NewGuid().ToString("N");
        var plan = ApplicationLifecycle.Configure().Timeouts(Long, Long, TimeSpan.FromMilliseconds(800)).AllowForcedExit().Build();
        var failure = await Assert.ThrowsExactlyAsync<InvalidDataException>(() => plan.RunAsync(Helper, ["stubborn", title],
            test: async (id, token) => { await WaitForWindowAsync(id, token); throw new InvalidDataException("the test"); },
            cancellationToken: TestContext.CancellationToken));
        Assert.IsNull(failure.Data["SecondaryErrors"]);
    }

    [TestMethod]
    public async Task AProcessThatExitsWhileBeingTerminatedIsNotForced()
    {
        var events = new List<LifecycleEvent>();
        var plan = Build(terminate: process =>
        {
            process.Kill(true);
            process.WaitForExit();
            throw new InvalidOperationException("already gone");
        });
        var failure = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => plan.RunAsync(Helper, ["pause"],
            test: (_, _) => Task.CompletedTask, cancellationToken: TestContext.CancellationToken, onEvent: events.Add));
        StringAssert.StartsWith(failure.Message, "ApplicationFailed (exit code ");
        Assert.AreEqual("Exited", events[^1].State);
    }

    [TestMethod]
    public async Task ATerminationErrorFromARunningProcessLeavesTheExitUnconfirmed()
    {
        var events = new List<LifecycleEvent>();
        var plan = Build(before: [], after: [Cmd(Helper, "write", Path.Combine(Path.GetTempPath(), "talos-never-" + Guid.NewGuid().ToString("N")), "x")],
            terminate: _ => throw new InvalidOperationException("still running"));
        try
        {
            var failure = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => plan.RunAsync(Helper, ["pause"],
                test: (_, _) => Task.CompletedTask, cancellationToken: TestContext.CancellationToken, onEvent: events.Add));
            Assert.AreEqual("still running", failure.Message);
            Assert.AreEqual("ExitUnconfirmed", events[^1].State);
            Assert.IsFalse(events.Any(e => e.Phase == "After"), "Post-exit commands must not run without a confirmed exit.");
        }
        finally { KillProcesses(events); }
    }

    [TestMethod]
    public async Task ShutdownThatNeverCompletesEndsAtTheLimitWhenTheProcessIsGone()
    {
        var events = new List<LifecycleEvent>();
        var plan = Build(shutdown: TimeSpan.FromMilliseconds(500), wait: (_, token) => Task.Delay(Timeout.Infinite, token));
        var failure = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => plan.RunAsync(Helper, ["pause"],
            test: (_, _) => Task.CompletedTask, cancellationToken: TestContext.CancellationToken, onEvent: events.Add));
        Assert.AreEqual("ApplicationForcedExit", failure.Message);
        Assert.AreEqual("ForcedExit", events[^1].State);
    }

    [TestMethod]
    public async Task ShutdownThatNeverCompletesIsAnUnconfirmedExitWhileTheProcessLives()
    {
        var events = new List<LifecycleEvent>();
        var plan = Build(shutdown: TimeSpan.FromMilliseconds(500), terminate: _ => { },
            wait: (_, token) => Task.Delay(Timeout.Infinite, token));
        try
        {
            var failure = await Assert.ThrowsExactlyAsync<TimeoutException>(() => plan.RunAsync(Helper, ["pause"],
                test: (_, _) => Task.CompletedTask, cancellationToken: TestContext.CancellationToken, onEvent: events.Add));
            Assert.AreEqual("ProcessExitUnconfirmed", failure.Message);
            Assert.AreEqual("ExitUnconfirmed", events[^1].State);
        }
        finally { KillProcesses(events); }
    }

    [TestMethod]
    public async Task ACancellationThatDoesNotComeFromTheShutdownLimitPropagates()
    {
        var events = new List<LifecycleEvent>();
        var plan = Build(wait: (_, _) => Task.FromCanceled(new CancellationToken(true)));
        var failure = await Assert.ThrowsAsync<OperationCanceledException>(() => plan.RunAsync(Helper, ["pause"],
            test: (_, _) => Task.CompletedTask, cancellationToken: TestContext.CancellationToken, onEvent: events.Add));
        Assert.IsNotInstanceOfType<TimeoutException>(failure);
        Assert.AreEqual("ExitUnconfirmed", events[^1].State);
        KillProcesses(events);
    }

    [TestMethod]
    public async Task ADependencyThatCannotBeStoppedIsReportedAfterTheApplicationFinished()
    {
        var events = new List<LifecycleEvent>();
        var plan = Build(before: Steps(s => s.Start(Helper, "pause").WaitFor(TimeSpan.FromMilliseconds(100))),
            terminate: _ => throw new IOException("dependency stuck"));
        try
        {
            var failure = await Assert.ThrowsExactlyAsync<IOException>(() => plan.RunAsync(Helper, ["exit", "0"],
                cancellationToken: TestContext.CancellationToken, onEvent: events.Add));
            Assert.AreEqual("dependency stuck", failure.Message);
            Assert.IsNull(failure.Data["SecondaryErrors"]);
            Assert.AreEqual("ExitUnconfirmed", events[^1].State);
            Assert.AreEqual("Cleanup", events[^1].Phase);
        }
        finally { KillProcesses(events); }
    }

    [TestMethod]
    public async Task ErrorsFromTheEventHandlerAreReportedAfterTheRunCompletes()
    {
        var calls = 0;
        var failure = await Assert.ThrowsExactlyAsync<FormatException>(() => ApplicationLifecycle.Configure().Build()
            .RunAsync(Helper, ["exit", "0"], cancellationToken: TestContext.CancellationToken, onEvent: _ => throw new FormatException("handler " + ++calls)));
        Assert.AreEqual("handler 1", failure.Message);
        var secondary = failure.Data["SecondaryErrors"] as Exception[] ?? [];
        Assert.AreEqual("handler 2", secondary.Single().Message);
        Assert.AreEqual(2, calls);
    }

    [TestMethod]
    public async Task AFinishedRunWithACancelledCallerTokenReportsCancellation()
    {
        using var source = new CancellationTokenSource();
        var plan = ApplicationLifecycle.Configure().Build();
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            plan.RunAsync(Helper, ["exit", "0"], cancellationToken: new CancellationToken(true)));
        var events = new List<LifecycleEvent>();
        await Assert.ThrowsAsync<OperationCanceledException>(() => plan.RunAsync(Helper, ["exit", "0"], test: async (id, token) =>
        {
            using (var app = Process.GetProcessById(id)) await app.WaitForExitAsync(token);
            source.Cancel();
        }, cancellationToken: source.Token, onEvent: events.Add));
        Assert.AreEqual("Exited", events[^1].State);
    }

    [TestMethod]
    public async Task DrainingAClosedStreamIsQuiet()
    {
        using var closed = new MemoryStream();
        closed.Dispose();
        await ProcessLauncher.DrainAsync(closed);
        await ProcessLauncher.DrainAsync(new ThrowingStream(new IOException("broken pipe")));
        await ProcessLauncher.DrainAsync(new ThrowingStream(new ObjectDisposedException("pipe")));
        await Assert.ThrowsExactlyAsync<FormatException>(() => ProcessLauncher.DrainAsync(new ThrowingStream(new FormatException("other"))));
    }

    private sealed class ThrowingStream(Exception failure) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw failure;
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => throw failure;
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
