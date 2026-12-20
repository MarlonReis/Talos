using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Core;

namespace TalosStep.Tests;

[TestClass]
public sealed class PollingTests
{
    private sealed class Driver(params Probe[] values):IUiDriver
    {
        public int Calls {get;private set;}
        public ValueTask<Probe> TryAsync(Command command,CancellationToken token)=>ValueTask.FromResult(values[Calls++]);
    }

    private static readonly Command Click = new(Operation.Click,"Save",null,[],new("When","Save record"));
    private static readonly PollingEngine Engine = new(TimeProvider.System,TimeSpan.FromMilliseconds(1));

    [TestMethod]
    public async Task AnUncertainClickIsNeverRepeated()
    {
        var driver = new Driver(Probe.DispatchUnknown);
        await Assert.ThrowsExactlyAsync<DispatchException>(()=>Engine.ExecuteAsync(driver,Click,TimeSpan.FromSeconds(1),default).Finishes());
        Assert.AreEqual(1,driver.Calls);
    }

    [TestMethod]
    public async Task ReadOnlyChecksCanRetry()
    {
        var driver = new Driver(Probe.Retry,Probe.Retry,Probe.Complete);
        await Engine.ExecuteAsync(driver,Click with {Operation=Operation.Display},TimeSpan.FromSeconds(1),default).Finishes();
        Assert.AreEqual(3,driver.Calls);
    }

    [TestMethod]
    public async Task PreCancelledAttemptDoesNotDispatch()
    {
        var driver=new Driver();
        await Assert.ThrowsExactlyAsync<OperationCanceledException>(()=>Engine.ExecuteAsync(driver,Click,TimeSpan.FromSeconds(1),new(true)).Finishes());
        Assert.AreEqual(0,driver.Calls);
    }
}
