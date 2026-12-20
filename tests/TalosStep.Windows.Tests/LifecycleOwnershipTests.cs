using System.Diagnostics;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Lifecycle;
using TalosStep.Tests;

namespace TalosStep.Integration;

/// <summary>
/// Who owns a process, how it is identified and how errors of one attempt are kept. These tests use real helper executables, so they
/// check what Windows reports and not what a stand-in would say.
/// </summary>
[TestClass]
public sealed class LifecycleOwnershipTests
{
    public TestContext TestContext { get; set; } = null!;

    private static string Helper => Fixture.Helper;

    private static int CurrentSession()
    {
        using var self = Process.GetCurrentProcess();
        return self.SessionId;
    }

    private static Process StartHelper(params string[] arguments)
    {
        var info = new ProcessStartInfo(Helper) { UseShellExecute = false, CreateNoWindow = true };
        foreach (string argument in arguments) info.ArgumentList.Add(argument);
        return Process.Start(info)!;
    }

    private static void Release(Process process)
    {
        if (!process.HasExited) process.Kill(true);
        process.WaitForExit();
        process.Dispose();
    }

    // ---- Identity ----

    [TestMethod]
    public async Task RunAsync_EveryEventOfAProcess_CarriesItsIdentityAndTheSessionOfTheAttempt()
    {
        var events = new List<LifecycleEvent>();
        var earliest = DateTimeOffset.UtcNow.AddSeconds(-5);
        var life = ApplicationLifecycle.Configure().BeforeLaunch(s => s.Start(Helper, "pause").WaitFor(TimeSpan.FromMilliseconds(300))).Build();
        await life.RunAsync(Helper, ["exit", "0"], cancellationToken: TestContext.CancellationToken, onEvent: events.Add);
        var latest = DateTimeOffset.UtcNow.AddSeconds(5);
        var own = events.Where(e => e.ProcessId != null).ToArray();
        Assert.AreEqual(4, own.Length);
        foreach (var item in own)
        {
            Assert.IsTrue(item.StartedAtUtc >= earliest && item.StartedAtUtc <= latest, item.Phase + " " + item.State + " has no creation time.");
            Assert.AreEqual(CurrentSession(), item.SessionId, item.Phase + " " + item.State);
        }
        var ready = events.Single(e => e.State == "Ready");
        var cleanup = events.Single(e => e.Phase == "Cleanup");
        Assert.AreEqual((ready.ProcessId, ready.StartedAtUtc), (cleanup.ProcessId, cleanup.StartedAtUtc), "The helper must keep one identity from start to release.");
        var started = events.Single(e => e.State == "Started");
        var exited = events.Single(e => e.Phase == "Application" && e.State == "Exited");
        Assert.AreEqual((started.ProcessId, started.StartedAtUtc), (exited.ProcessId, exited.StartedAtUtc));
        Assert.AreNotEqual(ready.ProcessId, started.ProcessId);
        Assert.AreEqual(1, events.Select(e => e.AttemptToken).Distinct().Count());
        Assert.IsFalse(string.IsNullOrEmpty(events[0].AttemptToken));
    }

    [TestMethod]
    public async Task RunAsync_AnExternalReadinessCondition_HasNoProcessIdentity()
    {
        var events = new List<LifecycleEvent>();
        var life = ApplicationLifecycle.Configure().BeforeLaunch(s => s.WaitUntil(() => true, TimeSpan.FromSeconds(5))).Build();
        await life.RunAsync(Helper, ["exit", "0"], cancellationToken: TestContext.CancellationToken, onEvent: events.Add);
        var ready = events.Single(e => e.State == "Ready");
        Assert.IsNull(ready.ProcessId);
        Assert.IsNull(ready.StartedAtUtc);
        Assert.IsNull(ready.SessionId);
    }

