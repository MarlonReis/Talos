using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Core;
using TalosStep.Lifecycle;
using TalosStep.Tests;

namespace TalosStep.Integration;

/// <summary>
/// The evidence of a whole attempt on the real demo application: what is kept, what is dropped, what is reported when the evidence itself fails,
/// and what a reader can learn from the files without seeing a protected value.
/// </summary>
[TestClass]
public sealed class EvidenceExecutorTests
{
    public TestContext TestContext { get; set; } = null!;

    private static AttemptId Attempt() => new(Guid.NewGuid().ToString("N"), "evidence", 1);

    private static Settings Options() => new()
    {
        Application = Fixture.Demo, MainWindow = "XML Validator", ReadyControl = "#XmlPath",
        EvidenceDirectory = Fixture.Evidence, StepTimeoutMs = 1500, FinalizationTimeoutMs = 20000
    };

    private static Command Display(string selector) => new(Operation.Display, selector, null, [], new StepOrigin("Then", "Observe"));

    private static WindowsExecutor Executor(Settings settings, IFrameEncoder? encoder = null, IVideoVerifier? verifier = null,
        IEvidenceFiles? files = null, string[]? masks = null, ApplicationLifecycle? lifecycle = null) =>
        new(settings, [], false, lifecycle ?? ApplicationLifecycle.Configure().Build(), masks ?? [], TimeProvider.System)
        {
            Encoder = encoder ?? new FrameEncoder(),
            Verifier = verifier ?? new VideoVerifier(),
            Files = files ?? new PhysicalEvidenceFiles()
        };

    private static JsonDocument ManifestOf(RunResult result) => JsonDocument.Parse(File.ReadAllBytes(result.Manifest!));

    private static string[] FilesOf(RunResult result) => Directory.GetFileSystemEntries(Path.GetDirectoryName(result.Manifest)!).Select(Path.GetFileName).ToArray()!;

    private sealed class GarbageEncoder : IFrameEncoder
    {
        public Task EncodeAsync(IReadOnlyList<(TimeSpan At, string Path)> frames, TimeSpan end, string temporary, CancellationToken token) =>
            File.WriteAllBytesAsync(temporary, [1, 2, 3, 4, 5, 6, 7, 8], token);
    }

    private sealed class RejectingVerifier : IVideoVerifier
    {
        public Task VerifyAsync(string path, CancellationToken token) =>
            Task.FromException(new InfrastructureException("EvidenceUnavailable: invalid recording."));
    }

    // ---- A video is only complete when it was verified ----------------------------------------------------

    [TestMethod]
    public async Task Run_AnEncoderThatWritesAFileThatIsNotAVideo_NeverProducesACompletedRecording()
    {
        var settings = Options() with { Video = Recording.Always };
        var result = await Executor(settings, encoder: new GarbageEncoder()).ExecuteAsync(Attempt(), [Display("#Validate")], TestContext.CancellationToken);
        Assert.AreEqual(Outcome.InfrastructureError, result.Status);
        Assert.AreEqual("EvidenceUnavailable: invalid recording.", result.Error!.Message);
        Assert.IsNotNull(result.Error.InnerException, "The original reason is the inner cause.");
        CollectionAssert.Contains(result.Warnings.ToArray(), "EvidenceUnavailable");
        using var manifest = ManifestOf(result);
        Assert.AreEqual("Unavailable", manifest.RootElement.GetProperty("video").GetProperty("state").GetString());
        Assert.IsFalse(manifest.RootElement.GetProperty("video").TryGetProperty("file", out _));
        Assert.IsFalse(manifest.RootElement.GetProperty("files").EnumerateArray().Any(f => f.GetString() == "recording.mp4"));
        Assert.AreEqual(0, FilesOf(result).Count(f => f.EndsWith(".mp4", StringComparison.Ordinal)), "No video file is left, not even a temporary one.");
    }

