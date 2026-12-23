using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Core;
using TalosStep.Lifecycle;
using TalosStep.Tests;
using TalosStep.MSTest;

namespace TalosStep.Integration;

/// <summary>The parts of the evidence pipeline that need no desktop: frames, masks, retention, storage, reports and problems.</summary>
[TestClass]
public sealed class EvidencePipelineTests
{
    public TestContext TestContext { get; set; } = null!;

    private static void Paint(Frame frame, Rectangle region, Color color)
    {
        for (int y = region.Top; y < region.Bottom; y++)
            for (int x = region.Left; x < region.Right; x++)
            {
                int at = (y * frame.Width + x) * 4;
                (frame.Bgra[at], frame.Bgra[at + 1], frame.Bgra[at + 2]) = (color.B, color.G, color.R);
            }
    }

    // ---- Frames and masks --------------------------------------------------------------------------

    [TestMethod]
    [DataRow(0, 2, 0)]
    [DataRow(2, 0, 0)]
    [DataRow(2, 2, 15)]
    [DataRow(2, 2, 17)]
    [DataRow(-1, 2, 8)]
    public void Frame_AWrongSizeOrBuffer_IsRefused(int width, int height, int length)
    {
        var failure = Assert.ThrowsExactly<InvalidOperationException>(() => new Frame(width, height, new byte[length]));
        Assert.AreEqual("EvidenceUnavailable: invalid frame.", failure.Message);
    }

    [TestMethod]
    [DataRow(0, 0, 0)]
    [DataRow(1, 0, 4)]
    [DataRow(0, 1, 8)]
    [DataRow(1, 1, 12)]
    public void Pixel_AtAnyPosition_IsReadFromItsOwnFourBytes(int x, int y, int first)
    {
        var frame = new Frame(2, 2, [.. Enumerable.Range(0, 16).Select(i => (byte)i)]);
        Assert.AreEqual(Color.FromArgb(first + 3, first + 2, first + 1, first).ToArgb(), Expect.Succeeds(() => frame.Pixel(x, y).ToArgb()));
    }

    [TestMethod]
    public void Frame_OfASinglePixel_IsAccepted() =>
        Assert.AreEqual((1, 1), Expect.Succeeds(() => (new Frame(1, 1, new byte[4]).Width, new Frame(1, 1, new byte[4]).Height)));

    [TestMethod]
    public void Solid_FillsEveryPixelWithTheColorAndFullOpacity()
    {
        var frame = Frame.Solid(3, 2, Color.FromArgb(10, 20, 30));
        Assert.AreEqual(24, frame.Bgra.Length);
        for (int y = 0; y < 2; y++)
            for (int x = 0; x < 3; x++)
                Assert.AreEqual(Color.FromArgb(255, 10, 20, 30).ToArgb(), frame.Pixel(x, y).ToArgb());
    }

    [TestMethod]
    public void Mask_ARegionPartlyOutsideTheFrame_IsClippedAndNeverWrapsToTheNextRow()
    {
        var frame = Frame.Solid(10, 6, Color.White);
        Expect.Succeeds(() => new BlackoutMasker().Mask(frame, [new Rectangle(7, 2, 6, 3), new Rectangle(-3, 0, 5, 1)]));
        for (int y = 0; y < 6; y++)
            for (int x = 0; x < 10; x++)
            {
                bool masked = (x >= 7 && y is >= 2 and <= 4) || (x <= 1 && y == 0);
                Assert.AreEqual((masked ? Color.Black : Color.White).ToArgb(), frame.Pixel(x, y).ToArgb(), $"pixel {x},{y}");
            }
    }

    [TestMethod]
    public void LooksSensitive_EachSignalAloneMarksAControlAndAPlainControlIsLeftVisible()
    {
        var plain = System.Windows.Automation.ControlType.Button;
        Assert.IsFalse(CaptureRules.LooksSensitive(false, "Validate", "Validate", plain));
        Assert.IsTrue(CaptureRules.LooksSensitive(true, "Validate", "Validate", plain), "A password box.");
        Assert.IsTrue(CaptureRules.LooksSensitive(false, "TaxCpf", "Validate", plain), "A sensitive automation ID.");
        Assert.IsTrue(CaptureRules.LooksSensitive(false, "Validate", "Enter your Password", plain), "A sensitive name.");
        Assert.IsTrue(CaptureRules.LooksSensitive(false, "Validate", "Validate", System.Windows.Automation.ControlType.Edit), "Any edit box.");
        Assert.IsTrue(CaptureRules.LooksSensitive(false, "Validate", "Validate", System.Windows.Automation.ControlType.Document), "Any document.");
        Assert.IsTrue(CaptureRules.LooksSensitive(false, "Validate", "Taxpayer 123.456.789-09", plain), "A number shaped like a taxpayer ID.");
        Assert.IsFalse(CaptureRules.LooksSensitive(false, "Total", "Total 123", System.Windows.Automation.ControlType.Text));
    }

