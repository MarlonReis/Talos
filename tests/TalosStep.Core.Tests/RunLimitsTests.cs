using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Core;

namespace TalosStep.Tests;

[TestClass]
public sealed class RunLimitsTests
{
    [TestMethod]
    [DataRow(1, 2, 1)]
    [DataRow(2, 1, 1)]
    [DataRow(3, 3, 3)]
    public void Shorter_OfTwoTimes_IsTheSmallerOne(int first, int second, int expected) =>
        Assert.AreEqual(TimeSpan.FromTicks(expected), RunLimits.Shorter(TimeSpan.FromTicks(first), TimeSpan.FromTicks(second)));

    [TestMethod]
    public void Defaults_WithNoChange_AreThirtyTenAndOneHundredTwentySecondsWithAShortPoll()
    {
        var limits = new RunLimits();
        Assert.AreEqual(TimeSpan.FromSeconds(30), limits.Open);
        Assert.AreEqual(TimeSpan.FromSeconds(10), limits.Step);
        Assert.AreEqual(TimeSpan.FromSeconds(120), limits.Attempt);
        Assert.IsTrue(limits.Poll > TimeSpan.Zero && limits.Poll <= TimeSpan.FromMilliseconds(200));
        Assert.AreEqual(0, limits.Problems().Length);
    }

    [TestMethod]
    public void Problems_ForTheLongestAllowedValues_IsEmpty()
    {
        var limits = new RunLimits { Open = TimeSpan.FromHours(24), Step = TimeSpan.FromHours(24), Attempt = TimeSpan.FromHours(24), Poll = TimeSpan.FromMilliseconds(200) };
        Assert.AreEqual(0, limits.Problems().Length);
    }

    [TestMethod]
    [DataRow("open", 0)]
    [DataRow("open", -1)]
    [DataRow("open", 86400001)]
    [DataRow("step", 0)]
    [DataRow("step", -1)]
    [DataRow("step", 86400001)]
    [DataRow("attempt", 0)]
    [DataRow("attempt", -1)]
    [DataRow("attempt", 86400001)]
    [DataRow("poll", 0)]
    [DataRow("poll", -1)]
    [DataRow("poll", 201)]
    public void Problems_ForOneValueJustOutsideItsRange_NamesOnlyThatLimit(string name, int milliseconds)
    {
        var value = TimeSpan.FromMilliseconds(milliseconds);
        var limits = name switch
        {
            "open" => new RunLimits { Open = value },
            "step" => new RunLimits { Step = value },
            "attempt" => new RunLimits { Attempt = value },
            _ => new RunLimits { Poll = value }
        };
        CollectionAssert.AreEqual(new[] { name }, limits.Problems());
    }

    [TestMethod]
    [DataRow("open", 1)]
    [DataRow("step", 1)]
    [DataRow("attempt", 1)]
    [DataRow("poll", 1)]
    [DataRow("poll", 200)]
    public void Problems_ForTheSmallestAndLargestValidValues_IsEmpty(string name, int milliseconds)
    {
        var value = TimeSpan.FromMilliseconds(milliseconds);
        var limits = name switch
        {
            "open" => new RunLimits { Open = value },
            "step" => new RunLimits { Step = value },
            "attempt" => new RunLimits { Attempt = value },
            _ => new RunLimits { Poll = value }
        };
        Assert.AreEqual(0, limits.Problems().Length);
    }

    [TestMethod]
    public void Problems_ForEveryLimitOutOfRange_ListsThemAllInAFixedOrder()
    {
        var limits = new RunLimits { Open = TimeSpan.Zero, Step = TimeSpan.Zero, Attempt = TimeSpan.Zero, Poll = TimeSpan.Zero };
        CollectionAssert.AreEqual(new[] { "open", "step", "attempt", "poll" }, limits.Problems());
    }

    [TestMethod]
    public void With_ChangingOneLimit_LeavesTheOriginalAndTheOtherLimitsUnchanged()
    {
        var original = new RunLimits();
        var changed = original with { Step = TimeSpan.FromSeconds(1) };
        Assert.AreEqual(TimeSpan.FromSeconds(10), original.Step);
        Assert.AreEqual(TimeSpan.FromSeconds(1), changed.Step);
        Assert.AreEqual(original.Open, changed.Open);
        Assert.AreEqual(original.Attempt, changed.Attempt);
        Assert.AreEqual(original.Poll, changed.Poll);
    }
}

[TestClass]
public sealed class OutcomeMapTests
{
    [TestMethod]
    public void From_NoError_IsPassed() => Assert.AreEqual(Outcome.Passed, OutcomeMap.From(null));

    [TestMethod]
    public void From_ATimeout_IsTimedOut() => Assert.AreEqual(Outcome.TimedOut, OutcomeMap.From(new TimeoutException()));

    [TestMethod]
    public void From_ACancellationAndItsSubtype_IsCancelled()
    {
        Assert.AreEqual(Outcome.Cancelled, OutcomeMap.From(new OperationCanceledException()));
        Assert.AreEqual(Outcome.Cancelled, OutcomeMap.From(new TaskCanceledException()));
    }

    [TestMethod]
    public void From_AnInfrastructureFaultOrAnIoFault_IsInfrastructureError()
    {
        Assert.AreEqual(Outcome.InfrastructureError, OutcomeMap.From(new InfrastructureException("EvidenceUnavailable")));
        Assert.AreEqual(Outcome.InfrastructureError, OutcomeMap.From(new IOException()));
        Assert.AreEqual(Outcome.InfrastructureError, OutcomeMap.From(new FileNotFoundException()));
    }

    [TestMethod]
    public void From_AnyOtherFailure_IsFailed()
    {
        Assert.AreEqual(Outcome.Failed, OutcomeMap.From(new DispatchException()));
        Assert.AreEqual(Outcome.Failed, OutcomeMap.From(new InvalidOperationException()));
        Assert.AreEqual(Outcome.Failed, OutcomeMap.From(new ArgumentException()));
    }
}