    [TestMethod]
    public async Task Run_AnInvalidRecordingWithOptionalEvidence_StillLetsTheAttemptPassButNeverCallsTheVideoComplete()
    {
        var settings = Options() with { Video = Recording.Always, EvidenceRequired = false };
        var result = await Executor(settings, encoder: new GarbageEncoder()).ExecuteAsync(Attempt(), [Display("#Validate")], TestContext.CancellationToken);
        Assert.AreEqual(Outcome.Passed, result.Status);
        CollectionAssert.Contains(result.Warnings.ToArray(), "EvidenceUnavailable");
        using var manifest = ManifestOf(result);
        Assert.AreEqual("Unavailable", manifest.RootElement.GetProperty("video").GetProperty("state").GetString());
        Assert.AreEqual(0, FilesOf(result).Count(f => f.EndsWith(".mp4", StringComparison.Ordinal)));
    }

    [TestMethod]
    public async Task Run_AVerifierThatRejectsTheFile_DropsEvenAWellFormedRecording()
    {
        var settings = Options() with { Video = Recording.OnFailure };
        var result = await Executor(settings, verifier: new RejectingVerifier()).ExecuteAsync(Attempt(), [Display("Never shown")], TestContext.CancellationToken);
        Assert.AreEqual(Outcome.TimedOut, result.Status);
        Assert.IsInstanceOfType<TimeoutException>(result.Error, "The functional failure stays the primary cause.");
        var problems = EvidenceProblem.Attached(result.Error);
        Assert.AreEqual(1, problems.Count);
        Assert.AreEqual("EvidenceUnavailable: invalid recording.", problems[0].Message);
        using var manifest = ManifestOf(result);
        Assert.AreEqual("Unavailable", manifest.RootElement.GetProperty("video").GetProperty("state").GetString());
        Assert.AreEqual(0, FilesOf(result).Count(f => f.EndsWith(".mp4", StringComparison.Ordinal)));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task Run_AWholeAttemptWithEveryKindOfEvidence_NeverContinuesOnTheCaller(bool attach)
    {
        var settings = Options() with { Video = Recording.Always, ScreenshotOnFailure = true };
        var fixture = new Command(Operation.Fixture, "fixture", null, [], new StepOrigin("Given", "Wait"),
            async token => await Task.Delay(100, token).ConfigureAwait(false));
        var shot = new Command(Operation.Screenshot, "proof", null, [], new StepOrigin("Then", "Capture the proof"));
        using var running = attach ? System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Fixture.Demo) { UseShellExecute = false }) : null;
        try
        {
            if (running != null) Fixture.WaitForMainWindow(running, TimeSpan.FromSeconds(15));
            var executor = new WindowsExecutor(settings, [], attach, ApplicationLifecycle.Configure().Build(), [], TimeProvider.System);
            RunResult? result = null;
            int posts = await CallerContext.CountAllContinuationsAsync(async () =>
                result = await executor.ExecuteAsync(Attempt(), [fixture, shot, Display("#Validate")], TestContext.CancellationToken).ConfigureAwait(false));
            Assert.AreEqual(Outcome.Passed, result!.Status, result.Error?.ToString());
            Assert.AreEqual(0, posts);
        }
        finally { if (running is { HasExited: false }) running.Kill(true); }
    }

    // ---- Retention is decided after the whole attempt -----------------------------------------------------

    [TestMethod]
    public async Task Run_VideoOnFailure_DropsAPassingRecordingAndKeepsAVerifiedOneOnFailure()
    {
        var settings = Options() with { Video = Recording.OnFailure };
        var passed = await Executor(settings).ExecuteAsync(Attempt(), [Display("#Validate")], TestContext.CancellationToken);
        Assert.AreEqual(Outcome.Passed, passed.Status);
        using (var manifest = ManifestOf(passed)) Assert.AreEqual("Discarded", manifest.RootElement.GetProperty("video").GetProperty("state").GetString());
        CollectionAssert.AreEquivalent(new[] { "manifest.json", "steps.jsonl" }, FilesOf(passed));

        var failed = await Executor(settings).ExecuteAsync(Attempt(), [Display("Never shown")], TestContext.CancellationToken);
        Assert.AreEqual(Outcome.TimedOut, failed.Status);
        using (var manifest = ManifestOf(failed))
        {
            Assert.AreEqual("Retained", manifest.RootElement.GetProperty("video").GetProperty("state").GetString());
            Assert.AreEqual("recording.mp4", manifest.RootElement.GetProperty("video").GetProperty("file").GetString());
        }
        string video = Path.Combine(Path.GetDirectoryName(failed.Manifest)!, "recording.mp4");
        await Expect.SucceedsAsync(() => new VideoVerifier().VerifyAsync(video, TestContext.CancellationToken));
        TestContext.AddResultFile(video);
    }

    [TestMethod]
    public async Task Run_NoVideoRequested_NeverStartsARecorderAndNoStepHasAVideoOffset()
    {
        var result = await Executor(Options() with { Video = Recording.Off }).ExecuteAsync(Attempt(), [Display("#Validate")], TestContext.CancellationToken);
        using var manifest = ManifestOf(result);
        Assert.AreEqual("Disabled", manifest.RootElement.GetProperty("video").GetProperty("state").GetString());
        string steps = File.ReadAllText(Path.Combine(Path.GetDirectoryName(result.Manifest)!, "steps.jsonl"));
        Assert.IsFalse(steps.Contains("videoOffsetMs", StringComparison.Ordinal));
        CollectionAssert.AreEquivalent(new[] { "manifest.json", "steps.jsonl" }, FilesOf(result));
    }

    // ---- Finding the failing step ---------------------------------------------------------------------

    [TestMethod]
    public async Task Run_AFailingStep_CanBeFoundInTheStepLogAndTheVideoWithoutAnyProtectedValue()
    {
        string secret = "TOP-SECRET-" + Guid.NewGuid().ToString("N");
        var settings = Options() with { Video = Recording.OnFailure };
        var fill = new Command(Operation.Fill, "#XmlPath", secret, [], new StepOrigin("Given", "I type " + secret, @"C:\private\XmlValidation.feature", 15, 36, 21));
        var result = await Executor(settings).ExecuteAsync(Attempt(), [fill, Display("Never shown")], TestContext.CancellationToken);
        Assert.AreEqual(Outcome.TimedOut, result.Status);
        string folder = Path.GetDirectoryName(result.Manifest)!;
        var lines = File.ReadAllLines(Path.Combine(folder, "steps.jsonl")).Select(line => JsonDocument.Parse(line).RootElement).ToArray();
        Assert.AreEqual(2, lines.Length);
        var failing = lines.Single(line => line.GetProperty("state").GetString() != "Passed");
        Assert.AreEqual("TimeoutException", failing.GetProperty("state").GetString());
        Assert.AreEqual(2, failing.GetProperty("order").GetInt32());
        Assert.AreEqual("Display", failing.GetProperty("operation").GetString());
        Assert.AreEqual("Then", failing.GetProperty("origin").GetProperty("keyword").GetString());
        double[] offsets = lines.Select(line => line.GetProperty("videoOffsetMs").GetDouble()).ToArray();
        Assert.IsTrue(offsets[0] >= 0 && offsets[1] >= offsets[0], "The offsets locate each step in recording.mp4.");
        Assert.AreEqual("XmlValidation.feature", lines[0].GetProperty("origin").GetProperty("source").GetString());
        Assert.AreEqual(15, lines[0].GetProperty("origin").GetProperty("line").GetInt32());
        foreach (string path in Directory.GetFiles(folder))
            Assert.IsFalse(File.ReadAllBytes(path).AsSpan().IndexOf(System.Text.Encoding.UTF8.GetBytes(secret)) >= 0, Path.GetFileName(path));
    }

    // ---- A full disk ------------------------------------------------------------------------------------

    [TestMethod]
    public async Task Run_ADiskThatFillsWhileTheFailureScreenshotIsStored_KeepsTheTestFailureAndAddsTheDiskProblem()
    {
        var files = new SyntheticFiles { Capacity = 200 };
        var settings = Options() with { ScreenshotOnFailure = true };
        var result = await Executor(settings, files: files).ExecuteAsync(Attempt(), [Display("Never shown")], TestContext.CancellationToken);
        Assert.AreEqual(Outcome.TimedOut, result.Status);
        Assert.IsInstanceOfType<TimeoutException>(result.Error);
        CollectionAssert.Contains(result.Warnings.ToArray(), "EvidenceUnavailable");
        var problem = EvidenceProblem.Attached(result.Error).Single();
        Assert.AreEqual("EvidenceUnavailable: the disk is full.", problem.Message);
        Assert.IsInstanceOfType<IOException>(problem.InnerException);
        Assert.IsNull(result.Manifest, "A manifest is never published for files that do not exist.");
        Assert.IsFalse(files.Names.Any(name => name.EndsWith("failure.png", StringComparison.Ordinal) || name.EndsWith(".tmp", StringComparison.Ordinal)));
    }

    [TestMethod]
    public async Task Run_ADiskThatFillsAfterAPassingAttempt_FailsItOnlyWhenEvidenceIsRequired()
    {
        var required = await Executor(Options(), files: new SyntheticFiles { Capacity = 10 }).ExecuteAsync(Attempt(), [Display("#Validate")], TestContext.CancellationToken);
        Assert.AreEqual(Outcome.InfrastructureError, required.Status);
        Assert.AreEqual("EvidenceUnavailable: the disk is full.", required.Error!.Message);
        Assert.IsNull(required.Manifest);

        var optional = await Executor(Options() with { EvidenceRequired = false }, files: new SyntheticFiles { Capacity = 10 })
            .ExecuteAsync(Attempt(), [Display("#Validate")], TestContext.CancellationToken);
        Assert.AreEqual(Outcome.Passed, optional.Status);
        Assert.IsNull(optional.Error);
        CollectionAssert.Contains(optional.Warnings.ToArray(), "EvidenceUnavailable");
        Assert.IsNull(optional.Manifest);
    }

    [TestMethod]
    public async Task Run_AScreenshotStepOnAFullDisk_FailsWithTheStableCodeNotARawFileError()
    {
        var shot = new Command(Operation.Screenshot, "proof", null, [], new StepOrigin("Then", "Capture the proof"));
        var result = await Executor(Options(), files: new SyntheticFiles { Capacity = 50 }).ExecuteAsync(Attempt(), [shot], TestContext.CancellationToken);
        Assert.AreEqual(Outcome.InfrastructureError, result.Status);
        Assert.AreEqual("EvidenceUnavailable: the disk is full.", result.Error!.Message);
        Assert.AreEqual("InfrastructureException", result.Steps.Single().State);
    }

    [TestMethod]
    public async Task Run_NotEnoughFreeSpaceBeforeTheFirstAction_StopsBeforeAnyStepOrOptionallyContinuesWithAWarning()
    {
        var settings = Options() with { ScreenshotOnFailure = true };
        var required = await Executor(settings, files: new SyntheticFiles { Free = 1024 }).ExecuteAsync(Attempt(), [Display("#Validate")], TestContext.CancellationToken);
        Assert.AreEqual(Outcome.InfrastructureError, required.Status);
        Assert.AreEqual("EvidenceUnavailable: not enough disk space.", required.Error!.Message);
        Assert.AreEqual(0, required.Steps.Count, "No action was taken.");

        var optional = await Executor(settings with { EvidenceRequired = false }, files: new SyntheticFiles { Free = 1024 })
            .ExecuteAsync(Attempt(), [Display("#Validate")], TestContext.CancellationToken);
        Assert.AreEqual(Outcome.Passed, optional.Status);
        CollectionAssert.Contains(optional.Warnings.ToArray(), "EvidenceUnavailable");
    }

    [TestMethod]
    public async Task Run_AVideoNeedsMoreFreeSpaceThanAScreenshot()
    {
        long between = (EvidenceStore.ScreenshotSpace + EvidenceStore.VideoSpace) / 2;
        var screenshot = await Executor(Options() with { ScreenshotOnFailure = true }, files: new SyntheticFiles { Free = between })
            .ExecuteAsync(Attempt(), [Display("#Validate")], TestContext.CancellationToken);
        Assert.AreEqual(Outcome.Passed, screenshot.Status);
        var video = await Executor(Options() with { Video = Recording.OnFailure }, files: new SyntheticFiles { Free = between })
            .ExecuteAsync(Attempt(), [Display("#Validate")], TestContext.CancellationToken);
        Assert.AreEqual(Outcome.InfrastructureError, video.Status);
        Assert.AreEqual("EvidenceUnavailable: not enough disk space.", video.Error!.Message);
    }
}

