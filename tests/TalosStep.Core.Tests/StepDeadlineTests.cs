using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Core;

namespace TalosStep.Tests;

/// <summary>The polling engine against an exact clock: what happens at, just before and just after a limit, and how waits are chosen.</summary>
[TestClass]
public sealed class StepDeadlineTests
{
    private static readonly Command Check = new(Operation.Display, "Accepted", null, [], new("Then", "accepted"));
    private static readonly Command Click = new(Operation.Click, "#Validate", null, [], new("When", "validate"));
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(100);

    private sealed class Driver(Func<int, Probe> script) : IUiDriver
    {
        public int Calls { get; private set; }
        public ValueTask<Probe> TryAsync(Command command, CancellationToken token) => ValueTask.FromResult(script(++Calls));
    }

    private sealed class Strategy(Func<int, TimeSpan, TimeSpan> next) : IWaitStrategy
    {
        public List<(int Check, TimeSpan Interval)> Asked { get; } = [];
        public TimeSpan Next(int check, TimeSpan interval)
        {
            Asked.Add((check, interval));
            return next(check, interval);
        }
    }

    // The first query happens at 0 ms, then one every 100 ms. The fourth query is at 300 ms.
    private static Driver CompletesAtTheFourthQuery() => new(call => call == 4 ? Probe.Complete : Probe.Retry);

    [TestMethod]
    public async Task ExecuteAsync_ACheckThatCompletesOneMillisecondBeforeTheLimit_Passes()
    {
        var clock = new ManualClock();
        var driver = CompletesAtTheFourthQuery();
        var task = new PollingEngine(clock, Interval).ExecuteAsync(driver, Check, TimeSpan.FromMilliseconds(301), CancellationToken.None).Finishes();
        clock.Advance(TimeSpan.FromMilliseconds(301));
        await task;
        Assert.AreEqual(4, driver.Calls);
    }

    [TestMethod]
    public async Task ExecuteAsync_ACheckThatWouldCompleteExactlyAtTheLimit_TimesOutWithoutAnotherQuery()
    {
        var clock = new ManualClock();
        var driver = CompletesAtTheFourthQuery();
        var task = new PollingEngine(clock, Interval).ExecuteAsync(driver, Check, TimeSpan.FromMilliseconds(300), CancellationToken.None).Finishes();
        clock.Advance(TimeSpan.FromMilliseconds(300));
        var failure = await Assert.ThrowsExactlyAsync<TimeoutException>(() => task);
        Assert.AreEqual("Step deadline exceeded.", failure.Message);
        Assert.AreEqual(3, driver.Calls);
    }

    [TestMethod]
    public async Task ExecuteAsync_ACheckThatNeverCompletes_StopsAtTheLimitAndNeverQueriesAfterIt()
    {
        var clock = new ManualClock();
        var driver = new Driver(_ => Probe.Retry);
        var task = new PollingEngine(clock, Interval).ExecuteAsync(driver, Check, TimeSpan.FromSeconds(1), CancellationToken.None).Finishes();
        clock.Advance(TimeSpan.FromSeconds(5));
        await Assert.ThrowsExactlyAsync<TimeoutException>(() => task);
        Assert.AreEqual(10, driver.Calls);
    }

    [TestMethod]
    public async Task ExecuteAsync_WhenLessTimeIsLeftThanTheInterval_TheLastWaitIsCutToTheTimeLeft()
    {
        var clock = new ManualClock();
        var task = new PollingEngine(clock, Interval).ExecuteAsync(new Driver(_ => Probe.Retry), Check, TimeSpan.FromMilliseconds(250), CancellationToken.None).Finishes();
        clock.Advance(TimeSpan.FromMilliseconds(250));
        await Assert.ThrowsExactlyAsync<TimeoutException>(() => task);
        // The first value is the step limit. The waits follow: two full intervals, then the 50 ms that were left.
        CollectionAssert.AreEqual(new[] { 250, 100, 100, 50 }, clock.DueTimes.Select(t => (int)t.TotalMilliseconds).ToArray());
    }

