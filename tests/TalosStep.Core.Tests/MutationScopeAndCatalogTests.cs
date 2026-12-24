using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Mutation;

namespace TalosStep.Tests;

[TestClass]
public sealed class MutationScopeAndCatalogTests
{
    private static readonly string[] Production = ["TalosStep", "TalosStep.Core", "TalosStep.Gherkin", "TalosStep.Lifecycle", "TalosStep.MSTest"];

    // ---- Scope -------------------------------------------------------------------------------------------------

    [TestMethod]
    public void Parse_WithPortable_UsesOnlyThePortableModulesAndNoDesktop()
    {
        var scope = MutationScope.Parse("portable", Production);
        CollectionAssert.AreEqual(new[] { "TalosStep.Core", "TalosStep.Gherkin", "TalosStep.MSTest" }, scope.Modules);
        Assert.AreEqual("core", scope.Suite);
        Assert.IsFalse(scope.NeedsIsolatedDesktop);
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("full")]
    public void Parse_WithFullOrNothing_UsesEveryProductionModuleAndTheDesktop(string? name)
    {
        var scope = MutationScope.Parse(name, Production);
        CollectionAssert.AreEqual(Production, scope.Modules);
        Assert.AreEqual("test", scope.Suite);
        Assert.IsTrue(scope.NeedsIsolatedDesktop);
    }

    [TestMethod]
    public void Parse_WithAnUnknownName_Throws() =>
        Assert.ThrowsExactly<ArgumentException>(() => MutationScope.Parse("everything", Production));

    [TestMethod]
    public void RequireIsolation_ForAPortableScope_NeverNeedsTheFlag()
    {
        MutationScope.Portable.RequireIsolation(null);
        MutationScope.Portable.RequireIsolation("0");
        MutationScope.Portable.RequireIsolation("1");
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("0")]
    [DataRow("true")]
    [DataRow("yes")]
    public void RequireIsolation_ForTheDesktopScope_RejectsAnythingButOne(string? flag)
    {
        var failure = Assert.ThrowsExactly<InvalidOperationException>(() => MutationScope.Full(Production).RequireIsolation(flag));
        Assert.AreEqual("Use an isolated disposable Windows test desktop for mutation testing.", failure.Message);
    }

    [TestMethod]
    public void RequireIsolation_ForTheDesktopScope_AcceptsTheExplicitFlag() => MutationScope.Full(Production).RequireIsolation("1");

    [TestMethod]
    public void Validate_ForAPortableScopeThatWasWidened_RefusesToIncludeADesktopModule()
    {
        var widened = new MutationScope("portable", ["TalosStep.Core", "TalosStep.Lifecycle"], "core", NeedsIsolatedDesktop: false);
        var failure = Assert.ThrowsExactly<InvalidDataException>(() => widened.Validate(Production));
        Assert.AreEqual("A portable scope cannot include a module that needs the desktop.", failure.Message);
    }

    [TestMethod]
    public void Validate_WithAModuleThatIsNotInTheManifest_Throws()
    {
        var scope = new MutationScope("full", ["TalosStep.Core", "TalosStep.Ghost"], "test", true);
        var failure = Assert.ThrowsExactly<InvalidDataException>(() => scope.Validate(Production));
        Assert.AreEqual("The scope names a module that is not in production.json: TalosStep.Ghost", failure.Message);
    }

    [TestMethod]
    public void Validate_WithNoModules_Throws() =>
        Assert.ThrowsExactly<InvalidDataException>(() => new MutationScope("empty", [], "core", false).Validate(Production));

    [TestMethod]
    public void Validate_ForTheBuiltInScopes_Passes()
    {
        MutationScope.Portable.Validate(Production);
        MutationScope.Full(Production).Validate(Production);
    }

    [TestMethod]
    public void PortableModules_TargetPlainDotNetAndNeedNoWindow()
    {
        string root = FindRoot();
        foreach (string module in MutationScope.PortableModules)
        {
            string project = File.ReadAllText(Path.Combine(root, "src", module, module + ".csproj"));
            StringAssert.Contains(project, "<TargetFramework>net10.0</TargetFramework>", module + " is portable only if it targets plain net10.0.");
        }
        // The lifecycle targets plain net10.0 too, but some of its decisions need a real window: the main window of a dependency and a polite close.
        // Only the desktop suite can prove those, so a portable campaign that included it could never be complete.
        CollectionAssert.DoesNotContain(MutationScope.PortableModules, "TalosStep.Lifecycle");
    }

    // ---- Reentrancy ------------------------------------------------------------------------------------------

    [TestMethod]
    public void Guard_InsideATrial_Refuses()
    {
        var failure = Assert.ThrowsExactly<InvalidOperationException>(() => Reentrancy.Guard("1"));
        Assert.AreEqual("A mutation campaign cannot start inside a mutation trial.", failure.Message);
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("0")]
    public void Guard_OutsideATrial_Allows(string? value) => Reentrancy.Guard(value);

