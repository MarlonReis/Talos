using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Gherkin;
using TalosStep.Lifecycle;

namespace TalosStep.Integration;

public sealed partial class ApplicationLifecycleFeatureTests
{
    protected override Task RunCaseAsync(string file,string id)=>RunLifecycleAsync(Load(file,id));

    private sealed class State
    {
        public List<LifecycleEvent> Events {get;}=[];
        public string Title {get;}="Service "+Guid.NewGuid().ToString("N");
        public required string Log {get;init;}
        public Exception? Error {get;set;}
        public bool After {get;set;}
    }

    private async Task RunLifecycleAsync(ScenarioCase item)
    {
        var exe=Fixture.Helper;
        var definitions=new Bindings<State>()
            .Define("a new test attempt with an empty event log",(c,_)=>Assert.AreEqual(0,c.Events.Count))
            .Define("a setup script that exits successfully",(_,_)=>Assert.IsTrue(File.Exists(exe)))
            .Define("a dependency that opens its main window after 1 second",(_,_)=>Assert.IsTrue(File.Exists(exe)))
            .Define("an owned dependency without the expected window",(_,_)=>Assert.IsTrue(File.Exists(exe)))
            .Define("a running application and these after-exit commands",(c,s)=>
            {
                Assert.AreEqual(3,s.Table.Length);
                Assert.AreEqual("export.exe",s.Table[1][1]);
                Assert.AreEqual("finalize.exe",s.Table[2][1]);
                c.After=true;
            })
            .Define("I start the test with the \"(.+)\" policy",(m,_)=>m.Groups[1].Value,async (c,policy,ct)=>
            {
                var life=ApplicationLifecycle.Configure().BeforeLaunch(setup=>
                {
                    var server=setup.Run(exe,"exit","0").Start(exe,"window",c.Title,"1000");
                    return policy switch
                    {
                        "fixed delay of 3s"=>server.WaitFor(TimeSpan.FromSeconds(3)),
                        "window within 10s"=>server.WaitForWindow(c.Title,TimeSpan.FromSeconds(10)),
                        _=>throw new FormatException("Unknown policy.")
                    };
                }).Build();
                await life.RunAsync(exe,["exit","0"],cancellationToken:ct,onEvent:c.Events.Add);
            })
            .Define("the readiness deadline expires",(_,s)=>s,async (c,_,ct)=>
            {
                var life=ApplicationLifecycle.Configure()
                    .BeforeLaunch(s=>s.Start(exe,"pause").WaitForWindow(c.Title,TimeSpan.FromMilliseconds(500)))
                    .AfterExit(s=>s.Run(exe,"exit","0")).Build();
                c.Error=await Assert.ThrowsExactlyAsync<TimeoutException>(()=>
                    life.RunAsync(exe,["exit","0"],cancellationToken:ct,onEvent:c.Events.Add));
            })
            .Define("the test fails and the application exits",(_,s)=>s,async (c,_,ct)=>
            {
                Assert.IsTrue(c.After);
                var life=ApplicationLifecycle.Configure().AfterExit(s=>
                    s.Run(exe,"write",c.Log,"export").Run(exe,"write",c.Log,"finalize")).Build();
                c.Error=await Assert.ThrowsExactlyAsync<InvalidOperationException>(()=>
                    life.RunAsync(exe,["pause"],(_,_)=>Task.FromException(new InvalidOperationException("Primary")),ct,c.Events.Add));
            })
            .Define("the application starts exactly once",(c,_)=>Assert.AreEqual(1,c.Events.Count(e=>e.State=="Started")))
            .Define("the start event follows \"(.+)\"",(m,_)=>m.Groups[1].Value,(c,signal,_)=>
            {
                var ready=c.Events.Single(e=>e.State=="Ready");
                Assert.IsTrue(c.Events.IndexOf(ready)<c.Events.FindIndex(e=>e.State=="Started"));
                Assert.IsTrue(ready.Duration.TotalSeconds>=(signal.StartsWith('3')?3:1));
                return Task.CompletedTask;
            })
            .Define("the application never starts",(c,_)=>Assert.IsFalse(c.Events.Any(e=>e.Phase=="Application")))
            .Define("no after-exit command runs",(c,_)=>Assert.IsFalse(c.Events.Any(e=>e.Phase=="After")))
            .Define("the owned dependency is released",(c,_)=>Assert.AreEqual("Cleanup",c.Events[^1].Phase))
            .Define("both commands run once in the given order after exit",(c,_)=>
            {
                Assert.IsTrue(File.ReadAllLines(c.Log).SequenceEqual(new[]{"export","finalize"}));
                Assert.AreEqual(2,c.Events.Count(e=>e.Phase=="After"));
                Assert.IsTrue(c.Events.FindLastIndex(e=>e.Phase=="Application")<c.Events.FindIndex(e=>e.Phase=="After"));
            })
            .Define("the original test failure remains the primary result",(c,_)=>Assert.AreEqual("Primary",c.Error?.Message));
        var execute=definitions.Resolve(item);
        var log=Path.GetTempFileName();
        try {await execute(new State {Log=log},TestContext.CancellationToken);}
        finally {File.Delete(log);}
    }
}
