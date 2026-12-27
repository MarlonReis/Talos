using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Core;
using Windows.Media.Transcoding;
using TalosStep.Tests;

namespace TalosStep.Integration;

[TestClass]
public sealed class DesktopLayerTests
{
    public TestContext TestContext { get; set; } = null!;

    // ---- Pure decisions ----------------------------------------------------------------------

    [TestMethod]
    public void AProcessIsAcceptedOnlyWhenEveryKnownFactMatches()
    {
        var born = new DateTime(2026, 1, 1, 8, 0, 0, DateTimeKind.Utc);
        bool Check(bool exited = false, int session = 1, DateTime? started = null, string? module = @"C:\app.exe",
            int current = 1, DateTime? pinned = null, string? required = @"C:\APP.exe") =>
            WindowRules.IsExpectedProcess(() => exited, () => session, () => started ?? born, () => module, current, pinned, required);
        Assert.IsTrue(Check());
        Assert.IsFalse(Check(exited: true));
        Assert.IsFalse(Check(session: 2));
        Assert.IsTrue(Check(pinned: born));
        Assert.IsFalse(Check(pinned: born.AddTicks(1)));
        Assert.IsTrue(Check(required: null, module: null));
        Assert.IsFalse(Check(module: null));
        Assert.IsFalse(Check(module: @"C:\other.exe"));
    }

    [TestMethod]
    public void FactsAreReadLazilyInTheDocumentedOrder()
    {
        var read = new List<string>();
        bool Run(bool exited, int session, DateTime start, string? module, DateTime? pinned, string? required) =>
            WindowRules.IsExpectedProcess(() => { read.Add("exited"); return exited; }, () => { read.Add("session"); return session; },
                () => { read.Add("start"); return start; }, () => { read.Add("module"); return module; }, 1, pinned, required);
        var now = DateTime.UtcNow;
        Assert.IsFalse(Run(true, 1, now, "a", now, "a"));
        CollectionAssert.AreEqual(new[] { "exited" }, read);
        read.Clear();
        Assert.IsFalse(Run(false, 2, now, "a", now, "a"));
        CollectionAssert.AreEqual(new[] { "exited", "session" }, read);
        read.Clear();
        Assert.IsFalse(Run(false, 1, now.AddSeconds(1), "a", now, "a"));
        CollectionAssert.AreEqual(new[] { "exited", "session", "start" }, read);
        read.Clear();
        Assert.IsTrue(Run(false, 1, now, "a", null, null));
        CollectionAssert.AreEqual(new[] { "exited", "session" }, read);
    }

    [TestMethod]
    public void WindowsAreChosenByTheCheapestChecksFirst()
    {
        var calls = new List<string>();
        Func<bool> Probe(string name, bool value) => () => { calls.Add(name); return value; };
        Func<nint> Owner(nint value) => () => { calls.Add("owner"); return value; };
        Assert.IsFalse(WindowRules.Qualifies(0, Probe("visible", true), Probe("iconic", false), Probe("allowed", true), false, Owner(1), 1));
        Assert.AreEqual(0, calls.Count);
        Assert.IsFalse(WindowRules.Qualifies(5, Probe("visible", false), Probe("iconic", false), Probe("allowed", true), false, Owner(1), 1));
        CollectionAssert.AreEqual(new[] { "visible" }, calls);
        calls.Clear();
        Assert.IsFalse(WindowRules.Qualifies(5, Probe("visible", true), Probe("iconic", true), Probe("allowed", true), false, Owner(1), 1));
        CollectionAssert.AreEqual(new[] { "visible", "iconic" }, calls);
        calls.Clear();
        Assert.IsFalse(WindowRules.Qualifies(5, Probe("visible", true), Probe("iconic", false), Probe("allowed", false), true, Owner(1), 1));
        CollectionAssert.AreEqual(new[] { "visible", "iconic", "allowed" }, calls);
        calls.Clear();
        Assert.IsFalse(WindowRules.Qualifies(5, Probe("visible", true), Probe("iconic", false), Probe("allowed", true), true, Owner(2), 1));
        CollectionAssert.AreEqual(new[] { "visible", "iconic", "allowed", "owner" }, calls);
        calls.Clear();
        Assert.IsTrue(WindowRules.Qualifies(5, Probe("visible", true), Probe("iconic", false), Probe("allowed", true), true, Owner(1), 1));
        Assert.IsTrue(WindowRules.Qualifies(5, Probe("visible", true), Probe("iconic", false), Probe("allowed", true), false, Owner(99), 1));
    }

