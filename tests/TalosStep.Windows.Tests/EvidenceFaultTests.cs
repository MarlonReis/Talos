using System.Drawing;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Core;
using TalosStep.Lifecycle;
using TalosStep.Tests;

namespace TalosStep.Integration;

[TestClass]
public sealed class EvidenceFaultTests
{
    public TestContext TestContext { get; set; }=null!;
    private static AttemptId Attempt() => new(Guid.NewGuid().ToString("N"),"recovery",1);
    private static Settings Options() => new()
    {
        Application=Fixture.Demo, MainWindow="XML Validator", ReadyControl="#XmlPath",
        EvidenceDirectory=Fixture.Evidence, StepTimeoutMs=1500, FinalizationTimeoutMs=10000
    };
    private static Command Check(string selector) =>
        new(Operation.Display,selector,null,[],new StepOrigin("Then","Observe the response"));

    private sealed class BrokenEncoder : IFrameEncoder
    {
        public bool Invoked { get; private set; }
        public async Task EncodeAsync(IReadOnlyList<(TimeSpan At,string Path)> frames,TimeSpan end,
            string temporary,CancellationToken token)
        {
            Invoked=true;
            await File.WriteAllBytesAsync(temporary,new byte[]{1,2,3},token);
            throw new IOException("Simulated encoder failure.");
        }
    }

