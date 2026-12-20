using System.Diagnostics;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Core;
using TalosStep.Lifecycle;

namespace TalosStep.Integration;

[TestClass]
public sealed class ReadinessTests
{
    public TestContext TestContext { get; set; }=null!;

    [TestMethod]
    [TestCategory("Desktop")]
    [DataRow("XML Validator","Validate")]
    [DataRow("#MainWindow","#Validate")]
    public async Task IgnoreSplashAndDispatchOnce(string window,string button)
    {
        var directory=Directory.CreateTempSubdirectory("TalosStep-start-");
        try
        {
            var file=Path.Combine(directory.FullName,"valid.xml");
            await File.WriteAllTextAsync(file,"<Demo id=\"2\" />",TestContext.CancellationToken);
            var result=await Talos.Application(Fixture.Demo).Arguments("--splash")
                .ReadyWhen("#XmlPath").Window(window).Fill("#XmlPath",file).Click(button)
                .ShouldDisplay("Accepted").ShouldDisplay("Clicks: 1")
                .RunAsync(TestContext.CancellationToken);
            Assert.AreEqual(1,result.Steps.Count(step=>step.Operation==Operation.Click));
            Assert.AreEqual(Outcome.Passed,result.Status);
        }
        finally {directory.Delete(true);}
    }

    [TestMethod]
    [TestCategory("Desktop")]
    public async Task DuplicateNamesNeedAPanel()
    {
        var result=await Talos.Application(Fixture.Demo).Arguments("--registration")
            .ReadyWhen("#Address").Window("Registration").Click("Save")
            .TryRunAsync(TestContext.CancellationToken);
        Assert.AreEqual(Outcome.Failed,result.Status);
        Assert.IsTrue(result.Error?.Message.StartsWith("AmbiguousElement",StringComparison.Ordinal)==true);
        Assert.AreEqual("InvalidOperationException",result.Steps.Single().State);
    }

    [TestMethod]
    [TestCategory("Desktop")]
    public async Task IgnoreWindowFromAnotherProcess()
    {
        var title="Source "+Guid.NewGuid().ToString("N");
        var info=new ProcessStartInfo(Fixture.Helper){UseShellExecute=false};
        info.ArgumentList.Add("window");
        info.ArgumentList.Add(title);
        using var external=Process.Start(info)!;
        try
        {
            Fixture.WaitForMainWindow(external,TimeSpan.FromSeconds(15));
            var events=new List<LifecycleEvent>();
            var life=ApplicationLifecycle.Configure().BeforeLaunch(x=>
                x.Start(Fixture.Helper,"window",title,"3000").WaitForWindow(title,TimeSpan.FromSeconds(30))).Build();
            await life.RunAsync(Fixture.Helper,["exit","0"],cancellationToken:TestContext.CancellationToken,onEvent:events.Add);
            var ready=events.Single(e=>e.State=="Ready");
            Assert.AreNotEqual((int?)external.Id,ready.ProcessId);
            Assert.IsTrue(ready.Duration>=TimeSpan.FromSeconds(3));
            Assert.IsFalse(external.HasExited);
        }
        finally
        {
            if(!external.HasExited)
            {
                external.CloseMainWindow();
                if(!external.WaitForExit(3000)) external.Kill(true);
            }
        }
    }

    [TestMethod]
    public async Task MinimumUptimePrecedesLaunch()
    {
        var events=new List<LifecycleEvent>();
        var delay=TimeSpan.FromSeconds(5);
        var plan=ApplicationLifecycle.Configure().BeforeLaunch(x=>x.Start(Fixture.Helper,"pause").WaitFor(delay)).Build();
        await plan.RunAsync(Fixture.Helper,["exit","0"],cancellationToken:TestContext.CancellationToken,onEvent:events.Add);
        Assert.IsTrue(events.Single(e=>e.State=="Ready").Duration>=delay);
        Assert.AreEqual("Started",events[1].State);
        Assert.AreEqual("Cleanup",events[^1].Phase);
    }

    [TestMethod]
    public async Task StaleMarkerCannotLaunchTarget()
    {
        var dir=Directory.CreateTempSubdirectory("TalosStep-marker-");
        try
        {
            var path=Path.Combine(dir.FullName,"ready");
            File.WriteAllText(path,"stale");
            string? currentToken=null;
            int observations=0;
            var plan=ApplicationLifecycle.Configure().BeforeLaunch(x=>x.Run(Fixture.Helper,"exit","0")
                .WaitUntil(()=>{observations++;return File.ReadAllText(path)==currentToken;},TimeSpan.FromSeconds(2))).Build();
            var events=new List<LifecycleEvent>();
            void Observe(LifecycleEvent item)
            {
                currentToken=item.AttemptToken;
                events.Add(item);
            }
            await Assert.ThrowsExactlyAsync<TimeoutException>(()=>plan.RunAsync(Fixture.Helper,["exit","0"],
                cancellationToken:TestContext.CancellationToken,onEvent:Observe));
            Assert.IsTrue(observations>0);
            Assert.IsFalse(events.Any(e=>e.Phase=="Application"));
            Assert.AreEqual("stale",File.ReadAllText(path));
            events.Clear();
            var previous=currentToken;
            await plan.RunAsync(Fixture.Helper,["exit","0"],cancellationToken:TestContext.CancellationToken,onEvent:e=>
            {
                Observe(e);
                if(e.Phase=="Before" && e.State=="Passed") File.WriteAllText(path,e.AttemptToken);
            });
            Assert.AreNotEqual(notExpected: previous, actual: currentToken);
            Assert.AreEqual(1,events.Count(e=>e.State=="Started"));
        }
        finally {dir.Delete(true);}
    }
}