    [TestMethod]
    public async Task ExecuteAsync_AnActionThatMayHaveBeenSent_IsNotRepeatedEvenWithTimeLeft()
    {
        var driver = new Driver(_ => Probe.DispatchUnknown);
        var clock = new ManualClock();
        var task = new PollingEngine(clock, Interval).ExecuteAsync(driver, Click, TimeSpan.FromSeconds(10), CancellationToken.None).Finishes();
        // The clock moves so that a repeated send would end in a timeout instead of waiting for ever.
        clock.Advance(TimeSpan.FromSeconds(11));
        await Assert.ThrowsExactlyAsync<DispatchException>(() => task);
        Assert.AreEqual(1, driver.Calls);
    }

    [TestMethod]
    public async Task ExecuteAsync_WithTheDefaultStrategy_WaitsTheFullIntervalBetweenQueries()
    {
        var clock = new ManualClock();
        var task = new PollingEngine(clock, Interval).ExecuteAsync(CompletesAtTheFourthQuery(), Check, TimeSpan.FromSeconds(10), CancellationToken.None).Finishes();
        clock.Advance(TimeSpan.FromSeconds(1));
        await task;
        CollectionAssert.AreEqual(new[] { 10000, 100, 100, 100 }, clock.DueTimes.Select(t => (int)t.TotalMilliseconds).ToArray());
    }