    [TestMethod]
    public void Mask_AFrame_IsMaskedInPlaceAndTheSameFrameIsReturned()
    {
        var frame = Frame.Solid(4, 4, Color.White);
        Assert.AreSame(frame, Expect.Succeeds(() => new BlackoutMasker().Mask(frame, [new Rectangle(0, 0, 1, 1)])));
        Assert.AreEqual(Color.Black.ToArgb(), frame.Pixel(0, 0).ToArgb());
    }

    [TestMethod]
    public void Grab_AProtectedFieldThatMovesBetweenFrames_NeverLeavesItsValueInAnyFrame()
    {
        var secret = Color.FromArgb(200, 10, 30);
        int captured = 0;
        Rectangle Field(int frame) => new(4 + frame * 3, 6, 20, 8);
        var window = new SyntheticWindow
        {
            // Each grab measures twice, once before and once after. Both measurements of one frame place the field in the same spot.
            OnMeasure = index => new WindowSnapshot(new Rectangle(0, 0, 120, 40), [Field(index / 2)]),
            OnGrab = size =>
            {
                var frame = Frame.Solid(size.Width, size.Height, Color.White);
                Paint(frame, Field(captured++), secret);
                return frame;
            }
        };
        var grabber = new FrameGrabber(window, window, new BlackoutMasker());
        for (int number = 0; number < 12; number++)
        {
            var frame = grabber.Grab();
            for (int y = 0; y < frame.Height; y++)
                for (int x = 0; x < frame.Width; x++)
                    Assert.AreNotEqual(secret.ToArgb(), frame.Pixel(x, y).ToArgb(), $"frame {number} pixel {x},{y}");
            Assert.AreEqual(Color.Black.ToArgb(), frame.Pixel(Field(number).X + 10, 10).ToArgb(), "The mask follows the field.");
        }
        Assert.AreEqual(12, window.Grabs);
    }

    [TestMethod]
    public void Grab_ATargetThatRefuses_NeverReadsPixels()
    {
        var window = new SyntheticWindow { OnMeasure = _ => throw new InfrastructureException("EvidenceUnavailable: invalid capture target.") };
        Assert.ThrowsExactly<InfrastructureException>(() => new FrameGrabber(window, window, new BlackoutMasker()).Grab());
        Assert.AreEqual(0, window.Grabs);
    }

    [TestMethod]
    public void Grab_AMaskThatCannotBePlaced_ProducesNoFrame()
    {
        var window = new SyntheticWindow { OnMeasure = _ => new WindowSnapshot(new Rectangle(0, 0, 40, 20), [new Rectangle(100, 100, 5, 5)]) };
        var failure = Assert.ThrowsExactly<InfrastructureException>(() => new FrameGrabber(window, window, new BlackoutMasker()).Grab());
        Assert.AreEqual("EvidenceUnavailable: invalid mask.", failure.Message);
    }