    [TestMethod]
    public void ControlsMustBelongToThePinnedProcessAndBeOnScreen()
    {
        Assert.IsTrue(WindowRules.IsUsable(4, 4, () => false));
        Assert.IsFalse(WindowRules.IsUsable(4, 4, () => true));
        Assert.IsFalse(WindowRules.IsUsable(5, 4, () => false));
        Assert.IsFalse(WindowRules.IsUsable(4, null, () => false));
        bool asked = false;
        Assert.IsFalse(WindowRules.IsUsable(5, 4, () => asked = true));
        Assert.IsFalse(asked, "A foreign control is rejected before its on-screen state is read.");
    }

    [TestMethod]
    public void AWindowKeepsItsIdentityOnlyWhenThreadOwnerAndPolicyAgree()
    {
        Assert.IsTrue(WindowRules.IsSameOwner(1, 9, 9, _ => true));
        Assert.IsFalse(WindowRules.IsSameOwner(0, 9, 9, _ => true));
        Assert.IsFalse(WindowRules.IsSameOwner(1, 9, 8, _ => true));
        Assert.IsFalse(WindowRules.IsSameOwner(1, 9, null, _ => true));
        Assert.IsFalse(WindowRules.IsSameOwner(1, 9, 9, _ => false));
        bool asked = false;
        Assert.IsFalse(WindowRules.IsSameOwner(1, 9, 8, _ => asked = true));
        Assert.IsFalse(asked);
    }

    [TestMethod]
    public void OnlyTransientFailuresAreRetriedAndInputAlreadySentIsNeverRepeated()
    {
        Assert.IsTrue(Delivery.IsTransient(new ElementNotAvailableException()));
        Assert.IsTrue(Delivery.IsTransient(new COMException()));
        Assert.IsTrue(Delivery.IsTransient(new ElementNotEnabledException()));
        Assert.IsFalse(Delivery.IsTransient(new InvalidOperationException()));
        Assert.IsFalse(Delivery.IsTransient(new NotSupportedException()));
        Assert.AreEqual(Probe.Retry, Delivery.AfterFailure(false));
        Assert.AreEqual(Probe.DispatchUnknown, Delivery.AfterFailure(true));
        static Delivery.InputSent Sent() { var flag = new Delivery.InputSent(); flag.Mark(); return flag; }
        Assert.IsFalse(new Delivery.InputSent().Value);
        Assert.IsTrue(Sent().Value);
        Assert.AreEqual(Probe.Complete, Delivery.Translate(() => Probe.Complete, Sent()));
        Assert.AreEqual(Probe.Retry, Delivery.Translate(() => throw new COMException(), new Delivery.InputSent()));
        Assert.AreEqual(Probe.DispatchUnknown, Delivery.Translate(() => throw new ElementNotAvailableException(), Sent()));
        Assert.ThrowsExactly<NotSupportedException>(() => Delivery.Translate(() => throw new NotSupportedException(), Sent()));
        var late = new Delivery.InputSent();
        Assert.AreEqual(Probe.DispatchUnknown, Delivery.Translate(() => { late.Mark(); throw new COMException(); }, late));
    }

    [TestMethod]
    public void AControlThatVanishesWhileInspectedIsNotReadyYet()
    {
        Assert.IsTrue(Delivery.Guarded(() => true));
        Assert.IsFalse(Delivery.Guarded(() => false));
        Assert.IsFalse(Delivery.Guarded(() => throw new ElementNotAvailableException()));
        Assert.ThrowsExactly<InvalidOperationException>(() => Delivery.Guarded(() => throw new InvalidOperationException()));
    }

    [TestMethod]
    public void AStalledProviderMarksTheSharedWorkerUnusableUntilItIsRecycled()
    {
        Accepted(() => WindowDriver.CheckHealth());
        try
        {
            WindowDriver.Quarantine();
            var failure = Assert.ThrowsExactly<InfrastructureException>(() => WindowDriver.CheckHealth());
            Assert.AreEqual("This worker is quarantined.", failure.Message);
        }
        finally { WorkerHealth.Shared.Reset(); }
        Accepted(() => WindowDriver.CheckHealth());
    }