    [TestMethod]
    public async Task RunAsync_ACommandThatFails_ReportsTheIdentityOfTheCommandProcess()
    {
        var events = new List<LifecycleEvent>();
        var life = ApplicationLifecycle.Configure().BeforeLaunch(s => s.Run(Helper, "exit", "7")).Build();
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => life.RunAsync(Helper, ["exit", "0"],
            cancellationToken: TestContext.CancellationToken, onEvent: events.Add));
        var failed = events.Single();
        Assert.AreEqual(("Before", "InvalidOperationException", 7), (failed.Phase, failed.State, failed.ExitCode));
        Assert.IsNotNull(failed.ProcessId);
        Assert.IsNotNull(failed.StartedAtUtc);
    }

    [TestMethod]
    public void Matches_AProcessWithTheSameIdAndCreationTime_IsTrueAndAnyOtherIsFalse()
    {
        var process = StartHelper("pause");
        try
        {
            var identity = ProcessIdentity.Capture(process, 3);
            Assert.AreEqual(process.Id, identity.ProcessId);
            Assert.AreEqual(3, identity.SessionId);
            Assert.IsTrue(identity.Matches(process));
            Assert.IsFalse((identity with { StartedAtUtc = identity.StartedAtUtc.AddSeconds(1) }).Matches(process), "A process id reused later has another creation time.");
            Assert.IsFalse((identity with { StartedAtUtc = identity.StartedAtUtc.AddTicks(-1) }).Matches(process));
            Assert.IsFalse((identity with { ProcessId = process.Id + 1 }).Matches(process));
        }
        finally { Release(process); }
    }

    [TestMethod]
    public void Matches_AProcessThatWasNeverStarted_IsFalseAndDoesNotThrow()
    {
        var process = StartHelper("pause");
        try
        {
            var identity = ProcessIdentity.Capture(process, 1);
            using var never = new Process();
            Assert.IsFalse(identity.Matches(never));
        }
        finally { Release(process); }
    }

    [TestMethod]
    public void IsOwned_ForTheProcessThatWasStartedAndForAForgedIdentity_TellsThemApart()
    {
        var process = StartHelper("pause");
        try
        {
            var real = ProcessIdentity.Capture(process, 1);
            // The process is released by Release, so these wrappers are not disposed here.
            var owned = new OwnedProcess(process, real);
            Assert.IsTrue(owned.IsOwned);
            var forged = new OwnedProcess(process, real with { StartedAtUtc = real.StartedAtUtc.AddMinutes(-1) });
            Assert.IsFalse(forged.IsOwned);
        }
        finally { Release(process); }
    }

    // ---- Ending a process ----

    private static ProcessTerminator Terminator(List<int> signalled, TimeSpan? shutdown = null) =>
        new(shutdown ?? TimeSpan.FromSeconds(10), p => { signalled.Add(p.Id); p.Kill(true); }, (p, token) => p.WaitForExitAsync(token));

    [TestMethod]
    public async Task StopAsync_ForAProcessThatIsNotProvablyOwned_RefusesAndNeverSignalsIt()
    {
        var process = StartHelper("pause");
        try
        {
            var signalled = new List<int>();
            var real = ProcessIdentity.Capture(process, 1);
            var forged = new OwnedProcess(process, real with { StartedAtUtc = real.StartedAtUtc.AddMinutes(-1) });
            var failure = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => Terminator(signalled).StopAsync(forged));
            Assert.AreEqual("ProcessIdentityMismatch", failure.Message);
            Assert.AreEqual(0, signalled.Count, "No signal may reach a process that is not provably owned.");
            Assert.IsFalse(process.HasExited, "The foreign process must still be running.");
        }
        finally { Release(process); }
    }

    [TestMethod]
    public async Task StopAsync_ForAnOwnedProcessWithoutAWindow_EndsItByForceOnce()
    {
        var process = StartHelper("pause");
        var signalled = new List<int>();
        using var owned = new OwnedProcess(process, ProcessIdentity.Capture(process, 1));
        bool forced = await Terminator(signalled).StopAsync(owned);
        Assert.IsTrue(forced);
        CollectionAssert.AreEqual(new[] { process.Id }, signalled);
        Assert.IsTrue(process.HasExited);
    }

    [TestMethod]
    public async Task StopAsync_ForAProcessThatAlreadyExited_DoesNothingEvenWithAnIdentityThatNoLongerMatches()
    {
        var process = StartHelper("exit", "0");
        process.WaitForExit();
        var signalled = new List<int>();
        var real = ProcessIdentity.Capture(process, 1);
        using var owned = new OwnedProcess(process, real with { StartedAtUtc = real.StartedAtUtc.AddMinutes(-1) });
        Assert.IsFalse(await Terminator(signalled).StopAsync(owned));
        Assert.AreEqual(0, signalled.Count);
    }

    // ---- The same application twice ----

    [TestMethod]
    public async Task RunAsync_TheSameApplicationTwiceAtOnce_RejectsTheSecondBeforeAnyEffect()
    {
        string log = Path.GetTempFileName();
        try
        {
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var life = ApplicationLifecycle.Configure().BeforeLaunch(s => s.Run(Helper, "write", log, "setup")).Build();
            var first = life.RunAsync(Helper, ["pause"], async (_, token) =>
            {
                started.SetResult();
                await gate.Task.WaitAsync(token);
            }, TestContext.CancellationToken);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.CancellationToken);
            var rejected = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => life.RunAsync(Helper, ["exit", "0"],
                cancellationToken: TestContext.CancellationToken));
            Assert.AreEqual("ApplicationAlreadyRunning", rejected.Message);
            // The same file spelled in capitals is the same application on Windows.
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => life.RunAsync(Helper.ToUpperInvariant(), ["exit", "0"],
                cancellationToken: TestContext.CancellationToken));
            CollectionAssert.AreEqual(new[] { "setup" }, File.ReadAllLines(log), "The rejected runs must not run setup.");
            gate.SetResult();
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => first, "The helper was closed before it exited by itself.");
        }
        finally { File.Delete(log); }
    }

    [TestMethod]
    public async Task RunAsync_AfterAFailedRunAndAfterASuccessfulOne_TheSameApplicationCanRunAgain()
    {
        var life = ApplicationLifecycle.Configure().Build();
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => life.RunAsync(Helper, ["exit", "3"], cancellationToken: TestContext.CancellationToken));
        await life.RunAsync(Helper, ["exit", "0"], cancellationToken: TestContext.CancellationToken);
        await life.RunAsync(Helper, ["exit", "0"], cancellationToken: TestContext.CancellationToken);
    }

    [TestMethod]
    public async Task RunAsync_TheSamePlanForTwoDifferentApplicationsAtOnce_RunsBoth()
    {
        string copyFolder = Path.Combine(Path.GetTempPath(), "talos other app " + Guid.NewGuid().ToString("N"));
        CopyHelper(copyFolder);
        try
        {
            string other = Path.Combine(copyFolder, Path.GetFileName(Helper));
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var life = ApplicationLifecycle.Configure().Build();
            var first = life.RunAsync(Helper, ["exit", "0"], async (_, token) =>
            {
                started.SetResult();
                await gate.Task.WaitAsync(token);
            }, TestContext.CancellationToken);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.CancellationToken);
            await life.RunAsync(other, ["exit", "0"], cancellationToken: TestContext.CancellationToken);
            gate.SetResult();
            await first;
        }
        finally { Directory.Delete(copyFolder, true); }
    }

    // ---- Starting a process ----

    private static void CopyHelper(string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (string file in Directory.GetFiles(Path.GetDirectoryName(Helper)!))
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)));
    }

    [TestMethod]
    public async Task RunAsync_AnApplicationInAFolderWithSpaces_StartsInThatFolderWithEachArgumentWhole()
    {
        string folder = Path.Combine(Path.GetTempPath(), "talos step folder " + Guid.NewGuid().ToString("N"));
        CopyHelper(folder);
        string report = Path.Combine(folder, "report.txt");
        try
        {
            string app = Path.Combine(folder, Path.GetFileName(Helper));
            var events = new List<LifecycleEvent>();
            string[] arguments = ["describe", report, "two words", "a&b", "say \"hi\"", "unicode-Áé", ""];
            await ApplicationLifecycle.Configure().Build().RunAsync(app, arguments, cancellationToken: TestContext.CancellationToken, onEvent: events.Add);
            var lines = File.ReadAllLines(report);
            Assert.AreEqual("cwd=" + folder, lines[0]);
            Assert.AreEqual("id=" + events[0].AttemptToken, lines[1]);
            Assert.AreEqual("args=two words|a&b|say \"hi\"|unicode-Áé|", lines[2]);
        }
        finally { Directory.Delete(folder, true); }
    }

    [TestMethod]
    public async Task RunAsync_ASetupCommandAndADependency_ReceiveTheSameAttemptTokenAsTheApplication()
    {
        string folder = Path.Combine(Path.GetTempPath(), "talos token " + Guid.NewGuid().ToString("N"));
        CopyHelper(folder);
        try
        {
            string app = Path.Combine(folder, Path.GetFileName(Helper));
            string setup = Path.Combine(folder, "setup.txt");
            string target = Path.Combine(folder, "target.txt");
            var events = new List<LifecycleEvent>();
            var life = ApplicationLifecycle.Configure().BeforeLaunch(s => s.Run(app, "describe", setup)).Build();
            await life.RunAsync(app, ["describe", target], cancellationToken: TestContext.CancellationToken, onEvent: events.Add);
            string token = events[0].AttemptToken!;
            Assert.AreEqual("id=" + token, File.ReadAllLines(setup)[1]);
            Assert.AreEqual("id=" + token, File.ReadAllLines(target)[1]);
        }
        finally { Directory.Delete(folder, true); }
    }

    // ---- Several errors in one attempt ----

    [TestMethod]
    public async Task RunAsync_AFailedTestAndTwoFailingAfterExitCommands_KeepsTheTestFailureAndBothOthers()
    {
        var events = new List<LifecycleEvent>();
        var life = ApplicationLifecycle.Configure().AfterExit(a => a.Run(Helper, "exit", "6").Run(Helper, "exit", "7")).Build();
        var failure = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => life.RunAsync(Helper, ["pause"],
            (_, _) => Task.FromException(new InvalidOperationException("Primary")), TestContext.CancellationToken, events.Add));
        Assert.AreEqual("Primary", failure.Message);
        // The helper never exits by itself, so it is ended by force. That is the first of three later errors.
        var others = failure.Data["SecondaryErrors"] as Exception[] ?? [];
        Assert.AreEqual(3, others.Length);
        Assert.AreEqual("ApplicationForcedExit", others[0].Message);
        StringAssert.Contains(others[1].Message, "exit code 6");
        StringAssert.Contains(others[2].Message, "exit code 7");
        Assert.AreEqual(2, events.Count(e => e.Phase == "After"));
        CollectionAssert.AreEqual(new int?[] { 6, 7 }, events.Where(e => e.Phase == "After").Select(e => e.ExitCode).ToArray());
    }

    [TestMethod]
    public async Task RunAsync_AnEventHandlerThatThrows_NeverStopsTheRunAndIsReportedLast()
    {
        int calls = 0;
        var life = ApplicationLifecycle.Configure().AfterExit(a => a.Run(Helper, "exit", "0")).Build();
        var failure = await Assert.ThrowsExactlyAsync<FormatException>(() => life.RunAsync(Helper, ["exit", "0"],
            cancellationToken: TestContext.CancellationToken, onEvent: _ =>
            {
                calls++;
                throw new FormatException("handler " + calls);
            }));
        Assert.AreEqual("handler 1", failure.Message);
        Assert.AreEqual(3, calls, "Every event is still delivered after a handler fails.");
        Assert.AreEqual(2, ((failure.Data["SecondaryErrors"] as Exception[])?.Length ?? 0));
    }

    [TestMethod]
    public void Consolidate_TheFirstFailureAndLaterOnes_ReturnsTheFirstWithTheOthersAttached()
    {
        var ledger = new ErrorLedger();
        Assert.IsFalse(ledger.HasPrimary);
        var first = new InvalidOperationException("first");
        ledger.Record(first);
        ledger.Record(new IOException("second"));
        ledger.Record(new TimeoutException("third"));
        Assert.IsTrue(ledger.HasPrimary);
        var thrown = Expect.Succeeds(ledger.Consolidate)!;
        Assert.AreSame(first, thrown);
        CollectionAssert.AreEqual(new[] { "IOException", "TimeoutException" }, (thrown.Data["SecondaryErrors"] as Exception[])?.Select(e => e.GetType().Name).ToArray());
    }

    [TestMethod]
    public void Consolidate_WithOnlyLaterErrors_PromotesTheFirstOfThemAndKeepsTheRest()
    {
        var ledger = new ErrorLedger();
        ledger.AddSecondary(new IOException("handler"));
        ledger.AddSecondary(new TimeoutException("other"));
        Assert.IsFalse(ledger.HasPrimary, "An error that is only secondary is not the cause until nothing else exists.");
        var thrown = Expect.Succeeds(ledger.Consolidate)!;
        Assert.IsInstanceOfType<IOException>(thrown);
        CollectionAssert.AreEqual(new[] { "TimeoutException" }, (thrown.Data["SecondaryErrors"] as Exception[])?.Select(e => e.GetType().Name).ToArray());
    }

    [TestMethod]
    public void Consolidate_WithOneLaterErrorOnly_ReturnsItWithNothingAttached()
    {
        var ledger = new ErrorLedger();
        ledger.AddSecondary(new IOException("handler"));
        var thrown = Expect.Succeeds(ledger.Consolidate)!;
        Assert.AreEqual("handler", thrown?.Message);
        Assert.IsFalse(thrown!.Data.Contains("SecondaryErrors"));
    }

    [TestMethod]
    public void Consolidate_WithOneErrorOnly_AttachesNothing()
    {
        var ledger = new ErrorLedger();
        ledger.Record(new InvalidOperationException("alone"));
        var thrown = Expect.Succeeds(ledger.Consolidate)!;
        Assert.IsFalse(thrown!.Data.Contains("SecondaryErrors"));
    }

    [TestMethod]
    public void Consolidate_WithNoError_ReturnsNull()
    {
        Assert.IsNull(new ErrorLedger().Consolidate());
    }

    // ---- Checking every file before anything starts ----

    private static ProcessCommand Command(string path, params string[] arguments) => ProcessCommand.Create(path, arguments);

    private static SetupStep[] Steps(Func<SetupBuilder, SetupBuilder> configure)
    {
        var builder = new SetupBuilder();
        configure(builder);
        return [.. builder.Steps];
    }

    [TestMethod]
    public void Validate_AnExecutableTargetWithExecutableHelpers_NeedsNoInterpreter()
    {
        LaunchValidator.Validate(Command(Helper), Steps(s => s.Run(Helper, "exit", "0").Start(Helper, "pause").WaitFor(TimeSpan.FromSeconds(1))), [Command(Helper)], null);
    }

    [TestMethod]
    public void Validate_AScriptWithoutAnInterpreter_FailsWithTheReasonBeforeAnythingElse()
    {
        string script = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".sh");
        File.WriteAllText(script, "exit 0");
        try
        {
            var failure = Assert.ThrowsExactly<InvalidOperationException>(() =>
                LaunchValidator.Validate(Command(Helper), Steps(s => s.Run(script)), [], null));
            Assert.AreEqual("Call UseBash with an authorized interpreter before running .sh files.", failure.Message);
            Assert.ThrowsExactly<InvalidOperationException>(() => LaunchValidator.Validate(Command(Helper), [], [Command(script)], null));
        }
        finally { File.Delete(script); }
    }

    [TestMethod]
    public void Validate_AScriptWithAnInterpreterThatExists_Passes()
    {
        string script = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".sh");
        File.WriteAllText(script, "exit 0");
        try
        {
            // The helper stands in for an authorized interpreter. Only its existence and extension are checked here.
            LaunchValidator.Validate(Command(Helper), Steps(s => s.Run(script)), [Command(script)], Command(Helper));
        }
        finally { File.Delete(script); }
    }

    [TestMethod]
    public void Validate_AScriptWithAnInterpreterThatIsMissing_FailsBeforeLaunch()
    {
        string script = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".sh");
        File.WriteAllText(script, "exit 0");
        try
        {
            string missing = Path.Combine(Path.GetTempPath(), "no-such-shell-" + Guid.NewGuid().ToString("N") + ".exe");
            Assert.ThrowsExactly<FileNotFoundException>(() => LaunchValidator.Validate(Command(Helper), Steps(s => s.Run(script)), [], Command(missing)));
        }
        finally { File.Delete(script); }
    }

    [TestMethod]
    public void Validate_TheTargetItself_MustBeAnExistingExecutable()
    {
        string script = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".sh");
        File.WriteAllText(script, "exit 0");
        try
        {
            Assert.ThrowsExactly<ArgumentException>(() => LaunchValidator.Validate(Command(script), [], [], Command(Helper)));
            Assert.ThrowsExactly<FileNotFoundException>(() => LaunchValidator.Validate(Command(Path.Combine(Path.GetTempPath(), "missing-" + Guid.NewGuid().ToString("N") + ".exe")), [], [], null));
        }
        finally { File.Delete(script); }
    }

    [TestMethod]
    public void Validate_AMissingCleanupCommand_FailsBeforeLaunch()
    {
        string missing = Path.Combine(Path.GetTempPath(), "missing-" + Guid.NewGuid().ToString("N") + ".exe");
        Assert.ThrowsExactly<FileNotFoundException>(() => LaunchValidator.Validate(Command(Helper), [], [Command(missing)], null));
    }
}
