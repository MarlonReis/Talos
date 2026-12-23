using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Core;
using TalosStep.MSTest;

// The tests share one desktop, so they run one at a time.
[assembly: DoNotParallelize]

namespace PROJECT_NAMESPACE;

/// <summary>The base of the generated test classes. It runs every case of every feature file.</summary>
public abstract class DesktopSuite : FeatureSuite
{
    // Built once and shared. Every case still gets its own plan and its own evidence folder.
    private static readonly Lazy<global::TalosStep.Suite> _suite = new(() =>
        global::TalosStep.Talos.Configure(System.IO.Path.Combine(AppContext.BaseDirectory, "talosstep.json"))
            //#if (lifecycle)
            .WithLifecycle(ApplicationSetup.Create())
            //#endif
            .Build());

    protected override async Task RunCaseAsync(string file, string id)
    {
        var item = Load(file, id);
        var plan = _suite.Value.BusinessCase(id);
        await StepDefinitions.Create().Bind(item).RunAsync(plan, TestContext.CancellationToken);
        var result = await plan.TryRunAsync(TestContext.CancellationToken);
        MsTestEvidence.Attach(TestContext, result);
        Assert.AreEqual(Outcome.Passed, result.Status, result.Error?.Message ?? "Unexpected outcome");
    }
}