    [TestMethod]
    public void DesktopStateIsRefusedWithAClearReason()
    {
        Accepted(() => Desktop.EnsureOpened(true));
        Assert.AreEqual("Interactive desktop unavailable.", Assert.ThrowsExactly<InfrastructureException>(() => Desktop.EnsureOpened(false)).Message);
        const string locked = "The test desktop is locked or unsupported.";
        Accepted(() => Desktop.EnsureInputDesktop(true, () => "Default"));
        Accepted(() => Desktop.EnsureInputDesktop(true, () => "DEFAULT"));
        Assert.AreEqual(locked, Assert.ThrowsExactly<InfrastructureException>(() => Desktop.EnsureInputDesktop(true, () => "Winlogon")).Message);
        Assert.AreEqual(locked, Assert.ThrowsExactly<InfrastructureException>(() => Desktop.EnsureInputDesktop(true, () => null)).Message);
        bool asked = false;
        Assert.AreEqual(locked, Assert.ThrowsExactly<InfrastructureException>(() => Desktop.EnsureInputDesktop(false, () => { asked = true; return "Default"; })).Message);
        Assert.IsFalse(asked, "A non-interactive session is refused without querying the desktop.");
        Accepted(() => Desktop.AssertInteractive());
    }

    [TestMethod]
    public void AFailedDesktopQueryNeverYieldsAName()
    {
        var buffer = new System.Text.StringBuilder("Default");
        Assert.AreEqual("Default", Desktop.NameOrNull(true, buffer));
        Assert.IsNull(Desktop.NameOrNull(false, buffer), "The buffer content is meaningless after a failed query.");
        Assert.IsNull(WindowRules.FileNameOf(null));
        using var self = Process.GetCurrentProcess();
        Assert.AreEqual(self.MainModule!.FileName, WindowRules.FileNameOf(self.MainModule));
    }

    [TestMethod]
    public async Task ASteadyRecordingDropsNothing()
    {
        var folder = Directory.CreateTempSubdirectory("TalosStep-rec-");
        try
        {
            var encoder = new RecordingEncoder();
            var session = new RecordingSession(Fast(queue: 1000), TimeProvider.System, folder.FullName, _ => Task.FromResult(new byte[] { 1 }), encoder, new AcceptingVerifier());
            await Task.Delay(300, TestContext.CancellationToken);
            await session.FinishAsync(Path.Combine(folder.FullName, "x.mp4"));
            Assert.IsTrue(encoder.Frames > 1);
            Assert.AreEqual(0, session.Dropped);
        }
        finally { folder.Delete(true); }
    }

    [TestMethod]
    public async Task ARecordingNeverContinuesOnTheCaller()
    {
        var folder = Directory.CreateTempSubdirectory("TalosStep-rec-");
        try
        {
            async Task<byte[]> Capture(CancellationToken token)
            {
                await Task.Delay(5, token).ConfigureAwait(false);
                return new byte[200000];
            }
            foreach (bool steady in new[] { true, false })
            {
                int posts = await CallerContext.CountAllContinuationsAsync(async () =>
                {
                    bool ending = steady;
                    var session = new RecordingSession(Fast(), TimeProvider.System, folder.FullName,
                        token => ending ? Capture(token) : throw new InvalidOperationException("capture refused"), new PatientEncoder(), new PatientVerifier());
                    await Task.Delay(300).ConfigureAwait(false);
                    ending = true;
                    await session.FinishAsync(Path.Combine(folder.FullName, "x.mp4")).ConfigureAwait(false);
                });
                Assert.AreEqual(0, posts);
            }
        }
        finally { folder.Delete(true); }
    }

