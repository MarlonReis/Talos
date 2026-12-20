using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Core;
using TalosStep.Lifecycle;

namespace TalosStep.Integration;

[TestClass]
public sealed class ExecutorFaultTests
{
    public TestContext TestContext { get; set; } = null!;

    private static AttemptId Attempt(string name = "fault") => new(Guid.NewGuid().ToString("N"), name, 1);
    private static string FolderOf(AttemptId id) => Path.GetFullPath(Path.Combine(Fixture.Evidence, id.ToString()));

    private static Settings Options() => new()
    {
        Application = Fixture.Demo, MainWindow = "XML Validator", ReadyControl = "#XmlPath",
        EvidenceDirectory = Fixture.Evidence, StepTimeoutMs = 1500, FinalizationTimeoutMs = 20000
    };

    private static Command Display(string selector) => new(Operation.Display, selector, null, [], new StepOrigin("Then", "Observe"));
    private static Command Fixture_(Func<CancellationToken, Task> action) =>
        new(Operation.Fixture, "fixture", null, [], new StepOrigin("Given", "Prepare"), action);

    private static WindowsExecutor Executor(Settings settings, ApplicationLifecycle? lifecycle = null, string[]? masks = null,
        TimeProvider? clock = null) =>
        new(settings, [], false, lifecycle ?? ApplicationLifecycle.Configure().Build(), masks ?? [], clock ?? TimeProvider.System);

    /// <summary>Runs an action when the Nth timer is disposed. The system clock otherwise keeps normal behavior.</summary>
    private sealed class HookedClock(int disposeNumber, Action action) : TimeProvider
    {
        private int _created;
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            int number = Interlocked.Increment(ref _created);
            return new Hooked(System.CreateTimer(callback, state, dueTime, period), number == disposeNumber ? action : null);
        }

