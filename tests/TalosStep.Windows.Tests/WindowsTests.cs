using System.IO;
using System.Diagnostics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Core;
using TalosStep.Lifecycle;

namespace TalosStep.Integration;

[TestClass]
public sealed class WindowsTests
{
    public TestContext TestContext { get; set; }=null!;
    [TestMethod]
    public void PathsFailBeforeSideEffects()
    {
        Assert.ThrowsExactly<ArgumentException>(()=>Talos.Application("relative.exe").MainWindow("Demo").Build());
        Assert.ThrowsExactly<ArgumentException>(()=>ApplicationLifecycle.Configure().BeforeLaunch(x=>x.Run("relative.exe")));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(()=>ApplicationLifecycle.Configure().BeforeLaunch(x=>x.WaitFor(TimeSpan.Zero)));
        Assert.ThrowsExactly<FileNotFoundException>(()=>ApplicationLifecycle.Configure().Build()
            .ValidateLaunch(Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".exe")));
    }

    [TestMethod]
    [TestCategory("Console")]
    public async Task BoundedConsoleDrainsBothStreams()
    {
        var result=await Talos.Console(Fixture.Helper).WithLifecycle(Fixture.Prompt()).Arguments("flood").ExpectExitCode(7)
            .OutputContains("OOO").ErrorContains("EEE").Limit(256).RunAsync(TestContext.CancellationToken);
        Assert.IsTrue(result.Truncated);
        Assert.AreEqual(256,result.StandardError.Length);
        Assert.AreEqual(256,result.StandardOutput.Length);
    }

    [TestMethod]
    public async Task ACancelledReadinessProbeDoesNotOpenTheTarget()
    {
        var events=new List<LifecycleEvent>();
        var plan=ApplicationLifecycle.Configure()
            .BeforeLaunch(setup=>setup.WaitUntil(async token=>{await Task.Delay(5000,token);return true;},TimeSpan.FromMilliseconds(200)))
            .Build();
        await Assert.ThrowsExactlyAsync<TimeoutException>(()=>plan.RunAsync(Fixture.Helper,["exit","0"],onEvent:events.Add));
        Assert.IsFalse(events.Any(e=>e.Phase=="Application"));
    }

    [TestMethod]
    public async Task AfterExitFailureDoesNotHidePrimaryFailure()
    {
        var events=new List<LifecycleEvent>();
        var plan=ApplicationLifecycle.Configure().AfterExit(a=>a.Run(Fixture.Helper,"exit","7").Run(Fixture.Helper,"exit","0")).Build();
        var error=await Assert.ThrowsExactlyAsync<InvalidOperationException>(()=>plan.RunAsync(Fixture.Helper,["exit","2"],onEvent:events.Add));
        Assert.IsTrue(error.Message.Contains("ApplicationFailed",StringComparison.Ordinal));
        Assert.AreEqual(2,events.Count(e=>e.Phase=="After"));
        Assert.IsTrue(error.Data["SecondaryErrors"] is Exception[] {Length:1});
    }

    [TestMethod]
    [TestCategory("Desktop")]
    [TestCategory("Registration")]
    public async Task RegistrationScopesAndDetach()
    {
        using var process=Process.Start(new ProcessStartInfo(Fixture.Demo,"--registration"){UseShellExecute=false})!;
        try
        {
            var plan=Talos.Application(Fixture.Demo).AttachToWindow("Registration");
            var result=await plan.ShouldBeEnabled("Validação")
                .Within("Address",area=>area.Click("Save"))
                .InDialog("Confirmation",dialog=>dialog.Click("Yes"))
                .ShouldDisplay("Address saved").RunAsync(TestContext.CancellationToken);
            Assert.AreEqual(Outcome.Passed,result.Status);
            Assert.IsFalse(process.HasExited);
        }
        finally
        {
            if(!process.HasExited) {process.CloseMainWindow();if(!process.WaitForExit(3000)) process.Kill(true);}
        }
    }

    [TestMethod]
    [TestCategory("Desktop")]
    [TestCategory("Registration")]
    public async Task MatchingExternalWindowsAreRejected()
    {
        var processes=new List<Process>();
        try
        {
            for(int i=0;i<2;i++)
            {
                var process=Process.Start(new ProcessStartInfo(Fixture.Demo,"--registration"){UseShellExecute=false})!;
                processes.Add(process);
                Fixture.WaitForMainWindow(process,TimeSpan.FromSeconds(15));
            }
            var result=await Talos.Application(Fixture.Demo).AttachToWindow("Registration")
                .Click("Save").TryRunAsync(TestContext.CancellationToken);
            Assert.IsTrue(result.Error?.Message.Contains("AmbiguousElement",StringComparison.Ordinal)==true);
            Assert.AreEqual(0,result.Steps.Count);
            Assert.IsTrue(processes.All(p=>!p.HasExited));
        }
        finally
        {
            foreach(var process in processes)
            {
                if(!process.HasExited) {process.CloseMainWindow();if(!process.WaitForExit(3000))process.Kill(true);}
                process.Dispose();
            }
        }
    }

    [TestMethod]
    [TestCategory("Media")]
    [TestCategory("Proof")]
    public async Task AControlledFailureProducesProtectedEvidence()
    {
        var secret="private-synthetic-marker";
        var result=await Talos.Configure().Application(Fixture.Demo).ReadyWhen("#XmlPath")
            .StepTimeout(TimeSpan.FromSeconds(2))
            .Evidence(e=>e.Directory(Fixture.Evidence).Mask("XmlPath").AlwaysRecordVideo().ScreenshotOnFailure())
            .Window("#MainWindow").Fill("#XmlPath",secret).ShouldDisplay("Missing response")
            .TryRunAsync(TestContext.CancellationToken);
        Assert.AreEqual(Outcome.TimedOut,result.Status);
        Assert.IsNotNull(result.Manifest);
        string folder=Path.GetDirectoryName(result.Manifest)!;
        foreach(var file in new[]{"failure.png","recording.mp4","manifest.json","steps.jsonl"})
        {
            string path=Path.Combine(folder,file);
            Assert.IsTrue(new FileInfo(path).Length>0);
            if(file.StartsWith("steps",StringComparison.Ordinal) || file.StartsWith("manifest",StringComparison.Ordinal))
                Assert.IsFalse(File.ReadAllText(path).Contains(secret,StringComparison.Ordinal));
            TestContext.AddResultFile(path);
        }
    }
}