    [TestMethod]
    public void Variables_AreSeparateSoTurningOffThePathMapNeverTurnsOffTheGuard()
    {
        Assert.AreEqual("TALOSSTEP_MUTATION_ACTIVE", Reentrancy.Variable);
        Assert.AreEqual("TALOSSTEP_TRIAL", Reentrancy.PathMapVariable);
        StringAssert.DoesNotMatch(Reentrancy.PathMapVariable, new System.Text.RegularExpressions.Regex("^" + Reentrancy.Variable + "$"));
    }

    [TestMethod]
    public void PathMapVariable_IsTheOneTheBuildPropsReads()
    {
        string props = File.ReadAllText(Path.Combine(FindRoot(), "Directory.Build.props"));
        StringAssert.Contains(props, "$(" + Reentrancy.PathMapVariable + ")");
        Assert.IsFalse(props.Contains(Reentrancy.Variable, StringComparison.Ordinal), "The guard variable must not control the build.");
    }

    // ---- Catalog rules and history -------------------------------------------------------------------------------

    [TestMethod]
    public void Rules_NameEveryOperatorTheDiscoveryCanProduce()
    {
        foreach (string op in CatalogRules.Operators)
            Assert.IsTrue(CatalogRules.Rules.Any(r => r.StartsWith(op + ":", StringComparison.Ordinal)), "No rule text for " + op);
        Assert.IsTrue(CatalogRules.Rules.Any(r => r.StartsWith("Identity:", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void Rules_ListedConstants_MatchTheDiscoveryCode()
    {
        string source = File.ReadAllText(Path.Combine(FindRoot(), "tools", "TalosStep.Mutation", "Discovery.cs"));
        foreach (string number in new[] { "0", "1", "2", "10", "30", "120", "200" })
            Assert.IsTrue(CatalogRules.Rules.Single(r => r.StartsWith("ChangeConstant", StringComparison.Ordinal)).Contains(number, StringComparison.Ordinal), number);
        Assert.IsTrue(source.Contains("number is 0 or 1 or 2 or 10 or 30 or 120 or 200", StringComparison.Ordinal),
            "The rule text and Discovery.cs disagree. Change both and raise CatalogRules.Version.");
    }

    private static CatalogEntry Entry(string id, string module = "TalosStep.Core") => new(id, "src/" + module + "/A.cs", 1, "ReplaceOperator", module);

    [TestMethod]
    public void Compare_WithTheSameIds_ReportsNoChange()
    {
        var entries = new[] { Entry("a"), Entry("b") };
        var comparison = CatalogHistory.Compare(entries, CatalogRules.Version, entries);
        Assert.IsFalse(comparison.Changed);
        Assert.IsFalse(comparison.Reduced);
        Assert.IsTrue(comparison.SameRules);
        Assert.AreEqual(2, comparison.Previous);
        Assert.AreEqual(2, comparison.Current);
    }

    [TestMethod]
    public void Compare_WhenIdsAreAddedAndRemoved_ListsThemInOrder()
    {
        var comparison = CatalogHistory.Compare([Entry("a"), Entry("b"), Entry("c")], 3, [Entry("c"), Entry("z"), Entry("y")]);
        CollectionAssert.AreEqual(new[] { "y", "z" }, comparison.Added);
        CollectionAssert.AreEqual(new[] { "a", "b" }, comparison.Removed);
        Assert.IsTrue(comparison.Changed);
        Assert.IsFalse(comparison.Reduced, "Three before and three after is not a reduction.");
    }

    [TestMethod]
    public void Compare_WhenTheCatalogShrinks_IsReduced()
    {
        var comparison = CatalogHistory.Compare([Entry("a"), Entry("b")], 3, [Entry("a")]);
        Assert.IsTrue(comparison.Reduced);
        Assert.AreEqual(2, comparison.Previous);
        Assert.AreEqual(1, comparison.Current);
    }

    [TestMethod]
    public void Compare_WithADifferentRuleVersion_SaysTheRulesDiffer() =>
        Assert.IsFalse(CatalogHistory.Compare([Entry("a")], CatalogRules.Version - 1, [Entry("a")]).SameRules);

    [TestMethod]
    public void RequireJustification_WhenTheCatalogShrankWithoutAReason_Throws()
    {
        var comparison = CatalogHistory.Compare([Entry("a"), Entry("b")], 3, [Entry("a")]);
        var failure = Assert.ThrowsExactly<InvalidDataException>(() => CatalogHistory.RequireJustification(comparison, null));
        Assert.AreEqual("The catalog shrank from 2 to 1 mutants. State the reason in the justification file.", failure.Message);
        Assert.ThrowsExactly<InvalidDataException>(() => CatalogHistory.RequireJustification(comparison, "   "));
    }

    [TestMethod]
    public void RequireJustification_WithAReasonOrNoReduction_Passes()
    {
        var shrunk = CatalogHistory.Compare([Entry("a"), Entry("b")], 3, [Entry("a")]);
        CatalogHistory.RequireJustification(shrunk, "Removed a redundant condition in FeatureReader.");
        var same = CatalogHistory.Compare([Entry("a")], 3, [Entry("a")]);
        CatalogHistory.RequireJustification(same, null);
    }

    [TestMethod]
    public void Read_AnInventoryFile_ReturnsItsVersionAndEntries()
    {
        string path = Path.Combine(Path.GetTempPath(), "talos-inventory-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var catalog = new[] { new Change("id1", "src/TalosStep.Core/A.cs", 4, "FlipBoolean", 0, 4, "false", "true") };
            File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(Report.Inventory(catalog), Report.Json));
            var (version, entries) = CatalogHistory.Read(path);
            Assert.AreEqual(CatalogRules.Version, version);
            var entry = entries.Single();
            Assert.AreEqual(("id1", "src/TalosStep.Core/A.cs", 4, "FlipBoolean", "TalosStep.Core"), (entry.Id, entry.File, entry.Line, entry.Operator, entry.Module));
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    public void ProbeLimit_ForTheInstrumentedRunOfEverySuite_IsLongerThanTheLimitOfOneMutant()
    {
        Assert.IsTrue(ProcessTrialRunner.ProbeLimit >= TimeSpan.FromMinutes(30));
    }

    [TestMethod]
    public void Read_ABareArrayFromTheFirstCatalog_IsVersionTwoWithTheModuleTakenFromThePath()
    {
        string path = Path.Combine(Path.GetTempPath(), "talos-legacy-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, "[{\"id\":\"A1\",\"file\":\"src/TalosStep.Gherkin/FeatureReader.cs\",\"line\":108,\"operator\":\"ReplaceOperator\",\"offset\":5010,\"length\":2,\"replacement\":\"||\"}]");
            var (version, entries) = CatalogHistory.Read(path);
            Assert.AreEqual(CatalogHistory.LegacyVersion, version);
            var entry = entries.Single();
            Assert.AreEqual(("A1", 108, "ReplaceOperator", "TalosStep.Gherkin"), (entry.Id, entry.Line, entry.Operator, entry.Module));
            Assert.IsFalse(CatalogHistory.Compare(entries, version, entries).SameRules);
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    public void Options_ParseAScopeAPreviousInventoryAndALimit()
    {
        string note = Path.Combine(Path.GetTempPath(), "talos-note-" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(note, "Condition removed.");
        try
        {
            var options = Options.Parse(["25", "--scope", "portable", "--previous", "old.json", "--justification", note]);
            Assert.AreEqual(25, options.Limit);
            Assert.AreEqual("portable", options.Scope);
            Assert.AreEqual("old.json", options.Previous);
            Assert.AreEqual("Condition removed.", options.Justification);
        }
        finally { File.Delete(note); }
    }

    [TestMethod]
    public void Options_WithNothing_LeavesEverythingUnset()
    {
        var options = Options.Parse([]);
        Assert.IsNull(options.Limit);
        Assert.IsNull(options.Scope);
        Assert.IsNull(options.Previous);
    }

    [TestMethod]
    [DataRow("abc")]
    [DataRow("-1")]
    [DataRow("1.5")]
    public void Options_WithAnUnexpectedArgument_Throws(string value) =>
        Assert.ThrowsExactly<ArgumentException>(() => Options.Parse([value]));

    [TestMethod]
    public void Options_WithAFlagThatHasNoValue_Throws() =>
        Assert.ThrowsExactly<ArgumentException>(() => Options.Parse(["--scope"]));

    [TestMethod]
    public void Modules_FromTheManifest_AreTheProductionOnesInOrder()
    {
        var modules = ProductionManifest.Modules(FindRoot());
        CollectionAssert.AreEqual(new[] { "TalosStep", "TalosStep.Core", "TalosStep.Gherkin", "TalosStep.Lifecycle", "TalosStep.MSTest", "TalosStep.Windows" }, modules);
    }

    [TestMethod]
    public void Modules_FromAManifestWithNoProduction_Throws()
    {
        var folder = Directory.CreateTempSubdirectory("TalosStep-manifest-");
        try
        {
            File.WriteAllText(Path.Combine(folder.FullName, "production.json"), "{\"Sample.Tests\":\"test\"}");
            Assert.ThrowsExactly<InvalidDataException>(() => ProductionManifest.Modules(folder.FullName));
        }
        finally { folder.Delete(true); }
    }

    private static string FindRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder != null && !File.Exists(Path.Combine(folder.FullName, "TalosStep.slnx"))) folder = folder.Parent;
        return folder?.FullName ?? throw new DirectoryNotFoundException("The repository root was not found.");
    }
}
