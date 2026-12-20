using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Core;

namespace TalosStep.Tests;

[TestClass]
public sealed class ExecutionTests
{
    private static readonly AttemptId Attempt = new("run", "case", 1);
    private static readonly Command Display = new(Operation.Display, "Status", null, [], new("Then", "Check"));

    private sealed class Driver(Func<int, CancellationToken, ValueTask<Probe>> reply) : IUiDriver
    {
        public int Calls { get; private set; }
        public ValueTask<Probe> TryAsync(Command command, CancellationToken token) => reply(++Calls, token);
    }

    private static RunResult Result(Outcome status, Exception? error = null) => new(Attempt, status, [], null, error, []);

    [TestMethod]
    public void ASuccessfulResultIsReturnedUnchanged()
    {
        var result = Result(Outcome.Passed);
        Assert.AreSame(result, result.EnsureSuccess());
    }

    [TestMethod]
    public void TheOriginalErrorIsRethrownWithItsType()
    {
        var result = Result(Outcome.Failed, new FormatException("original"));
        var thrown = Assert.ThrowsExactly<FormatException>(() => result.EnsureSuccess());
        Assert.AreEqual("original", thrown.Message);
    }

    [TestMethod]
    public void AnErrorBeatsTheStatusWhenBothAreSet()
    {
        var result = Result(Outcome.TimedOut, new TimeoutException("deadline"));
        Assert.ThrowsExactly<TimeoutException>(() => result.EnsureSuccess());
    }

    [TestMethod]
    [DataRow(Outcome.Failed)]
    [DataRow(Outcome.TimedOut)]
    [DataRow(Outcome.Cancelled)]
    [DataRow(Outcome.InfrastructureError)]
    public void AnUnsuccessfulStatusWithoutAnErrorStillFails(Outcome status)
    {
        var thrown = Assert.ThrowsExactly<InvalidOperationException>(() => Result(status).EnsureSuccess());
        Assert.AreEqual(status.ToString(), thrown.Message);
    }

    [TestMethod]
    [DataRow(0, 1000)]
    [DataRow(-5, 1000)]
    [DataRow(201, 1000)]
    [DataRow(50, 0)]
    [DataRow(50, -1)]
    public async Task InvalidIntervalsAndTimeoutsAreRejectedBeforeAnyProbe(int intervalMs, int timeoutMs)
    {
        var driver = new Driver((_, _) => ValueTask.FromResult(Probe.Complete));
        var engine = new PollingEngine(TimeProvider.System, TimeSpan.FromMilliseconds(intervalMs));
        await Assert.ThrowsExactlyAsync<ArgumentOutOfRangeException>(() =>
            engine.ExecuteAsync(driver, Display, TimeSpan.FromMilliseconds(timeoutMs), CancellationToken.None).Finishes());
        Assert.AreEqual(0, driver.Calls);
    }

    [TestMethod]
    public async Task TheMaximumIntervalIsAccepted()
    {
        var driver = new Driver((_, _) => ValueTask.FromResult(Probe.Complete));
        var engine = new PollingEngine(TimeProvider.System, TimeSpan.FromMilliseconds(200));
        await engine.ExecuteAsync(driver, Display, TimeSpan.FromSeconds(1), CancellationToken.None).Finishes();
        Assert.AreEqual(1, driver.Calls);
    }

    [TestMethod]
    public async Task ARetryingProbeEndsWithATimeoutWhenTheDeadlinePasses()
    {
        var clock = new ManualClock();
        var driver = new Driver((_, _) => ValueTask.FromResult(Probe.Retry));
        var engine = new PollingEngine(clock, TimeSpan.FromMilliseconds(40));
        var run = engine.ExecuteAsync(driver, Display, TimeSpan.FromMilliseconds(100), CancellationToken.None).Finishes();
        await clock.PumpAsync(run.ContinueWith(_ => { }, TaskScheduler.Default), TimeSpan.FromMilliseconds(7));
        var error = await Assert.ThrowsExactlyAsync<TimeoutException>(() => run);
        Assert.AreEqual("Step deadline exceeded.", error.Message);
        Assert.IsTrue(driver.Calls > 1);
    }