    [TestMethod]
    [TestCategory("Recovery")]
    public async Task CancelDuringCaptureAndReleaseDesktop()
    {
        using var cancellation=CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);
        var plan=Talos.Application(Fixture.Demo).MainWindow("XML Validator").ReadyWhen("#XmlPath")
            .Evidence(e=>e.Mask("XmlPath").Directory(Fixture.Evidence).AlwaysRecordVideo())
            .Build().BusinessCase("cancel-recording");
        plan.Arrange(new StepOrigin("When","Cancel the recording"),async token=>
        {
            await Task.Delay(400,token);
            cancellation.Cancel();
            token.ThrowIfCancellationRequested();
        });
        plan.Act(new StepOrigin("When","Do not submit a cancelled form"),ui=>ui.Click("#Validate"));
        var result=await plan.TryRunAsync(cancellation.Token);
        Assert.AreEqual(Outcome.Cancelled,result.Status);
        Assert.IsFalse(result.Steps.Any(s=>s.Operation==Operation.Click));
        Assert.IsNotNull(result.Manifest);
        string directory=Path.GetDirectoryName(result.Manifest)!;
        Assert.IsFalse(Directory.Exists(Path.Combine(directory,".frames")));
        Assert.IsFalse(File.Exists(Path.Combine(directory,".pending.mp4")));
        using var lease=Desktop.Reserve();
    }

    [TestMethod]
    [TestCategory("Recovery")]
    public async Task EncoderFailurePreservesAssertionAndRemovesPartialMedia()
    {
        var encoder=new BrokenEncoder();
        var executor=new WindowsExecutor(Options() with {Video=Recording.Always},[],false,
            ApplicationLifecycle.Configure().Build(),["XmlPath"],TimeProvider.System) { Encoder=encoder };
        var result=await executor.ExecuteAsync(Attempt(),[Check("Intentionally absent")],TestContext.CancellationToken);
        Assert.IsTrue(encoder.Invoked);
        Assert.AreEqual(Outcome.TimedOut,result.Status);
        Assert.IsTrue(result.Error is TimeoutException);
        Assert.IsTrue(result.Warnings.Contains("EvidenceUnavailable"));
        Assert.IsNotNull(result.Manifest);
        Assert.AreEqual(0,Directory.GetFiles(Path.GetDirectoryName(result.Manifest)!,"*.mp4").Length);
    }

    [TestMethod]
    [TestCategory("Recovery")]
    public async Task SecondRunnerCannotAcquireTheSameDesktop()
    {
        using var lease=Desktop.Reserve();
        var result=await Talos.Application(Fixture.Demo).Window("XML Validator")
            .Click("#Validate").TryRunAsync(TestContext.CancellationToken);
        Assert.AreEqual(Outcome.InfrastructureError,result.Status);
        Assert.AreEqual(0,result.Steps.Count);
        Assert.IsNull(result.Manifest);
    }

    [TestMethod]
    [TestCategory("Recovery")]
    public void MovingWindowOrMaskRejectsFrameBeforeEncoding()
    {
        var area = new Rectangle(100, 100, 64, 32);
        var mask = new Rectangle(5, 4, 30, 10);
        Frame Secret(Size size) { var frame = Frame.Solid(size.Width, size.Height, Color.White); Paint(frame, mask, Color.Red); return frame; }
        void Refuses(WindowSnapshot before, WindowSnapshot after, Func<Size, Frame>? grab = null)
        {
            var window = new SyntheticWindow { OnMeasure = i => i == 0 ? before : after, OnGrab = grab ?? Secret };
            var failure = Assert.ThrowsExactly<InfrastructureException>(() => new FrameGrabber(window, window, new BlackoutMasker()).Grab());
            Assert.AreEqual("EvidenceUnavailable: window geometry changed.", failure.Message);
        }
        var steady = new WindowSnapshot(area, [mask]);
        Refuses(steady, new WindowSnapshot(area with { X = 105 }, [mask]));
        Refuses(steady, new WindowSnapshot(area, [mask with { X = 6 }]));
        Refuses(steady, new WindowSnapshot(area, [mask, mask]));
        Refuses(steady, steady, size => Frame.Solid(size.Width + 1, size.Height, Color.White));
        Refuses(steady, steady, size => Frame.Solid(size.Width, size.Height + 1, Color.White));
        var window = new SyntheticWindow { OnMeasure = _ => steady, OnGrab = Secret };
        var masked = Expect.Succeeds(() => new FrameGrabber(window, window, new BlackoutMasker()).Grab());
        for (int y = 0; y < masked.Height; y++)
            for (int x = 0; x < masked.Width; x++)
                Assert.AreEqual((mask.Contains(x, y) ? Color.Black : Color.White).ToArgb(), masked.Pixel(x, y).ToArgb());
    }

    private static void Paint(Frame frame, Rectangle region, Color color)
    {
        for (int y = region.Top; y < region.Bottom; y++)
            for (int x = region.Left; x < region.Right; x++)
            {
                int at = (y * frame.Width + x) * 4;
                (frame.Bgra[at], frame.Bgra[at + 1], frame.Bgra[at + 2]) = (color.B, color.G, color.R);
            }
    }

    [TestMethod]
    [TestCategory("Recovery")]
    public async Task UnconfirmedExitBlocksPostActionsAndWorkerReuse()
    {
        var directory=Directory.CreateTempSubdirectory("TalosStep-post-");
        string marker=Path.Combine(directory.FullName,"forbidden.txt");
        try
        {
            var app=ProcessCommand.Create(Fixture.Helper,["pause"]);
            var export=ProcessCommand.Create(Fixture.Helper,["write",marker,"export"]);
            var lifecycle=new ApplicationLifecycle(
                [new SetupStep(StepKind.FixedDelay,app,TimeSpan.FromMilliseconds(200))],
                [export],null,TimeSpan.FromSeconds(30),TimeSpan.FromSeconds(5),TimeSpan.FromSeconds(5))
                { ConfirmExit=_=>false };
            var guard=new WorkerHealth();
            var executor=new WindowsExecutor(Options(),[],false,lifecycle,[],TimeProvider.System){Health=guard};
            var first=await executor.ExecuteAsync(Attempt(),[Check("#Validate")],TestContext.CancellationToken);
            Assert.AreEqual(Outcome.TimedOut,first.Status);
            Assert.IsFalse(File.Exists(marker));
            Assert.IsNotNull(first.Manifest);
            string manifest=File.ReadAllText(first.Manifest);
            Assert.IsTrue(manifest.Contains("ExitUnconfirmed",StringComparison.Ordinal));
            Assert.IsTrue(manifest.Contains("Cleanup",StringComparison.Ordinal));
            var second=await executor.ExecuteAsync(Attempt(),[Check("#Validate")],TestContext.CancellationToken);
            Assert.AreEqual(Outcome.InfrastructureError,second.Status);
            Assert.IsNull(second.Manifest);
            Assert.AreEqual(0,second.Steps.Count);
        }
        finally {directory.Delete(true);}
    }
}