    [TestMethod]
    public async Task ExecuteAsync_WithACustomStrategy_AsksForEachPauseWithTheQueryNumberAndTheInterval()
    {
        var clock = new ManualClock();
        var strategy = new Strategy((check, _) => TimeSpan.FromMilliseconds(100 / (check + 1)));
        var task = new PollingEngine(clock, Interval, strategy).ExecuteAsync(CompletesAtTheFourthQuery(), Check, TimeSpan.FromSeconds(10), CancellationToken.None).Finishes();
        clock.Advance(TimeSpan.FromSeconds(1));
        await task;
        CollectionAssert.AreEqual(new[] { (1, Interval), (2, Interval), (3, Interval) }, strategy.Asked);
        // The strategy chose 50, 33 and 25 ms. The engine waited exactly that long each time.
        CollectionAssert.AreEqual(new[] { 50, 33, 25 }, clock.DueTimes.Skip(1).Select(t => (int)t.TotalMilliseconds).ToArray());
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(-5)]
    [DataRow(101)]
    public async Task ExecuteAsync_WhenTheStrategyReturnsAPauseOutsideTheIntervalRange_Fails(int milliseconds)
    {
        var strategy = new Strategy((_, _) => TimeSpan.FromMilliseconds(milliseconds));
        var clock = new ManualClock();
        var task = new PollingEngine(clock, Interval, strategy).ExecuteAsync(new Driver(_ => Probe.Retry), Check, TimeSpan.FromSeconds(1), CancellationToken.None).Finishes();
        // The clock moves so that a pause which is wrongly accepted ends in a timeout instead of waiting for ever.
        clock.Advance(TimeSpan.FromSeconds(2));
        var failure = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => task);
        Assert.AreEqual("The wait strategy returned a pause outside the allowed range.", failure.Message);
    }

    [TestMethod]
    public async Task ExecuteAsync_WhenTheStrategyReturnsExactlyTheInterval_Waits()
    {
        var clock = new ManualClock();
        var strategy = new Strategy((_, interval) => interval);
        var task = new PollingEngine(clock, Interval, strategy).ExecuteAsync(CompletesAtTheFourthQuery(), Check, TimeSpan.FromSeconds(10), CancellationToken.None).Finishes();
        clock.Advance(TimeSpan.FromSeconds(1));
        await task;
        Assert.AreEqual(3, strategy.Asked.Count);
    }

    [TestMethod]
    public async Task ExecuteAsync_WhenTheClockReachesTheLimitDuringTheQuery_TimesOutEvenThoughTheQueryCompleted()
    {
        // The clock reaches the limit but no timer fires. The engine must read the clock itself.
        var clock = new SilentClock();
        var driver = new Driver(_ =>
        {
            clock.Set(TimeSpan.FromSeconds(1));
            return Probe.Complete;
        });
        var failure = await Assert.ThrowsExactlyAsync<TimeoutException>(() =>
            new PollingEngine(clock, Interval).ExecuteAsync(driver, Check, TimeSpan.FromSeconds(1), CancellationToken.None).Finishes());
        Assert.AreEqual("Step deadline exceeded.", failure.Message);
        Assert.AreEqual(1, driver.Calls);
    }

    [TestMethod]
    public async Task ExecuteAsync_WhenTheClockIsOneTickBeforeTheLimitDuringTheQuery_Passes()
    {
        var clock = new SilentClock();
        var driver = new Driver(call =>
        {
            // With one tick left a wait ends at once, so a repeated query is stopped here and not by a limit.
            Assert.AreEqual(1, call, "A completed step was queried again.");
            clock.Set(TimeSpan.FromSeconds(1) - TimeSpan.FromTicks(1));
            return Probe.Complete;
        });
        await new PollingEngine(clock, Interval).ExecuteAsync(driver, Check, TimeSpan.FromSeconds(1), CancellationToken.None).Finishes();
        Assert.AreEqual(1, driver.Calls);
    }

    [TestMethod]
    public async Task ExecuteAsync_WithADeadlineThatPassedWhileTheQueryRanAndAnAnswerToRetry_TimesOutWithoutWaiting()
    {
        var clock = new SilentClock();
        var driver = new Driver(_ =>
        {
            clock.Set(TimeSpan.FromSeconds(2));
            return Probe.Retry;
        });
        await Assert.ThrowsExactlyAsync<TimeoutException>(() =>
            new PollingEngine(clock, Interval).ExecuteAsync(driver, Check, TimeSpan.FromSeconds(1), CancellationToken.None).Finishes());
        Assert.AreEqual(1, driver.Calls);
    }

    [TestMethod]
    public void FixedWait_AnyQuery_ReturnsTheInterval()
    {
        var wait = new FixedWait();
        Assert.AreEqual(Interval, wait.Next(1, Interval));
        Assert.AreEqual(Interval, wait.Next(99, Interval));
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(201)]
    public async Task ExecuteAsync_WithAnIntervalOutsideTheRange_RefusesBeforeAnyQuery(int milliseconds)
    {
        var driver = new Driver(_ => Probe.Complete);
        await Assert.ThrowsExactlyAsync<ArgumentOutOfRangeException>(() =>
            new PollingEngine(new ManualClock(), TimeSpan.FromMilliseconds(milliseconds)).ExecuteAsync(driver, Check, TimeSpan.FromSeconds(1), CancellationToken.None).Finishes());
        Assert.AreEqual(0, driver.Calls);
    }

    [TestMethod]
    public async Task ExecuteAsync_WithAnIntervalOfExactlyTwoHundredMilliseconds_Runs()
    {
        var driver = new Driver(_ => Probe.Complete);
        await new PollingEngine(new ManualClock(), TimeSpan.FromMilliseconds(200)).ExecuteAsync(driver, Check, TimeSpan.FromSeconds(1), CancellationToken.None).Finishes();
        Assert.AreEqual(1, driver.Calls);
    }

    [TestMethod]
    public async Task ExecuteAsync_WithALimitOfZero_RefusesBeforeAnyQuery()
    {
        var driver = new Driver(_ => Probe.Complete);
        await Assert.ThrowsExactlyAsync<ArgumentOutOfRangeException>(() =>
            new PollingEngine(new ManualClock(), Interval).ExecuteAsync(driver, Check, TimeSpan.Zero, CancellationToken.None).Finishes());
        Assert.AreEqual(0, driver.Calls);
    }
}