    [TestMethod]
    public async Task WhenLessTimeRemainsThanTheIntervalTheStepEndsAtTheDeadlineWithoutAnotherProbe()
    {
        var clock = new ManualClock();
        var driver = new Driver((_, _) =>
        {
            clock.Advance(TimeSpan.FromMilliseconds(70));
            return ValueTask.FromResult(Probe.Retry);
        });
        var engine = new PollingEngine(clock, TimeSpan.FromMilliseconds(100));
        var run = engine.ExecuteAsync(driver, Display, TimeSpan.FromMilliseconds(100), CancellationToken.None).Finishes();
        await clock.PumpAsync(run.ContinueWith(_ => { }, TaskScheduler.Default), TimeSpan.FromMilliseconds(5));
        await Assert.ThrowsExactlyAsync<TimeoutException>(() => run);
        Assert.AreEqual(1, driver.Calls);
    }

    [TestMethod]
    public async Task AProbeThatFinishesAfterTheDeadlineIsStillATimeout()
    {
        var clock = new ManualClock();
        var driver = new Driver((_, _) =>
        {
            clock.Advance(TimeSpan.FromSeconds(2));
            return ValueTask.FromResult(Probe.Complete);
        });
        var engine = new PollingEngine(clock, TimeSpan.FromMilliseconds(50));
        await Assert.ThrowsExactlyAsync<TimeoutException>(() =>
            engine.ExecuteAsync(driver, Display, TimeSpan.FromSeconds(1), CancellationToken.None).Finishes());
    }

    [TestMethod]
    public async Task ABlockedProbeIsInterruptedByTheDeadlineAndReportedAsATimeout()
    {
        var clock = new ManualClock();
        var driver = new Driver(async (_, token) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return Probe.Complete;
        });
        var engine = new PollingEngine(clock, TimeSpan.FromMilliseconds(50));
        var run = engine.ExecuteAsync(driver, Display, TimeSpan.FromMilliseconds(100), CancellationToken.None).Finishes();
        await clock.PumpAsync(run.ContinueWith(_ => { }, TaskScheduler.Default), TimeSpan.FromMilliseconds(20));
        var error = await Assert.ThrowsExactlyAsync<TimeoutException>(() => run);
        Assert.IsInstanceOfType<OperationCanceledException>(error.InnerException);
    }

    [TestMethod]
    public async Task CancellationFromTheCallerIsNotReportedAsATimeout()
    {
        using var source = new CancellationTokenSource();
        var driver = new Driver((_, _) =>
        {
            source.Cancel();
            return ValueTask.FromResult(Probe.Retry);
        });
        var engine = new PollingEngine(TimeProvider.System, TimeSpan.FromMilliseconds(10));
        await Assert.ThrowsExactlyAsync<OperationCanceledException>(() =>
            engine.ExecuteAsync(driver, Display, TimeSpan.FromSeconds(5), source.Token).Finishes());
        Assert.AreEqual(1, driver.Calls);
    }

    [TestMethod]
    public async Task CancellationDuringAProbeReachesTheCallerUnchanged()
    {
        using var source = new CancellationTokenSource();
        var driver = new Driver(async (_, token) =>
        {
            source.CancelAfter(20);
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return Probe.Complete;
        });
        var engine = new PollingEngine(TimeProvider.System, TimeSpan.FromMilliseconds(10));
        var error = await Assert.ThrowsAsync<OperationCanceledException>(() =>
            engine.ExecuteAsync(driver, Display, TimeSpan.FromSeconds(30), source.Token).Finishes());
        Assert.IsNotInstanceOfType<TimeoutException>(error);
    }

    [TestMethod]
    public void TheUncertainInputErrorExplainsTheRisk()
    {
        Assert.IsTrue(new DispatchException().Message.StartsWith("DispatchUnknown", StringComparison.Ordinal));
        Assert.AreEqual("broken", new InfrastructureException("broken").Message);
    }
}
