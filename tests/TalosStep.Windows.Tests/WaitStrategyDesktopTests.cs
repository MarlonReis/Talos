using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Core;

namespace TalosStep.Integration;

/// <summary>The wait strategy of the builder reaches the Windows executor, not only the in-memory runner.</summary>
[TestClass]
public sealed class WaitStrategyDesktopTests
{
    public TestContext TestContext { get; set; } = null!;

    private sealed class Counting : IWaitStrategy
    {
        public int Asked { get; private set; }
        public TimeSpan Next(int check, TimeSpan interval)
        {
            Asked++;
            return TimeSpan.FromMilliseconds(20);
        }
    }

    [TestMethod]
    [TestCategory("Desktop")]
    public async Task Run_AControlThatNeverAppears_AsksTheConfiguredStrategyForEachPause()
    {
        var strategy = new Counting();
        var suite = Talos.Application(Fixture.Demo).MainWindow("XML Validator").ReadyWhen("#XmlPath").StepTimeout(TimeSpan.FromMilliseconds(800))
            .Evidence(e => e.Directory(Fixture.Evidence)).WithWaitStrategy(strategy).Build();
        var result = await suite.Direct("wait-strategy").ShouldDisplay("#ControlThatDoesNotExist").TryRunAsync(TestContext.CancellationToken);
        Assert.AreEqual(Outcome.TimedOut, result.Status);
        Assert.IsTrue(strategy.Asked > 1, "The strategy was asked " + strategy.Asked + " time(s).");
    }
}
