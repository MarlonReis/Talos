using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Core;
using TalosStep.Lifecycle;

namespace TalosStep.Integration;

[TestClass]
public sealed class RecoveryTests
{
    public TestContext TestContext {get;set;}=null!;

    [TestMethod]
    [TestCategory("Desktop")]
    public async Task DelayedWinFormsResponseDoesNotRepeatTheClick()
    {
        var suite=Talos.Application(Fixture.Helper).Arguments("form").MainWindow("Test controls")
            .ReadyWhen("Submit").PollEvery(TimeSpan.FromMilliseconds(40)).Build();
        var result=await suite.Direct("form")
            .Click("Submit").ShouldDisplay("Submitted once").ShouldNotDisplay("Duplicate submission")
            .RunAsync(TestContext.CancellationToken);
        Assert.AreEqual(1,result.Steps.Count(s=>s.Operation==Operation.Click));
        Assert.AreEqual(Outcome.Passed,result.Status);
    }

    [TestMethod]
    [TestCategory("Desktop")]
    public async Task MissingMaskRejectsCaptureBeforeInput()
    {
        var result=await Talos.Application(Fixture.Demo).ReadyWhen("#XmlPath")
            .Evidence(e=>e.ScreenshotOnFailure().Mask("AbsentSecret"))
            .Window("XML Validator").Click("Validate").TryRunAsync(TestContext.CancellationToken);
        Assert.AreEqual(Outcome.InfrastructureError,result.Status);
        Assert.AreEqual(0,result.Steps.Count);
        Assert.IsNotNull(result.Manifest);
        Assert.IsFalse(File.Exists(Path.Combine(Path.GetDirectoryName(result.Manifest)!,"failure.png")));
    }

    [TestMethod]
    public async Task ExternalScriptNeedsAnExplicitInterpreter()
    {
        string script=Path.Combine(Fixture.Root,"examples","scripts","prepare.sh");
        var events=new List<LifecycleEvent>();
        var life=ApplicationLifecycle.Configure().BeforeLaunch(x=>x.Run(script)).Build();
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(()=>
            life.RunAsync(Fixture.Helper,["exit","0"],onEvent:events.Add));
        Assert.AreEqual(0,events.Count);
    }

    [TestMethod]
    public async Task EachInvocationGetsAFreshToken()
    {
        var life=ApplicationLifecycle.Configure().Build();
        var tokens=new HashSet<string?>();
        for(int i=0;i<2;i++)
            await life.RunAsync(Fixture.Helper,["exit","0"],onEvent:e=>tokens.Add(e.AttemptToken));
        Assert.AreEqual(2,tokens.Count);
        Assert.IsFalse(tokens.Contains(null));
    }

    [TestMethod]
    [TestCategory("Proof")]
    public async Task CleanExitStillFailsIfExportFails()
    {
        var events=new List<LifecycleEvent>();
        var plan=ApplicationLifecycle.Configure().AfterExit(x=>x.Run(Fixture.Helper,"exit","7")
            .Run(Fixture.Helper,"exit","0")).Build();
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(()=>
            plan.RunAsync(Fixture.Helper,["exit","0"],onEvent:events.Add));
        Assert.AreEqual("Passed",events[^1].State);
        Assert.AreEqual(2,events.Count(e=>e.Phase=="After"));
    }
}