/// <summary>Captures of a real window. They prove that the Windows parts work on the target host, not only the synthetic ones.</summary>
[TestClass]
public sealed class RealCaptureTests
{
    public TestContext TestContext { get; set; } = null!;

    [DllImport("user32.dll")] private static extern bool ShowWindow(nint window, int command);
    [DllImport("user32.dll")] private static extern bool MoveWindow(nint window, int x, int y, int width, int height, bool repaint);

    private sealed class Demo : IDisposable
    {
        internal Demo()
        {
            Process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Fixture.Demo) { UseShellExecute = false })!;
            Fixture.WaitForMainWindow(Process, TimeSpan.FromSeconds(15));
            Window = Process.MainWindowHandle;
            Thread.Sleep(500);
        }

        internal System.Diagnostics.Process Process { get; }
        internal nint Window { get; }

        public void Dispose()
        {
            if (!Process.HasExited) Process.Kill(true);
            Process.Dispose();
        }
    }

    private async Task<Frame> GrabAsync(Demo demo, params string[] declared)
    {
        using var worker = new MtaWorker();
        return await worker.InvokeAsync(() => WindowCapture.Grab(demo.Window, demo.Process.Id, declared, new BlackoutMasker()), TestContext.CancellationToken);
    }

    private Task<Frame> GrabbedAsync(Demo demo, params string[] declared) => Expect.SucceedsAsync(() => GrabAsync(demo, declared));

    [TestMethod]
    public async Task Grab_ARealWindow_GivesALegibleMaskedPng()
    {
        using var demo = new Demo();
        var frame = await GrabbedAsync(demo, "XmlPath");
        var png = Expect.Succeeds(() => new PngImageEncoder().Encode(frame));
        using var decoded = new Bitmap(new MemoryStream(png));
        Assert.AreEqual(frame.Width, decoded.Width);
        Assert.AreEqual(frame.Height, decoded.Height);
        var colors = new HashSet<int>();
        int black = 0, longestRun = 0;
        for (int y = 0; y < decoded.Height; y++)
        {
            int run = 0;
            for (int x = 0; x < decoded.Width; x++)
            {
                int argb = decoded.GetPixel(x, y).ToArgb();
                colors.Add(argb);
                run = argb == Color.Black.ToArgb() ? run + 1 : 0;
                if (run == 1) black++;
                longestRun = Math.Max(longestRun, run);
            }
        }
        Assert.IsTrue(colors.Count > 8, "The window shows text and controls, so the PNG cannot be flat.");
        Assert.IsTrue(longestRun >= 100, "The protected field is covered by one solid block.");
        Assert.IsTrue(black > 0);
        Assert.IsTrue(colors.Count(c => c != Color.Black.ToArgb()) > 4, "The rest of the window stays readable.");
        // The file stays in the results folder, because the test platform copies attachments after the test ends.
        string folder = Directory.CreateDirectory(TestContext.TestResultsDirectory ?? Path.GetTempPath()).FullName;
        string path = Path.Combine(folder, "talos-proof-" + Guid.NewGuid().ToString("N") + ".png");
        await File.WriteAllBytesAsync(path, png, TestContext.CancellationToken);
        TestContext.AddResultFile(path);
    }

    [TestMethod]
    public async Task Grab_AMinimizedClosedOrMissingMaskWindow_IsRefusedAndARestoredOneIsCaptured()
    {
        using var demo = new Demo();
        var first = await GrabbedAsync(demo);
        Assert.IsTrue(first.Width > 100);
        var missing = await Assert.ThrowsExactlyAsync<InfrastructureException>(() => GrabAsync(demo, "NoSuchField"));
        Assert.AreEqual("EvidenceUnavailable: protected element missing.", missing.Message);
        Assert.IsTrue(ShowWindow(demo.Window, 6));
        await Task.Delay(500, TestContext.CancellationToken);
        var minimized = await Assert.ThrowsExactlyAsync<InfrastructureException>(() => GrabAsync(demo));
        Assert.AreEqual("EvidenceUnavailable: invalid capture target.", minimized.Message);
        ShowWindow(demo.Window, 9);
        await Task.Delay(800, TestContext.CancellationToken);
        Assert.IsTrue((await GrabbedAsync(demo)).Width > 100);
        demo.Process.Kill(true);
        await demo.Process.WaitForExitAsync(TestContext.CancellationToken);
        var closed = await Assert.ThrowsExactlyAsync<InfrastructureException>(() => GrabAsync(demo));
        Assert.AreEqual("EvidenceUnavailable: invalid capture target.", closed.Message);
    }

    private static async Task Until(WindowDriver driver, Command command, CancellationToken token)
    {
        for (int attempt = 0; attempt < 40; attempt++)
        {
            if (await Expect.SucceedsAsync(() => driver.TryAsync(command, token).AsTask()) == Probe.Complete) return;
            await Task.Delay(100, token);
        }
        Assert.Fail("The command never completed.");
    }

    [TestMethod]
    public async Task CaptureAsync_ADialogWithItsOwnHandle_IsCapturedWhileOpenAndTheMainWindowTakesOverAfterItCloses()
    {
        using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Fixture.Demo, "--registration") { UseShellExecute = false })!;
        try
        {
            Fixture.WaitForMainWindow(process, TimeSpan.FromSeconds(15));
            var settings = new Settings { Application = Fixture.Demo, MainWindow = "Registration", OpenTimeoutMs = 15000, PollMs = 100 };
            using var driver = new WindowDriver(settings, process.Id);
            await Expect.SucceedsAsync(() => driver.OpenAsync(TimeProvider.System, TestContext.CancellationToken));
            var origin = new StepOrigin("When", "Save the address");
            Task<Frame> Grab() => Expect.SucceedsAsync(() => driver.CaptureAsync((handle, owner) => WindowCapture.Grab(handle, owner, [], new BlackoutMasker()), TestContext.CancellationToken));
            var main = await Grab();
            await Until(driver, new(Operation.Click, "Save", null, [new Scope("Address", false)], origin), TestContext.CancellationToken);
            await Until(driver, new(Operation.Display, "Yes", null, [new Scope("Confirmation", true)], origin), TestContext.CancellationToken);
            var dialog = await Grab();
            Assert.IsTrue(dialog.Width < main.Width && dialog.Height < main.Height, "The dialog is captured on its own, not as part of its owner.");
            await Until(driver, new(Operation.Click, "Yes", null, [new Scope("Confirmation", true)], origin), TestContext.CancellationToken);
            await Task.Delay(500, TestContext.CancellationToken);
            var after = await Grab();
            Assert.AreEqual(main.Width, after.Width);
            Assert.AreEqual(main.Height, after.Height);
        }
        finally
        {
            if (!process.HasExited) process.Kill(true);
        }
    }

    [TestMethod]
    public async Task Grab_AResizedWindow_ProducesAFrameOfTheNewSize()
    {
        using var demo = new Demo();
        var before = await GrabbedAsync(demo);
        Assert.IsTrue(MoveWindow(demo.Window, 50, 50, before.Width + 120, before.Height + 80, true));
        await Task.Delay(800, TestContext.CancellationToken);
        var after = await GrabbedAsync(demo);
        Assert.IsTrue(after.Width > before.Width && after.Height > before.Height);
    }

    [TestMethod]
    public async Task Grab_AWindowOfAnotherProcess_IsNeverCapturedForTheWrongOwner()
    {
        using var demo = new Demo();
        using var worker = new MtaWorker();
        var failure = await Assert.ThrowsExactlyAsync<InfrastructureException>(() =>
            worker.InvokeAsync(() => WindowCapture.Grab(demo.Window, Environment.ProcessId, [], new BlackoutMasker()), TestContext.CancellationToken));
        Assert.AreEqual("EvidenceUnavailable: invalid capture target.", failure.Message);
    }
}