        private sealed class Hooked(ITimer inner, Action? onDispose) : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => inner.Change(dueTime, period);
            public void Dispose() { inner.Dispose(); onDispose?.Invoke(); }
            public async ValueTask DisposeAsync() { await inner.DisposeAsync(); onDispose?.Invoke(); }
        }
    }

    [TestMethod]
    public async Task CancellationRightAfterTheWindowOpensStopsBeforeAnyEvidenceIsCaptured()
    {
        using var source = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);
        // Timer 1 is the attempt deadline. Timer 2 is the open deadline, released as soon as the window is ready.
        var clock = new HookedClock(2, source.Cancel);
        var settings = Options() with { ScreenshotOnFailure = true };
        var result = await Executor(settings, clock: clock).ExecuteAsync(Attempt(), [Display("#Validate")], source.Token);
        Assert.AreEqual(Outcome.Cancelled, result.Status);
        Assert.IsInstanceOfType<OperationCanceledException>(result.Error);
        Assert.AreEqual(0, result.Steps.Count);
        Assert.AreEqual(0, result.Warnings.Count, "A cancelled preflight is not a media problem.");
    }

    [TestMethod]
    public async Task OptionalEvidenceLetsTheRunPassWhenMediaCannotBeProduced()
    {
        var settings = Options() with { EvidenceRequired = false, ScreenshotOnFailure = true };
        var result = await Executor(settings, masks: ["AbsentField"]).ExecuteAsync(Attempt(), [Display("#Validate")], TestContext.CancellationToken);
        Assert.AreEqual(Outcome.Passed, result.Status);
        Assert.IsNull(result.Error);
        CollectionAssert.Contains(result.Warnings.ToArray(), "EvidenceUnavailable");
        Assert.AreEqual(1, result.Warnings.Count(w => w == "EvidenceUnavailable"), "A passing run reports the problem once.");
        Assert.IsNotNull(result.Manifest);
    }

    [TestMethod]
    public async Task AFailingRunWithOptionalEvidenceStillReportsTheTestFailureFirst()
    {
        var settings = Options() with { EvidenceRequired = false, ScreenshotOnFailure = true };
        var result = await Executor(settings, masks: ["AbsentField"]).ExecuteAsync(Attempt(), [Display("Never shown")], TestContext.CancellationToken);
        Assert.AreEqual(Outcome.TimedOut, result.Status);
        Assert.IsInstanceOfType<TimeoutException>(result.Error);
        CollectionAssert.Contains(result.Warnings.ToArray(), "EvidenceUnavailable");
        Assert.IsFalse(File.Exists(Path.Combine(Path.GetDirectoryName(result.Manifest)!, "failure.png")));
        Assert.IsTrue(File.ReadAllText(result.Manifest!).Contains("FailureScreenshotUnavailable", StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task AnExistingAttemptFolderIsNeverReused()
    {
        var id = Attempt();
        Directory.CreateDirectory(FolderOf(id));
        var result = await Executor(Options()).ExecuteAsync(id, [Display("#Validate")], TestContext.CancellationToken);
        Assert.AreEqual(Outcome.InfrastructureError, result.Status);
        Assert.AreEqual("The attempt folder already exists.", result.Error!.Message);
        Assert.IsNull(result.Manifest);
        Assert.AreEqual(0, result.Steps.Count);
        Assert.AreEqual(0, Directory.GetFileSystemEntries(FolderOf(id)).Length, "The existing folder is left as it was.");
    }

    [TestMethod]
    public async Task SecondaryLifecycleErrorsBecomeWarningsOfTheRun()
    {
        var lifecycle = ApplicationLifecycle.Configure()
            .AfterExit(a => a.Run(Fixture.Helper, "exit", "7").Run(Fixture.Helper, "exit", "8")).Build();
        var result = await Executor(Options(), lifecycle).ExecuteAsync(Attempt(), [Display("#Validate")], TestContext.CancellationToken);
        Assert.AreEqual(Outcome.Failed, result.Status);
        Assert.AreEqual("CommandFailed (exit code 7).", result.Error!.Message);
        CollectionAssert.AreEqual(new[] { "InvalidOperationException" }, result.Warnings.ToArray());
        Assert.AreEqual(1, result.Steps.Count);
    }

    [TestMethod]
    public async Task TheAttemptDeadlineIsReportedAsATimeoutNotAsCancellation()
    {
        var settings = Options() with { AttemptTimeoutMs = 1500, StepTimeoutMs = 30000 };
        var result = await Executor(settings).ExecuteAsync(Attempt(), [Display("Never shown")], TestContext.CancellationToken);
        Assert.AreEqual(Outcome.TimedOut, result.Status);
        Assert.IsInstanceOfType<TimeoutException>(result.Error);
        Assert.AreEqual("Attempt deadline exceeded.", result.Error.Message);
        Assert.IsInstanceOfType<OperationCanceledException>(result.Error.InnerException);
    }

    [TestMethod]
    public async Task CallerCancellationStaysCancellation()
    {
        using var source = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);
        source.CancelAfter(800);
        var settings = Options() with { StepTimeoutMs = 30000 };
        var result = await Executor(settings).ExecuteAsync(Attempt(), [Display("Never shown")], source.Token);
        Assert.AreEqual(Outcome.Cancelled, result.Status);
        Assert.IsInstanceOfType<OperationCanceledException>(result.Error);
        Assert.IsNotInstanceOfType<TimeoutException>(result.Error);
    }

    [TestMethod]
    public async Task VideoOnFailureKeepsTheRecordingOnlyWhenTheRunFails()
    {
        var settings = Options() with { Video = Recording.OnFailure };
        var passed = await Executor(settings).ExecuteAsync(Attempt(), [Display("#Validate")], TestContext.CancellationToken);
        Assert.AreEqual(Outcome.Passed, passed.Status);
        Assert.AreEqual(0, Directory.GetFiles(Path.GetDirectoryName(passed.Manifest)!, "*.mp4").Length);
        Assert.IsFalse(Directory.Exists(Path.Combine(Path.GetDirectoryName(passed.Manifest)!, ".frames")));
        var failed = await Executor(settings).ExecuteAsync(Attempt(), [Display("Never shown")], TestContext.CancellationToken);
        Assert.AreEqual(Outcome.TimedOut, failed.Status);
        string video = Path.Combine(Path.GetDirectoryName(failed.Manifest)!, "recording.mp4");
        Assert.IsTrue(new FileInfo(video).Length > 1000);
        TestContext.AddResultFile(video);
    }

    [TestMethod]
    public async Task AlwaysRecordingKeepsTheVideoOfAPassingRun()
    {
        var settings = Options() with { Video = Recording.Always };
        var result = await Executor(settings).ExecuteAsync(Attempt(), [Display("#Validate")], TestContext.CancellationToken);
        Assert.AreEqual(Outcome.Passed, result.Status, result.Error?.GetType().Name + ": " + result.Error?.Message + " " + string.Join("|", result.Warnings));
        Assert.IsTrue(new FileInfo(Path.Combine(Path.GetDirectoryName(result.Manifest)!, "recording.mp4")).Length > 1000);
        Assert.IsTrue(File.ReadAllText(result.Manifest!).Contains("recording.mp4", StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task AnUnusableTemporaryPathIsReportedAndDoesNotHideTheOutcome()
    {
        var id = Attempt();
        string folder = FolderOf(id);
        // A directory where the temporary video file would be makes every delete of that name fail.
        var result = await Executor(Options()).ExecuteAsync(id,
            [Fixture_(_ => { Directory.CreateDirectory(Path.Combine(folder, ".pending.mp4")); return Task.CompletedTask; }), Display("#Validate")],
            TestContext.CancellationToken);
        try
        {
            Assert.AreEqual(Outcome.Failed, result.Status);
            Assert.IsInstanceOfType<UnauthorizedAccessException>(result.Error);
            CollectionAssert.Contains(result.Warnings.ToArray(), nameof(UnauthorizedAccessException));
            Assert.IsNull(result.Manifest, "Nothing is published after the cleanup failed.");
        }
        finally { Directory.Delete(folder, true); }
    }

    [TestMethod]
    public async Task APublishFailureIsReportedWithoutALostManifestClaim()
    {
        var id = Attempt();
        string folder = FolderOf(id);
        var result = await Executor(Options()).ExecuteAsync(id,
            [Fixture_(_ => { Directory.CreateDirectory(Path.Combine(folder, "manifest.json")); return Task.CompletedTask; }), Display("#Validate")],
            TestContext.CancellationToken);
        try
        {
            Assert.AreNotEqual(Outcome.Passed, result.Status);
            Assert.IsNotNull(result.Error);
            Assert.IsNull(result.Manifest);
            Assert.IsTrue(File.Exists(Path.Combine(folder, "steps.jsonl")));
        }
        finally { Directory.Delete(folder, true); }
    }
}
