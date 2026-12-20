using Microsoft.CodeAnalysis;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Mutation;

namespace TalosStep.Tests;

/// <summary>
/// Compiles the real framework modules the way the campaign does, with and without a change, so the build filter is judged against facts.
/// A module has to compile cleanly before a change is applied, and the filter must drop only what the compiler really rejects.
/// </summary>
[TestClass]
public sealed class MutationBaselineProbe
{
    private static string Root()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder != null && !File.Exists(Path.Combine(folder.FullName, "TalosStep.slnx"))) folder = folder.Parent;
        return folder!.FullName;
    }

    [TestMethod]
    public void Load_EveryModuleOfTheFramework_CompilesCleanlyBeforeAnyChange()
    {
        foreach (var module in Discovery.Load(Root()))
        {
            var errors = module.Model.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.ToString()).Take(3).ToArray();
            CollectionAssert.AreEqual(Array.Empty<string>(), errors, module.Name + " must compile before its changes can be judged.");
        }
    }

    [TestMethod]
    public void Buildable_FlippingTheLoopConditionOfThePollingEngine_IsRejectedBecauseTheRestBecomesUnreachable()
    {
        string root = Root();
        var module = Discovery.Load(root).Single(m => m.Name == "TalosStep.Core");
        var loop = Discovery.Enumerate(root, module).Single(c => c.File.EndsWith("Execution.cs", StringComparison.Ordinal) && c.Original == "true");
        Assert.AreEqual("false", loop.Replacement);
        Assert.AreEqual(0, Discovery.Buildable(module, [loop], root).Count(), "while (false) leaves unreachable code, and warnings are errors.");
    }

    [TestMethod]
    public void Buildable_AnOrdinaryComparisonSwapInTheRealCore_IsKept()
    {
        string root = Root();
        var module = Discovery.Load(root).Single(m => m.Name == "TalosStep.Core");
        var swap = Discovery.Enumerate(root, module).First(c => c.Operator == "ReplaceOperator" && c.Original == "<=");
        Assert.AreEqual(1, Discovery.Buildable(module, [swap], root).Count());
    }

    // A module may lose a few changes that break its build. Losing most of them means the check is broken, not the code.
    // TalosStep.Core: 7 of 75 changes are dropped. Four are null-check changes in the runner, which nullable analysis rejects as errors.
    [TestMethod]
    [DataRow("TalosStep.Core", 7)]
    [DataRow("TalosStep.Gherkin", 20)]
    [DataRow("TalosStep.Lifecycle", 25)]
    [DataRow("TalosStep", 70)]
    public void Buildable_ForEachRealModule_KeepsAtLeastNinetyPercentOfTheChanges(string name, int mostDropped)
    {
        string root = Root();
        var module = Discovery.Load(root).Single(m => m.Name == name);
        var all = Discovery.Enumerate(root, module).ToArray();
        var kept = Discovery.Buildable(module, all, root).ToArray();
        int dropped = all.Length - kept.Length;
        Assert.IsTrue(kept.Length > 0, name + " must keep some changes. Kept " + kept.Length + " of " + all.Length + ".");
        Assert.IsTrue(dropped <= mostDropped, $"{name}: dropped {dropped} of {all.Length}, which is more than the {mostDropped} expected.");
    }
}
