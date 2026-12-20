using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Quality;

namespace TalosStep.Tests;

[TestClass]
public sealed class CoverageTests
{
    private static Metric[] Sample() => new Metric[]
    {
        new("Demo","lines",10000,10000), new("Demo","methods",4,4),
        new("Demo","blocks",12,12), new("Demo","branches",2,2)
    };

    [TestMethod]
    public void RejectPartialMetricsEvenWhenPercentagesRoundUp()
    {
        var sample = Sample();
        Assert.IsTrue(CoverageGate.Complete(sample, ["Demo"]));
        Assert.IsFalse(CoverageGate.Complete([], ["Demo"]));
        Assert.IsFalse(CoverageGate.Complete(sample, ["Demo","Missing"]));
        sample[0] = sample[0] with { Covered=9999 };
        Assert.IsFalse(CoverageGate.Complete(sample, ["Demo"]));
        Assert.AreEqual(1L, sample[0].Missing);
        sample = Sample();
        sample[3] = sample[3] with { Covered=1 };
        Assert.IsFalse(CoverageGate.Complete(sample, ["Demo"]));
        Assert.IsFalse(CoverageGate.Complete([], []));
    }
}