    /// <summary>The last frame of a recording may be refused, for example because the application just closed. The video must survive that.</summary>
    [TestMethod]
    public async Task AFrameThatIsRefusedWhileTheRecordingStops_IsOnlyDropped()
    {
        var folder = Directory.CreateTempSubdirectory("TalosStep-rec-");
        try
        {
            int taken = 0;
            var stopping = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Task<byte[]> Capture(CancellationToken token)
            {
                switch (taken++)
                {
                    case 0: return Task.FromResult(new byte[] { 1, 2, 3 });
                    case 1: throw new OperationCanceledException("The application did not answer.");
                    default:
                        stopping.TrySetResult();
                        token.WaitHandle.WaitOne();
                        throw new InvalidOperationException("capture refused");
                }
            }
            var session = await Task.Run(() => new RecordingSession(Fast(), TimeProvider.System, folder.FullName, Capture, new PatientEncoder(), new PatientVerifier()),
                TestContext.CancellationToken);
            await stopping.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.CancellationToken);
            await Expect.SucceedsAsync(() => session.FinishAsync(Path.Combine(folder.FullName, "x.mp4")));
            Assert.AreEqual(3, taken);
            Assert.AreEqual(2, session.Dropped);
        }
        finally { folder.Delete(true); }
    }

    private sealed class PatientEncoder : IFrameEncoder
    {
        public Task EncodeAsync(IReadOnlyList<(TimeSpan At, string Path)> frames, TimeSpan end, string temporary, CancellationToken token) => Task.Delay(20, token);
    }

    private sealed class PatientVerifier : IVideoVerifier
    {
        public Task VerifyAsync(string path, CancellationToken token) => Task.Delay(20, token);
    }

    [TestMethod]
    public async Task ACleanupThatFindsTheFrameFolderAlreadyGoneStillSucceeds()
    {
        var folder = Directory.CreateTempSubdirectory("TalosStep-rec-");
        try
        {
            var vanishing = new VanishingEncoder();
            var session = new RecordingSession(Fast(), new FrozenClock(), folder.FullName,
                _ => Task.FromResult(new byte[] { 1, 2, 3 }), vanishing, new AcceptingVerifier());
            await Task.Delay(300, TestContext.CancellationToken);
            await session.FinishAsync(Path.Combine(folder.FullName, "x.mp4"));
            Assert.IsTrue(vanishing.Deleted);
            Assert.IsFalse(Directory.Exists(Path.Combine(folder.FullName, ".frames")));
        }
        finally { folder.Delete(true); }
    }

    private sealed class VanishingEncoder : IFrameEncoder
    {
        public bool Deleted { get; private set; }
        public Task EncodeAsync(IReadOnlyList<(TimeSpan At, string Path)> frames, TimeSpan end, string temporary, CancellationToken token)
        {
            Directory.Delete(Path.GetDirectoryName(frames[0].Path)!, true);
            Deleted = true;
            return Task.CompletedTask;
        }
    }

    [TestMethod]
    public void AWorkerThatCannotStopQuarantinesTheSharedHealth()
    {
        using var release = new ManualResetEventSlim();
        var worker = new MtaWorker(TimeSpan.FromMilliseconds(150));
        try
        {
            _ = worker.InvokeAsync(() => { release.Wait(); return 0; }, CancellationToken.None);
            Thread.Sleep(100);
            var failure = Assert.ThrowsExactly<InfrastructureException>(() => worker.Dispose());
            Assert.AreEqual("UI provider stalled. Recycle this test worker.", failure.Message);
            Assert.ThrowsExactly<InfrastructureException>(() => WindowDriver.CheckHealth());
        }
        finally
        {
            WorkerHealth.Shared.Reset();
            release.Set();
        }
        using var quick = new MtaWorker();
        Assert.AreEqual(5, quick.InvokeAsync(() => 5, CancellationToken.None).Finishes().GetAwaiter().GetResult());
    }

    [TestMethod]
    public async Task AWorkerRunsOneThingAtATimeOnAnMtaThread()
    {
        using var worker = new MtaWorker();
        var state = await worker.InvokeAsync(() => Thread.CurrentThread.GetApartmentState(), CancellationToken.None).Finishes();
        Assert.AreEqual(ApartmentState.MTA, state);
        await Assert.ThrowsExactlyAsync<FormatException>(() => worker.InvokeAsync<int>(() => throw new FormatException(), CancellationToken.None).Finishes());
        await Assert.ThrowsAsync<OperationCanceledException>(() => worker.InvokeAsync(() => 1, new CancellationToken(true)));
        Assert.AreEqual(2, await worker.InvokeAsync(() => 2, CancellationToken.None).Finishes(), "The worker stays usable after a failure.");
    }

    [TestMethod]
    public async Task AWorkerNeverKeepsTheProcessAliveAndNeverContinuesOnTheCaller()
    {
        using var worker = new MtaWorker();
        Assert.IsTrue(await worker.InvokeAsync(() => Thread.CurrentThread.IsBackground, CancellationToken.None).Finishes());
        using var release = new ManualResetEventSlim();
        int posts = await CallerContext.CountContinuationsAsync(() => worker.InvokeAsync(() => release.Wait(TimeSpan.FromSeconds(30)), CancellationToken.None), release.Set);
        Assert.AreEqual(0, posts);
    }

    [TestMethod]
    public async Task WorkCancelledWhileItWaitsInTheQueueNeverStarts()
    {
        using var worker = new MtaWorker();
        using var release = new ManualResetEventSlim();
        using var cancel = new CancellationTokenSource();
        bool started = false;
        var busy = worker.InvokeAsync(() => release.Wait(TimeSpan.FromSeconds(30)), CancellationToken.None);
        var waiting = worker.InvokeAsync(() => started = true, cancel.Token);
        await cancel.CancelAsync();
        release.Set();
        await busy.Finishes();
        await Assert.ThrowsAsync<OperationCanceledException>(() => waiting.Finishes());
        await worker.InvokeAsync(() => 0, CancellationToken.None).Finishes();
        Assert.IsFalse(started, "Input that was cancelled must not reach the application later.");
    }

    // ---- The input desktop ------------------------------------------------------------------------

    [StructLayout(LayoutKind.Sequential)] private struct UserObjectFlags { public int Inherit, Reserved; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)] private struct BasicInformation { public uint Attributes, GrantedAccess, HandleCount, PointerCount; }

    [DllImport("user32.dll", EntryPoint = "GetUserObjectInformationW")]
    private static extern bool GetUserObjectFlags(nint handle, int index, out UserObjectFlags flags, int length, out int needed);
    [DllImport("ntdll.dll")] private static extern int NtQueryObject(nint handle, int kind, byte[] data, int length, out int needed);

    [TestMethod]
    public void TheInputDesktopIsOpenedForReadingOnlyAndNotShared()
    {
        nint handle = Desktop.OpenInput();
        Assert.AreNotEqual(0, handle);
        try
        {
            Assert.IsTrue(GetUserObjectFlags(handle, 1, out var flags, Marshal.SizeOf<UserObjectFlags>(), out _));
            Assert.AreEqual(0, flags.Inherit, "A child process must not inherit the handle.");
            Assert.AreEqual(0u, flags.Flags, "No hook of another account is allowed.");
            var data = new byte[56];
            Assert.AreEqual(0, NtQueryObject(handle, 0, data, data.Length, out _));
            // The handle asks for DESKTOP_READOBJECTS (1). Windows can report DESKTOP_WRITEOBJECTS (0x80) next to it, as Windows Server 2025 does.
            const uint writeObjects = 0x80;
            Assert.AreEqual(1u, MemoryMarshal.Read<BasicInformation>(data).GrantedAccess & ~writeObjects, "No right to create windows, hook, record or switch the desktop.");
        }
        finally { Desktop.CloseInput(handle); }
    }

    [TestMethod]
    public void TheDesktopIsReservedOnceAndCanBeReservedAgainAfterItWasReleased()
    {
        using (Expect.Succeeds(Desktop.Reserve))
            Assert.AreEqual("Desktop already reserved.", Assert.ThrowsExactly<InfrastructureException>(Desktop.Reserve).Message);
        Expect.Succeeds(Desktop.Reserve).Dispose();
    }

    [TestMethod]
    public void AProcessOfAnotherSessionIsNotInTheCurrentOne()
    {
        var foreign = Process.GetProcesses().First(p => p.Id > 4 && p.SessionId != Desktop.Session);
        Assert.IsFalse(Desktop.InCurrentSession(foreign.Id));
    }

    // ---- Capture validators ----------------------------------------------------------------------

    private static void Accepted(Action action) => Expect.Succeeds(() =>
    {
        action();
        return true;
    });

    private static void Refused(Action action, string reason) =>
        Assert.AreEqual("EvidenceUnavailable: " + reason, Assert.ThrowsExactly<InfrastructureException>(action).Message);

    /// <summary>The numbers are the ones that Windows gave for an open menu, its shadow and the main window of a real application.</summary>
    [TestMethod]
    [DataRow(0x16010000, 0x00010088, 7, true)]
    [DataRow(0x16010000, 0x00010088, 0, false)]
    [DataRow(unchecked((int)0x94000000), 0x08080028, 7, false)]
    [DataRow(unchecked((int)0x94000000), 0x080800A8, 7, false)]
    [DataRow(0x16010000, 0x00010008, 7, false)]
    [DataRow(0x17CF0000, 0x00050180, 7, false)]
    [DataRow(0x16810000, 0x00010088, 7, true)]
    public void AMenuHasAnOwnerAndNoTitleBar(int style, int extended, int owner, bool expected) =>
        Assert.AreEqual(expected, WindowRules.IsMenu(style, extended, owner));

    [TestMethod]
    public void CaptureStopsWhenAnyPrecondition1IsMissing()
    {
        Accepted(() => CaptureRules.EnsureDpiContext(-3));
        Refused(() => CaptureRules.EnsureDpiContext(0), "unknown DPI context.");
        Accepted(() => CaptureRules.EnsureCaptured(true));
        Refused(() => CaptureRules.EnsureCaptured(false), "capture failed.");
        Accepted(() => CaptureRules.EnsureOwner(7, 7));
        Refused(() => CaptureRules.EnsureOwner(8, 7), "mixed owners.");
    }

    [TestMethod]
    public void ACaptureTargetMustBeAVisibleRestoredWindowOfTheExpectedProcess()
    {
        Func<bool> yes = () => true, no = () => false;
        Accepted(() => CaptureRules.EnsureTarget(true, 7, 7, yes, no, yes, yes));
        const string reason = "invalid capture target.";
        Refused(() => CaptureRules.EnsureTarget(false, 7, 7, yes, no, yes, yes), reason);
        Refused(() => CaptureRules.EnsureTarget(true, 8, 7, yes, no, yes, yes), reason);
        Refused(() => CaptureRules.EnsureTarget(true, 7, 7, no, no, yes, yes), reason);
        Refused(() => CaptureRules.EnsureTarget(true, 7, 7, yes, yes, yes, yes), reason);
        Refused(() => CaptureRules.EnsureTarget(true, 7, 7, yes, no, no, yes), reason);
        Refused(() => CaptureRules.EnsureTarget(true, 7, 7, yes, no, yes, no), reason);
        bool asked = false;
        Refused(() => CaptureRules.EnsureTarget(true, 8, 7, () => asked = true, no, yes, yes), reason);
        Assert.IsFalse(asked);
    }

    [TestMethod]
    public void WindowSizesAreCheckedAtEveryEdge()
    {
        Accepted(() => CaptureRules.EnsureSize(new Rectangle(0, 0, 2, 2)));
        Accepted(() => CaptureRules.EnsureSize(new Rectangle(0, 0, 8192, 2441)));
        Accepted(() => CaptureRules.EnsureSize(new Rectangle(0, 0, 5000, 4000)));
        const string reason = "unsupported window size.";
        Refused(() => CaptureRules.EnsureSize(new Rectangle(0, 0, 1, 100)), reason);
        Refused(() => CaptureRules.EnsureSize(new Rectangle(0, 0, 100, 1)), reason);
        Refused(() => CaptureRules.EnsureSize(new Rectangle(0, 0, 8193, 100)), reason);
        Refused(() => CaptureRules.EnsureSize(new Rectangle(0, 0, 100, 8193)), reason);
        Refused(() => CaptureRules.EnsureSize(new Rectangle(0, 0, 5001, 4000)), reason);
        Refused(() => CaptureRules.EnsureSize(Rectangle.Empty), reason);
    }

    [TestMethod]
    public void MaskBoundsMustBeFiniteAndAtLeastOnePixel()
    {
        Accepted(() => CaptureRules.EnsureBounds(new System.Windows.Rect(10, 10, 1, 1)));
        const string reason = "a mask could not be placed.";
        Refused(() => CaptureRules.EnsureBounds(System.Windows.Rect.Empty), reason);
        Refused(() => CaptureRules.EnsureBounds(new System.Windows.Rect(0, 0, 0.5, 10)), reason);
        Refused(() => CaptureRules.EnsureBounds(new System.Windows.Rect(0, 0, 10, 0.5)), reason);
        Refused(() => CaptureRules.EnsureBounds(new System.Windows.Rect(double.NaN, 0, 10, 10)), reason);
        Refused(() => CaptureRules.EnsureBounds(new System.Windows.Rect(0, double.PositiveInfinity, 10, 10)), reason);
        Refused(() => CaptureRules.EnsureBounds(new System.Windows.Rect(0, 0, double.PositiveInfinity, 10)), reason);
        // Every value is finite here, but an edge of the mask would overflow.
        Refused(() => CaptureRules.EnsureBounds(new System.Windows.Rect(double.MaxValue, double.MaxValue, 10, 10)), reason);
        Refused(() => CaptureRules.EnsureBounds(new System.Windows.Rect(double.MaxValue, 0, double.MaxValue, 10)), reason);
        Refused(() => CaptureRules.EnsureBounds(new System.Windows.Rect(double.MaxValue, 0, 10, double.MaxValue)), reason);
    }

    [TestMethod]
    public void AMaskMustTouchTheWindowAndHaveAnArea()
    {
        var area = new Rectangle(500, 500, 100, 50);
        Accepted(() => CaptureRules.EnsurePlaced(new Rectangle(0, 0, 10, 10), area));
        Accepted(() => CaptureRules.EnsurePlaced(new Rectangle(99, 49, 10, 10), area));
        Accepted(() => CaptureRules.EnsurePlaced(new Rectangle(0, 0, 1, 10), area));
        Accepted(() => CaptureRules.EnsurePlaced(new Rectangle(0, 0, 10, 1), area));
        Refused(() => CaptureRules.EnsurePlaced(new Rectangle(100, 0, 10, 10), area), "a mask is outside the window.");
        Refused(() => CaptureRules.EnsurePlaced(new Rectangle(-20, -20, 10, 10), area), "a mask is outside the window.");
        var masker = new BlackoutMasker();
        foreach (var bad in new[] { new Rectangle(5, 5, 0, 10), new Rectangle(5, 5, 10, 0), new Rectangle(5, 5, -3, 10), new Rectangle(200, 5, 10, 10) })
            Refused(() => masker.Mask(Frame.Solid(100, 50, Color.White), [bad]), "invalid mask.");
        Accepted(() => masker.Mask(Frame.Solid(100, 50, Color.White), []));
    }

    // ---- Video checks ---------------------------------------------------------------------------

    [TestMethod]
    public void ClipsAreNeverShorterThanOneFrameAtThirtyFramesPerSecond()
    {
        var zero = TimeSpan.Zero;
        Assert.AreEqual(TimeSpan.FromMilliseconds(34), FrameEncoder.ClipLength(zero, TimeSpan.FromMilliseconds(33)));
        Assert.AreEqual(TimeSpan.FromMilliseconds(34), FrameEncoder.ClipLength(zero, TimeSpan.FromMilliseconds(34)));
        Assert.AreEqual(TimeSpan.FromMilliseconds(35), FrameEncoder.ClipLength(zero, TimeSpan.FromMilliseconds(35)));
        Assert.AreEqual(TimeSpan.FromMilliseconds(34), FrameEncoder.ClipLength(TimeSpan.FromSeconds(1), TimeSpan.FromMilliseconds(500)));
        Assert.AreEqual(TimeSpan.FromSeconds(2), FrameEncoder.ClipLength(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3)));
    }

    [TestMethod]
    public void OnlyASuccessfulRenderAndAPlayableResultAreAccepted()
    {
        Accepted(() => FrameEncoder.EnsureRendered(TranscodeFailureReason.None));
        foreach (var reason in Enum.GetValues<TranscodeFailureReason>().Where(r => r != TranscodeFailureReason.None))
            Refused(() => FrameEncoder.EnsureRendered(reason), "video encoding failed.");
        Accepted(() => VideoVerifier.EnsurePlayable(TimeSpan.FromTicks(1), 1));
        Refused(() => VideoVerifier.EnsurePlayable(TimeSpan.Zero, 5), "invalid recording.");
        Refused(() => VideoVerifier.EnsurePlayable(TimeSpan.FromSeconds(-1), 5), "invalid recording.");
        Refused(() => VideoVerifier.EnsurePlayable(TimeSpan.FromSeconds(1), 0), "invalid recording.");
    }

    private static string MakeFrame(string folder, string name, Color color)
    {
        string path = Path.Combine(folder, name);
        using var bitmap = new Bitmap(320, 200);
        using (var g = Graphics.FromImage(bitmap)) g.Clear(color);
        bitmap.Save(path, ImageFormat.Png);
        return path;
    }

    [TestMethod]
    public async Task VeryShortFramesStillProduceAPlayableMp4()
    {
        var folder = Directory.CreateTempSubdirectory("TalosStep-encode-");
        try
        {
            var frames = new List<(TimeSpan At, string Path)>
            {
                (TimeSpan.Zero, MakeFrame(folder.FullName, "a.png", Color.White)),
                (TimeSpan.FromMilliseconds(5), MakeFrame(folder.FullName, "b.png", Color.Red))
            };
            string output = Path.Combine(folder.FullName, "out.mp4");
            await Expect.SucceedsAsync(() => new FrameEncoder().EncodeAsync(frames, TimeSpan.FromMilliseconds(10), output, TestContext.CancellationToken));
            await Expect.SucceedsAsync(() => new VideoVerifier().VerifyAsync(output, TestContext.CancellationToken));
            var bytes = await File.ReadAllBytesAsync(output, TestContext.CancellationToken);
            Assert.IsTrue(bytes.Length > 1000);
            Assert.AreEqual("ftyp", System.Text.Encoding.ASCII.GetString(bytes, 4, 4));
        }
        finally { folder.Delete(true); }
    }

    [TestMethod]
    public async Task EachFrameLastsUntilTheNextOneAndTheLastUntilTheEnd()
    {
        var folder = Directory.CreateTempSubdirectory("TalosStep-encode-");
        try
        {
            var frames = new List<(TimeSpan At, string Path)>
            {
                (TimeSpan.Zero, MakeFrame(folder.FullName, "a.png", Color.White)),
                (TimeSpan.FromSeconds(1), MakeFrame(folder.FullName, "b.png", Color.Red))
            };
            string output = Path.Combine(folder.FullName, "out.mp4");
            int posts = await CallerContext.CountAllContinuationsAsync(async () =>
            {
                await new FrameEncoder().EncodeAsync(frames, TimeSpan.FromSeconds(3), output, TestContext.CancellationToken).ConfigureAwait(false);
                await new VideoVerifier().VerifyAsync(output, TestContext.CancellationToken).ConfigureAwait(false);
            });
            Assert.AreEqual(0, posts);
            var clip = await global::Windows.Media.Editing.MediaClip.CreateFromFileAsync(await global::Windows.Storage.StorageFile.GetFileFromPathAsync(output));
            Assert.AreEqual(3.0, clip.OriginalDuration.TotalSeconds, 0.25);
        }
        finally { folder.Delete(true); }
    }

    // ---- Recording session ------------------------------------------------------------------------

    /// <summary>Accepts any file. These tests are about frames and timing, not about the video format.</summary>
    internal sealed class AcceptingVerifier : IVideoVerifier
    {
        public Task VerifyAsync(string path, CancellationToken token) => Task.CompletedTask;
    }

    private sealed class RecordingEncoder : IFrameEncoder
    {
        public int Frames { get; private set; }
        public Task EncodeAsync(IReadOnlyList<(TimeSpan At, string Path)> frames, TimeSpan end, string temporary, CancellationToken token)
        {
            Frames = frames.Count;
            return Task.CompletedTask;
        }
    }

    /// <summary>Time never advances and every delay ends at once. Every captured frame therefore has the same timestamp.</summary>
    private sealed class FrozenClock : TimeProvider
    {
        public override long GetTimestamp() => 1000;
        public override long TimestampFrequency => 1000;
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new Immediate(callback, state);
            timer.Change(dueTime, period);
            return timer;
        }

        private sealed class Immediate(TimerCallback callback, object? state) : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                if (dueTime != Timeout.InfiniteTimeSpan) ThreadPool.QueueUserWorkItem(_ => callback(state));
                return true;
            }
            public void Dispose() { }
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private static Settings Fast(int queue = 8) => new() { FramesPerSecond = 30, QueueCapacity = queue, FinalizationTimeoutMs = 5000 };

    [TestMethod]
    public async Task WithoutAnySafeFrameTheRecordingIsRefused()
    {
        var folder = Directory.CreateTempSubdirectory("TalosStep-rec-");
        try
        {
            var session = new RecordingSession(Fast(), TimeProvider.System, folder.FullName,
                _ => throw new InvalidOperationException("capture refused"), new RecordingEncoder(), new AcceptingVerifier());
            await Task.Delay(300, TestContext.CancellationToken);
            await Assert.ThrowsExactlyAsync<InfrastructureException>(() => session.FinishAsync(Path.Combine(folder.FullName, "x.mp4")));
            Assert.IsTrue(session.Dropped > 0);
            Assert.IsFalse(Directory.Exists(Path.Combine(folder.FullName, ".frames")));
        }
        finally { folder.Delete(true); }
    }

    [TestMethod]
    public async Task FramesWithTheSameTimestampAreCountedAsDropped()
    {
        var folder = Directory.CreateTempSubdirectory("TalosStep-rec-");
        try
        {
            var encoder = new RecordingEncoder();
            var session = new RecordingSession(Fast(), new FrozenClock(), folder.FullName,
                _ => Task.FromResult(new byte[] { 1, 2, 3 }), encoder, new AcceptingVerifier());
            await Task.Delay(300, TestContext.CancellationToken);
            await session.FinishAsync(Path.Combine(folder.FullName, "x.mp4"));
            Assert.AreEqual(1, encoder.Frames);
            Assert.IsTrue(session.Dropped > 0);
        }
        finally { folder.Delete(true); }
    }

    [TestMethod]
    public async Task AFullQueueDropsNewFramesInsteadOfBlockingTheCapture()
    {
        var folder = Directory.CreateTempSubdirectory("TalosStep-rec-");
        var frames = Directory.CreateDirectory(Path.Combine(folder.FullName, ".frames"));
        // The first frame cannot be written, so the reader stops and the one-slot queue stays full.
        var blocker = new FileStream(Path.Combine(frames.FullName, "00000000.png"), FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        try
        {
            var session = new RecordingSession(Fast(queue: 1), TimeProvider.System, folder.FullName,
                _ => Task.FromResult(new byte[] { 1, 2, 3 }), new RecordingEncoder(), new AcceptingVerifier());
            await Task.Delay(500, TestContext.CancellationToken);
            Assert.IsTrue(session.Dropped > 0, "The capture loop must keep running while the queue is full.");
            blocker.Dispose();
            await Assert.ThrowsExactlyAsync<IOException>(() => session.FinishAsync(Path.Combine(folder.FullName, "x.mp4")));
        }
        finally
        {
            blocker.Dispose();
            folder.Delete(true);
        }
    }
}