    [TestMethod]
    public void Encode_AFrame_GivesAPngThatDecodesToTheSamePixels()
    {
        var frame = Frame.Solid(16, 8, Color.White);
        for (int x = 0; x < 16; x++) Paint(frame, new Rectangle(x, 0, 1, 8), Color.FromArgb(x * 15, 255 - x * 15, 40));
        new BlackoutMasker().Mask(frame, [new Rectangle(2, 2, 4, 3)]);
        var png = new PngImageEncoder().Encode(frame);
        CollectionAssert.AreEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, png.Take(8).ToArray());
        using var decoded = new Bitmap(new MemoryStream(png));
        Assert.AreEqual(16, decoded.Width);
        Assert.AreEqual(8, decoded.Height);
        for (int y = 0; y < 8; y++)
            for (int x = 0; x < 16; x++)
                Assert.AreEqual(frame.Pixel(x, y).ToArgb(), decoded.GetPixel(x, y).ToArgb(), $"pixel {x},{y}");
    }

    // ---- Retention ---------------------------------------------------------------------------------

    [TestMethod]
    [DataRow(true, Recording.Off, true, true, false, true, false)]
    [DataRow(true, Recording.Off, false, true, false, false, false)]
    [DataRow(true, Recording.Off, true, false, false, false, false)]
    [DataRow(false, Recording.Off, true, true, false, false, false)]
    [DataRow(false, Recording.OnFailure, true, true, true, false, true)]
    [DataRow(false, Recording.OnFailure, false, true, true, false, false)]
    [DataRow(false, Recording.OnFailure, true, true, false, false, false)]
    [DataRow(false, Recording.Always, false, true, true, false, true)]
    [DataRow(false, Recording.Always, true, true, true, false, true)]
    [DataRow(false, Recording.Always, true, true, false, false, false)]
    [DataRow(true, Recording.Always, true, true, true, true, true)]
    public void Decide_OutcomeAndWhatExists_DecideWhatIsKept(bool shotOnFailure, Recording video, bool failed, bool captured, bool verified,
        bool expectedShot, bool expectedVideo)
    {
        var kept = RetentionPolicy.Decide(shotOnFailure, video, failed, captured, verified);
        Assert.AreEqual(expectedShot, kept.FailureScreenshot);
        Assert.AreEqual(expectedVideo, kept.Video);
    }

    [TestMethod]
    [DataRow(Recording.Off, false, false, "Disabled")]
    [DataRow(Recording.Off, true, true, "Disabled")]
    [DataRow(Recording.OnFailure, false, false, "Unavailable")]
    [DataRow(Recording.Always, false, true, "Unavailable")]
    [DataRow(Recording.OnFailure, true, false, "Discarded")]
    [DataRow(Recording.OnFailure, true, true, "Retained")]
    [DataRow(Recording.Always, true, true, "Retained")]
    public void StateOf_AVideo_IsRetainedOnlyWhenItWasVerifiedAndKept(Recording video, bool verified, bool kept, string expected) =>
        Assert.AreEqual(expected, RetentionPolicy.StateOf(video, verified, kept).ToString());

    // ---- Storage ----------------------------------------------------------------------------------

    private static EvidenceStore Store(SyntheticFiles files) => new(@"C:\evidence\run\case\attempt-01", files);

    [TestMethod]
    public void Create_ThenCreateAgain_RefusesToReuseAFolder()
    {
        var files = new SyntheticFiles();
        var store = Store(files);
        Expect.Succeeds(() =>
        {
            store.Create();
            return true;
        });
        var failure = Assert.ThrowsExactly<IOException>(store.Create);
        Assert.AreEqual("The attempt folder already exists.", failure.Message);
        Assert.AreEqual(1, files.Calls.Count(c => c.StartsWith("create ", StringComparison.Ordinal)));
    }

    [TestMethod]
    [DataRow(100L, 100L, true)]
    [DataRow(100L, 99L, true)]
    [DataRow(99L, 100L, false)]
    [DataRow(0L, 1L, false)]
    public void EnsureSpace_NeedsAtLeastTheRequiredBytes(long free, long required, bool enough)
    {
        var store = Store(new SyntheticFiles { Free = free });
        if (enough)
        {
            Expect.Succeeds(() =>
            {
                store.EnsureSpace(required);
                return true;
            });
            return;
        }
        var failure = Assert.ThrowsExactly<InfrastructureException>(() => store.EnsureSpace(required));
        Assert.AreEqual("EvidenceUnavailable: not enough disk space.", failure.Message);
    }

    [TestMethod]
    public void Constants_TheRoomForAScreenshotAndAVideo_IsTheDocumentedOne()
    {
        long[] needs = [EvidenceStore.ScreenshotSpace, EvidenceStore.VideoSpace];
        CollectionAssert.AreEqual(new[] { 33554432L, 268435456L }, needs, "32 MiB and 256 MiB.");
    }

    [TestMethod]
    public void Publish_WritesATemporaryFileMovesItAndLeavesNothingBehind()
    {
        var files = new SyntheticFiles();
        var store = Store(files);
        store.Publish("failure.png", [1, 2, 3]);
        CollectionAssert.AreEqual(new[] { store.PathOf("failure.png") }, files.Names.ToArray());
        CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, files.Read(store.PathOf("failure.png")));
        Assert.AreEqual("write", files.Calls[0].Split(' ')[0]);
        StringAssert.EndsWith(files.Calls[0], ".tmp");
        Assert.AreEqual("move failure.png", files.Calls[1]);
        StringAssert.EndsWith(files.Calls[2], ".tmp");
    }

    [TestMethod]
    public void Publish_AFullDisk_LeavesNoTemporaryFileAndNoPublishedFile()
    {
        var files = new SyntheticFiles { Capacity = 2 };
        var failure = Assert.ThrowsExactly<IOException>(() => Store(files).Publish("steps.jsonl", [1, 2, 3]));
        Assert.IsTrue(EvidenceProblem.IsDiskFull(failure));
        Assert.AreEqual(0, files.Names.Count);
    }

    [TestMethod]
    public void Publish_AMoveThatFails_RemovesTheTemporaryFileAndNeverShowsTheFinalName()
    {
        var files = new SyntheticFiles { FailMove = _ => true };
        var store = Store(files);
        Assert.ThrowsExactly<IOException>(() => store.Publish("manifest.json", [1]));
        Assert.AreEqual(0, files.Names.Count);
    }

    [TestMethod]
    public void Promote_AndDiscard_MoveAndRemoveByName()
    {
        var files = new SyntheticFiles();
        var store = Store(files);
        files.WriteAllBytes(store.PathOf(".pending.mp4"), [9]);
        store.Promote(store.PathOf(".pending.mp4"), "recording.mp4");
        CollectionAssert.AreEqual(new[] { store.PathOf("recording.mp4") }, files.Names.ToArray());
        store.Discard(store.PathOf("recording.mp4"));
        Assert.AreEqual(0, files.Names.Count);
    }

    [TestMethod]
    public void PhysicalFiles_RealFolder_ReportsFreeSpaceAndCreatesAndMovesFiles()
    {
        var physical = new PhysicalEvidenceFiles();
        string folder = Directory.CreateTempSubdirectory("Talos-store-").FullName;
        try
        {
            Assert.IsTrue(physical.FreeSpace(folder) > 0);
            var store = new EvidenceStore(Path.Combine(folder, "attempt"), physical);
            store.Create();
            store.Publish("a.json", [1, 2]);
            Assert.AreEqual(2, new FileInfo(store.PathOf("a.json")).Length);
            Assert.AreEqual(1, Directory.GetFiles(store.Folder).Length, "Only the final name remains.");
            string absent = Path.Combine(folder, "absent", "deeper");
            System.Runtime.InteropServices.Marshal.SetLastPInvokeError(0);
            var failure = Assert.ThrowsExactly<IOException>(() => physical.FreeSpace(absent));
            Assert.AreNotEqual(0, failure.HResult, "The reason given by the system is kept.");
        }
        finally { Directory.Delete(folder, true); }
    }

    // ---- Reports ----------------------------------------------------------------------------------

    [TestMethod]
    [DataRow("#XmlPath", false, "#XmlPath")]
    [DataRow("#Xml_Path", false, "#Xml_Path")]
    [DataRow("#XmlPath", true, "[redacted]")]
    [DataRow("Validate", false, "[redacted]")]
    [DataRow("#Cpf 123", false, "[redacted]")]
    [DataRow("#Gr\u00F6\u00DFe", false, "[redacted]")]
    [DataRow("#", false, "[redacted]")]
    public void SafeSelector_OnlyAPlainUndeclaredIdIsLogged(string selector, bool declared, string expected) =>
        Assert.AreEqual(expected, EvidenceReport.SafeSelector(selector, declared ? new[] { "XmlPath" } : Array.Empty<string>()));

    [TestMethod]
    public void SafeSelector_AnIdOfMoreThanSixtyFourCharacters_IsRedacted()
    {
        Assert.AreEqual("#" + new string('a', 64), EvidenceReport.SafeSelector("#" + new string('a', 64), []));
        Assert.AreEqual("[redacted]", EvidenceReport.SafeSelector("#" + new string('a', 65), []));
    }

    [TestMethod]
    public void SafeOrigin_ReplacesTheStepTextAndKeepsOnlyTheFileName()
    {
        var command = new Command(Operation.Fill, "#XmlPath", "top secret", [], new StepOrigin("Given", "I type the password hunter2", @"C:\private\folder\XmlValidation.feature", 12, 36, 21));
        var origin = EvidenceReport.SafeOrigin(command);
        Assert.AreEqual(new StepOrigin("Given", "Fill", "XmlValidation.feature", 12, 36, 21), origin);
        Assert.IsNull(EvidenceReport.SafeOrigin(command with { Origin = new StepOrigin("Then", "x") }).Source);
    }

    [TestMethod]
    public void StepsJsonl_EachLineIsOneStepAndTheVideoOffsetIsPresentOnlyWhenARecordingRuns()
    {
        var report = new EvidenceReport();
        var at = new DateTimeOffset(2026, 12, 20, 8, 0, 0, TimeSpan.Zero);
        var origin = new StepOrigin("When", "Click", "A.feature", 4, null, null);
        report.Add(new(1, at, Operation.Click, "#Validate", origin, 12.5, "Passed", 250.5));
        report.Add(new(2, at, Operation.Display, "[redacted]", origin, 3, "TimeoutException", null));
        var lines = Encoding.UTF8.GetString(report.StepsJsonl()).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.AreEqual(2, lines.Length);
        using var first = JsonDocument.Parse(lines[0]);
        Assert.AreEqual(250.5, first.RootElement.GetProperty("videoOffsetMs").GetDouble());
        Assert.AreEqual("Click", first.RootElement.GetProperty("operation").GetString());
        Assert.AreEqual("When", first.RootElement.GetProperty("origin").GetProperty("keyword").GetString());
        Assert.AreEqual("2026-12-20T08:00:00+00:00", first.RootElement.GetProperty("utc").GetString());
        using var second = JsonDocument.Parse(lines[1]);
        Assert.IsFalse(second.RootElement.TryGetProperty("videoOffsetMs", out _));
        Assert.AreEqual("TimeoutException", second.RootElement.GetProperty("state").GetString());
        Assert.AreEqual(2, report.Steps.Count);
    }

    [TestMethod]
    public void Manifest_NamesTheVideoFileOnlyWhenTheVideoWasRetained()
    {
        var attempt = new AttemptId("run1", "case1", 2);
        byte[] Build(VideoState state) => new EvidenceReport().Manifest(attempt, Outcome.Failed, "1.0.0.0", [], ["steps.jsonl"], state, 3, ["EvidenceUnavailable"], "TimeoutException");
        foreach (var state in Enum.GetValues<VideoState>())
        {
            using var document = JsonDocument.Parse(Build(state));
            var video = document.RootElement.GetProperty("video");
            Assert.AreEqual(state.ToString(), video.GetProperty("state").GetString());
            Assert.AreEqual(state == VideoState.Retained, video.TryGetProperty("file", out var file) && file.GetString() == "recording.mp4");
        }
        using var whole = JsonDocument.Parse(Build(VideoState.Retained));
        var root = whole.RootElement;
        Assert.AreEqual("Failed", root.GetProperty("status").GetString());
        Assert.AreEqual("case1", root.GetProperty("attempt").GetProperty("caseId").GetString());
        Assert.AreEqual(3, root.GetProperty("droppedFrames").GetInt32());
        Assert.AreEqual("TimeoutException", root.GetProperty("failure").GetString());
        Assert.AreEqual("1.0.0.0", root.GetProperty("version").GetString());
    }

    // ---- Problems ---------------------------------------------------------------------------------

    [TestMethod]
    [DataRow(unchecked((int)0x80070070), true)]
    [DataRow(unchecked((int)0x80070027), true)]
    [DataRow(unchecked((int)0x80070020), false)]
    [DataRow(unchecked((int)0x80004005), false)]
    public void IsDiskFull_OnlyTheWindowsDiskFullCodesCount(int hresult, bool expected) =>
        Assert.AreEqual(expected, EvidenceProblem.IsDiskFull(new IOException("x", hresult)));

    [TestMethod]
    public void IsDiskFull_AnExceptionThatIsNotAnIoFault_IsNotADiskProblem() =>
        Assert.IsFalse(EvidenceProblem.IsDiskFull(new InvalidOperationException()));

    [TestMethod]
    public void From_AnyFailure_BecomesOneStableProblemWithTheOriginalAsTheCause()
    {
        var disk = new IOException("D:\\private\\name.png could not be written", unchecked((int)0x80070070));
        var problem = EvidenceProblem.From(disk);
        Assert.AreEqual("EvidenceUnavailable: the disk is full.", problem.Message);
        Assert.AreSame(disk, problem.InnerException);
        Assert.AreEqual("EvidenceUnavailable", problem.Data["Code"]);
        var other = EvidenceProblem.From(new UnauthorizedAccessException("C:\\secret\\folder"));
        Assert.AreEqual("EvidenceUnavailable: the evidence could not be produced.", other.Message);
        Assert.IsFalse(other.Message.Contains("secret", StringComparison.Ordinal));
        var known = new InfrastructureException("EvidenceUnavailable: invalid mask.");
        Assert.AreSame(known, EvidenceProblem.From(known));
        Assert.AreEqual("EvidenceUnavailable", known.Data["Code"]);
        var unrelated = new InfrastructureException("This worker is quarantined.");
        var wrapped = EvidenceProblem.From(unrelated);
        Assert.AreNotSame(unrelated, wrapped);
        Assert.AreSame(unrelated, wrapped.InnerException);
    }

    [TestMethod]
    public void Attach_ProblemsAreAddedInOrderAndTheFirstFailureStaysTheCause()
    {
        var primary = new TimeoutException("slow");
        Assert.AreEqual(0, EvidenceProblem.Attached(primary).Count);
        var one = EvidenceProblem.From(new IOException("a"));
        var two = EvidenceProblem.From(new InfrastructureException("EvidenceUnavailable: invalid mask."));
        EvidenceProblem.Attach(primary, one);
        EvidenceProblem.Attach(primary, two);
        CollectionAssert.AreEqual(new Exception[] { one, two }, EvidenceProblem.Attached(primary).ToArray());
        Assert.AreEqual("slow", primary.Message);
    }

    // ---- Video checks -----------------------------------------------------------------------------

    [TestMethod]
    public void EnsureSupported_AProfileWithoutVideo_IsRefusedBeforeTheFirstAction()
    {
        VideoFormat.EnsureSupported();
        var failure = Assert.ThrowsExactly<InfrastructureException>(() => VideoFormat.EnsureSupported(null));
        Assert.AreEqual("EvidenceUnavailable: video format unsupported.", failure.Message);
        var empty = global::Windows.Media.MediaProperties.MediaEncodingProfile.CreateMp3(global::Windows.Media.MediaProperties.AudioEncodingQuality.Medium);
        Assert.ThrowsExactly<InfrastructureException>(() => VideoFormat.EnsureSupported(empty));
    }

    [TestMethod]
    public async Task VerifyAsync_AFileThatIsNotAVideo_IsInvalidWhateverItsName()
    {
        string folder = Directory.CreateTempSubdirectory("Talos-verify-").FullName;
        try
        {
            string garbage = Path.Combine(folder, "garbage.mp4");
            await File.WriteAllBytesAsync(garbage, [1, 2, 3, 4, 5, 6, 7, 8], TestContext.CancellationToken);
            string empty = Path.Combine(folder, "empty.mp4");
            await File.WriteAllBytesAsync(empty, [], TestContext.CancellationToken);
            foreach (string path in new[] { garbage, empty, Path.Combine(folder, "missing.mp4") })
            {
                var failure = await Assert.ThrowsExactlyAsync<InfrastructureException>(() => new VideoVerifier().VerifyAsync(path, TestContext.CancellationToken));
                Assert.AreEqual("EvidenceUnavailable: invalid recording.", failure.Message);
                Assert.IsNotNull(failure.InnerException, "The original reason stays as the inner cause.");
            }
        }
        finally { Directory.Delete(folder, true); }
    }

    [TestMethod]
    public async Task VerifyAsync_ARealRecording_PassesAndACancelledCheckStaysCancellation()
    {
        string folder = Directory.CreateTempSubdirectory("Talos-verify-").FullName;
        try
        {
            var frames = new List<(TimeSpan At, string Path)>();
            foreach (var (name, color) in new[] { ("a.png", Color.White), ("b.png", Color.Red) })
            {
                string path = Path.Combine(folder, name);
                await File.WriteAllBytesAsync(path, new PngImageEncoder().Encode(Frame.Solid(320, 200, color)), TestContext.CancellationToken);
                frames.Add((TimeSpan.FromMilliseconds(frames.Count * 100), path));
            }
            string video = Path.Combine(folder, "ok.mp4");
            await Expect.SucceedsAsync(() => new FrameEncoder().EncodeAsync(frames, TimeSpan.FromMilliseconds(300), video, TestContext.CancellationToken));
            await Expect.SucceedsAsync(() => new VideoVerifier().VerifyAsync(video, TestContext.CancellationToken));
            await Assert.ThrowsAsync<OperationCanceledException>(() => new VideoVerifier().VerifyAsync(video, new CancellationToken(true)));
        }
        finally { Directory.Delete(folder, true); }
    }

    // ---- Recording session ---------------------------------------------------------------------------

    private sealed class WaitingEncoder : IFrameEncoder
    {
        public Task EncodeAsync(IReadOnlyList<(TimeSpan At, string Path)> frames, TimeSpan end, string temporary, CancellationToken token) =>
            Task.Delay(Timeout.Infinite, token);
    }

    [TestMethod]
    public async Task FinishAsync_AFinalizationThatRunsOutOfTime_IsCancelledAndLeavesNoFrameFolder()
    {
        string folder = Directory.CreateTempSubdirectory("Talos-rec-").FullName;
        try
        {
            var settings = new Settings { FramesPerSecond = 30, QueueCapacity = 8, FinalizationTimeoutMs = 300 };
            var session = new RecordingSession(settings, TimeProvider.System, folder, _ => Task.FromResult(new byte[] { 1 }), new WaitingEncoder(),
                new DesktopLayerTests.AcceptingVerifier());
            await Task.Delay(200, TestContext.CancellationToken);
            await Assert.ThrowsAsync<OperationCanceledException>(() => session.FinishAsync(Path.Combine(folder, "x.mp4")));
            Assert.IsFalse(Directory.Exists(Path.Combine(folder, ".frames")));
            Assert.IsFalse(File.Exists(Path.Combine(folder, "x.mp4")));
        }
        finally { Directory.Delete(folder, true); }
    }

    private sealed class CountingEncoder : IFrameEncoder
    {
        public int Frames { get; private set; }

        public Task EncodeAsync(IReadOnlyList<(TimeSpan At, string Path)> frames, TimeSpan end, string temporary, CancellationToken token)
        {
            Frames = frames.Count;
            return Task.CompletedTask;
        }
    }

    [TestMethod]
    public async Task FinishAsync_NoSafeFrameDuringTheRun_UsesOneLastCaptureWhenTheRecordingEnds()
    {
        string folder = Directory.CreateTempSubdirectory("Talos-rec-").FullName;
        try
        {
            bool steady = false;
            var encoder = new CountingEncoder();
            var settings = new Settings { FramesPerSecond = 30, QueueCapacity = 8, FinalizationTimeoutMs = 5000 };
            var session = new RecordingSession(settings, TimeProvider.System, folder,
                _ => steady ? Task.FromResult(new byte[] { 1 }) : throw new InfrastructureException("EvidenceUnavailable: window geometry changed."),
                encoder, new DesktopLayerTests.AcceptingVerifier());
            await Task.Delay(250, TestContext.CancellationToken);
            Assert.IsTrue(session.Dropped > 0, "The window was unstable while the recording ran.");
            steady = true;
            await session.FinishAsync(Path.Combine(folder, "x.mp4"));
            Assert.AreEqual(1, encoder.Frames, "The frame at the end of the recording is the only one.");
        }
        finally { Directory.Delete(folder, true); }
    }

    [TestMethod]
    public async Task FinishAsync_TheLastCaptureRunsOutOfTime_StaysCancellationAndLeavesNoFrameFolder()
    {
        string folder = Directory.CreateTempSubdirectory("Talos-rec-").FullName;
        try
        {
            bool steady = false;
            var settings = new Settings { FramesPerSecond = 30, QueueCapacity = 8, FinalizationTimeoutMs = 300 };
            var session = new RecordingSession(settings, TimeProvider.System, folder, async token =>
            {
                if (!steady) throw new InfrastructureException("EvidenceUnavailable: window geometry changed.");
                await Task.Delay(Timeout.Infinite, token);
                return [];
            }, new NoEncoder(), new DesktopLayerTests.AcceptingVerifier());
            await Task.Delay(150, TestContext.CancellationToken);
            steady = true;
            await Assert.ThrowsAsync<OperationCanceledException>(() => session.FinishAsync(Path.Combine(folder, "x.mp4")));
            Assert.IsFalse(Directory.Exists(Path.Combine(folder, ".frames")));
        }
        finally { Directory.Delete(folder, true); }
    }

    [TestMethod]
    public async Task ElapsedMs_OnTheMonotonicClock_NeverGoesBackwards()
    {
        string folder = Directory.CreateTempSubdirectory("Talos-rec-").FullName;
        try
        {
            var settings = new Settings { FramesPerSecond = 30, QueueCapacity = 8, FinalizationTimeoutMs = 5000 };
            var session = new RecordingSession(settings, TimeProvider.System, folder, _ => Task.FromResult(new byte[] { 1 }), new NoEncoder(),
                new DesktopLayerTests.AcceptingVerifier());
            double previous = -1;
            for (int i = 0; i < 5; i++)
            {
                double now = session.ElapsedMs;
                Assert.IsTrue(now >= previous);
                previous = now;
                await Task.Delay(20, TestContext.CancellationToken);
            }
            Assert.IsTrue(previous > 0);
            await session.FinishAsync(Path.Combine(folder, "x.mp4"));
        }
        finally { Directory.Delete(folder, true); }
    }

    private sealed class NoEncoder : IFrameEncoder
    {
        public Task EncodeAsync(IReadOnlyList<(TimeSpan At, string Path)> frames, TimeSpan end, string temporary, CancellationToken token) => Task.CompletedTask;
    }

    // ---- Session and the MSTest adapter ---------------------------------------------------------------------

    [TestMethod]
    public void InCurrentSession_TheCurrentProcessIsInItAndAMissingProcessIsNot()
    {
        Assert.IsTrue(Desktop.InCurrentSession(Environment.ProcessId));
        Assert.IsFalse(Desktop.InCurrentSession(int.MaxValue));
    }

    private static RunResult ResultOf(string manifest) => new(new AttemptId("run", "case", 1), Outcome.Failed, [], manifest, null, []);

    [TestMethod]
    public async Task Attach_OnlyValidFilesListedByTheManifestInsideItsFolderAreAttached()
    {
        string folder = Directory.CreateTempSubdirectory("Talos-attach-").FullName;
        string outside = Path.Combine(Path.GetDirectoryName(folder)!, "outside-" + Guid.NewGuid().ToString("N") + ".png");
        try
        {
            var png = new PngImageEncoder().Encode(Frame.Solid(4, 4, Color.White));
            await File.WriteAllBytesAsync(Path.Combine(folder, "good.png"), png, TestContext.CancellationToken);
            await File.WriteAllBytesAsync(Path.Combine(folder, "truncated.png"), png.Take(5).ToArray(), TestContext.CancellationToken);
            await File.WriteAllBytesAsync(Path.Combine(folder, "fake.mp4"), [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13], TestContext.CancellationToken);
            await File.WriteAllBytesAsync(Path.Combine(folder, "real.mp4"), [0, 0, 0, 24, .. "ftypisom"u8, 0, 0, 0, 0], TestContext.CancellationToken);
            await File.WriteAllTextAsync(Path.Combine(folder, "steps.jsonl"), "{\"a\":1}\n{\"a\":2}\n", TestContext.CancellationToken);
            await File.WriteAllTextAsync(Path.Combine(folder, "broken.jsonl"), "{\"a\":1}\nnot json\n", TestContext.CancellationToken);
            await File.WriteAllTextAsync(Path.Combine(folder, "notes.txt"), "text", TestContext.CancellationToken);
            await File.WriteAllBytesAsync(outside, png, TestContext.CancellationToken);
            string[] listed = ["good.png", "truncated.png", "fake.mp4", "real.mp4", "steps.jsonl", "broken.jsonl", "notes.txt", "missing.png", "good.png", "../" + Path.GetFileName(outside)];
            string manifest = Path.Combine(folder, "manifest.json");
            await File.WriteAllTextAsync(manifest, JsonSerializer.Serialize(new { files = listed }), TestContext.CancellationToken);
            var valid = MsTestEvidence.ValidFiles(ResultOf(manifest)).Select(Path.GetFileName).ToArray();
            CollectionAssert.AreEqual(new[] { "manifest.json", "good.png", "real.mp4", "steps.jsonl" }, valid);
        }
        finally
        {
            Directory.Delete(folder, true);
            File.Delete(outside);
        }
    }

    [TestMethod]
    public async Task ValidFiles_NoManifestAnUnreadableManifestOrOneWithoutAFileList_AttachNothingOrOnlyTheManifest()
    {
        string folder = Directory.CreateTempSubdirectory("Talos-attach-").FullName;
        try
        {
            Assert.AreEqual(0, MsTestEvidence.ValidFiles(new RunResult(new AttemptId("run", "case", 1), Outcome.Passed, [], null, null, [])).Count);
            Assert.AreEqual(0, MsTestEvidence.ValidFiles(ResultOf(Path.Combine(folder, "absent.json"))).Count);
            string broken = Path.Combine(folder, "manifest.json");
            await File.WriteAllTextAsync(broken, "{", TestContext.CancellationToken);
            Assert.AreEqual(0, MsTestEvidence.ValidFiles(ResultOf(broken)).Count);
            await File.WriteAllTextAsync(broken, "{\"files\":5}", TestContext.CancellationToken);
            Assert.AreEqual(1, MsTestEvidence.ValidFiles(ResultOf(broken)).Count);
            await File.WriteAllTextAsync(broken, "{\"files\":[1,\"manifest.json\"]}", TestContext.CancellationToken);
            Assert.AreEqual(1, MsTestEvidence.ValidFiles(ResultOf(broken)).Count, "The manifest is never listed twice.");
        }
        finally { Directory.Delete(folder, true); }
    }
}
