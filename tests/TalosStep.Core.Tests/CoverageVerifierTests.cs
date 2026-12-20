using System.Globalization;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Quality;

namespace TalosStep.Tests;

[TestClass]
[DoNotParallelize]
public sealed class CoverageVerifierTests
{
    private static readonly string[] Both = ["Sample.cs:10:True", "Sample.cs:10:False"];

    private static SyntheticCoverage Full(int lines = 10, int covered = 10, string[]? hits = null)
    {
        var sample = new SyntheticCoverage("Sample");
        sample.WriteReport("run.coverage.xml", SyntheticCoverage.Module("Sample", lines, covered));
        sample.WriteDecisions("Sample", Both, hits ?? Both);
        return sample;
    }

    private static JsonElement Summary(SyntheticCoverage sample)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(sample.Path("coverage-summary.json")));
        return document.RootElement.Clone();
    }

    private static string StatusOf(JsonElement summary, string metric) =>
        summary.GetProperty("metrics").EnumerateArray().Single(m => m.GetProperty("metric").GetString() == metric).GetProperty("status").GetString()!;

    // ---- The four failures named by the acceptance criteria ----------------------------------------

    [TestMethod]
    public void Analyze_WhenNineThousandNineHundredNinetyNineOfTenThousandLinesAreCovered_Fails()
    {
        using var sample = Full(lines: 10000, covered: 9999);
        Assert.IsFalse(CoverageGate.Analyze(sample.Root.FullName, sample.Root.FullName));
        var summary = Summary(sample);
        var lines = summary.GetProperty("metrics").EnumerateArray().Single(m => m.GetProperty("metric").GetString() == "lines");
        Assert.AreEqual(9999, lines.GetProperty("covered").GetInt64());
        Assert.AreEqual(10000, lines.GetProperty("total").GetInt64());
        Assert.AreEqual(1, lines.GetProperty("missing").GetInt64());
        Assert.AreEqual("Failed", lines.GetProperty("status").GetString());
        Assert.IsTrue(summary.GetProperty("gaps").EnumerateArray().Any(g => g.GetString()!.EndsWith("Sample.cs:10000", StringComparison.Ordinal)),
            "The one uncovered line must be named.");
    }

    [TestMethod]
    public void Analyze_WhenOneLineIsOnlyPartiallyCovered_FailsAndCountsTheLineAsMissing()
    {
        using var sample = new SyntheticCoverage("Sample");
        sample.WriteReport("run.coverage.xml", SyntheticCoverage.ModuleWithPartialLine("Sample", fullLines: 9));
        sample.WriteDecisions("Sample", Both, Both);
        Assert.IsFalse(CoverageGate.Analyze(sample.Root.FullName, sample.Root.FullName));
        var lines = Summary(sample).GetProperty("metrics").EnumerateArray().Single(m => m.GetProperty("metric").GetString() == "lines");
        Assert.AreEqual(9, lines.GetProperty("covered").GetInt64(), "The partial line is not covered.");
        Assert.AreEqual(10, lines.GetProperty("total").GetInt64());
        Assert.IsTrue(Summary(sample).GetProperty("gaps").EnumerateArray().Any(g => g.GetString()!.EndsWith("Sample.cs:10", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void Analyze_WhenOneDecisionOutcomeIsNeverTaken_FailsAndNamesTheOutcome()
    {
        using var sample = Full(hits: ["Sample.cs:10:True"]);
        Assert.IsFalse(CoverageGate.Analyze(sample.Root.FullName, sample.Root.FullName));
        var summary = Summary(sample);
        Assert.AreEqual("Passed", StatusOf(summary, "lines"), "Every executable line was reached.");
        Assert.AreEqual("Failed", StatusOf(summary, "branches"));
        CollectionAssert.Contains(summary.GetProperty("gaps").EnumerateArray().Select(g => g.GetString()).ToArray(), "Sample: Sample.cs:10:False");
    }

    [TestMethod]
    public void Analyze_WhenTheModuleBinaryIsAbsentFromTheReport_FailsAndNamesTheModule()
    {
        using var sample = new SyntheticCoverage("Sample", "Missing");
        sample.WriteReport("run.coverage.xml", SyntheticCoverage.Module("Sample", 4, 4));
        sample.WriteDecisions("Sample", Both, Both);
        Assert.IsFalse(CoverageGate.Analyze(sample.Root.FullName, sample.Root.FullName));
        CollectionAssert.Contains(Summary(sample).GetProperty("gaps").EnumerateArray().Select(g => g.GetString()).ToArray(),
            "Missing: COV006: missing module");
    }

    [TestMethod]
    public void Analyze_WhenTheReportHasNoModules_ThrowsWithTheEmptyReportCode()
    {
        using var sample = new SyntheticCoverage("Sample");
        sample.WriteReport("run.coverage.xml");
        var failure = Assert.ThrowsExactly<InvalidDataException>(() => CoverageGate.Analyze(sample.Root.FullName, sample.Root.FullName));
        Assert.AreEqual("COV004: Coverage report has no modules: run.coverage.xml", failure.Message);
    }

    [TestMethod]
    public void Analyze_WhenEveryMetricIsFullyCovered_PassesAndWritesTheSummary()
    {
        using var sample = Full(lines: 10000, covered: 10000, hits: Both);
        Assert.IsTrue(CoverageGate.Analyze(sample.Root.FullName, sample.Root.FullName));
        var summary = Summary(sample);
        Assert.IsTrue(summary.GetProperty("pass").GetBoolean());
        Assert.AreEqual(0, summary.GetProperty("gaps").GetArrayLength());
        foreach (var metric in new[] { "lines", "methods", "blocks", "branches" })
            Assert.AreEqual("Passed", StatusOf(summary, metric), metric);
    }

    // ---- Refusals before any counting --------------------------------------------------------------

    [TestMethod]
    public void Analyze_WithNoReportFile_ThrowsWithTheMissingReportCode()
    {
        using var sample = new SyntheticCoverage("Sample");
        var failure = Assert.ThrowsExactly<InvalidDataException>(() => CoverageGate.Analyze(sample.Root.FullName, sample.Root.FullName));
        Assert.AreEqual("COV001: Coverage report is missing.", failure.Message);
    }

    [TestMethod]
    public void Analyze_WithAReportThatIsNotXml_ThrowsWithTheInvalidReportCode()
    {
        using var sample = new SyntheticCoverage("Sample");
        File.WriteAllText(sample.Path("run.coverage.xml"), "<results><module");
        var failure = Assert.ThrowsExactly<InvalidDataException>(() => CoverageGate.Analyze(sample.Root.FullName, sample.Root.FullName));
        Assert.AreEqual("COV003: Coverage report is not valid XML: run.coverage.xml", failure.Message);
        Assert.IsInstanceOfType<System.Xml.XmlException>(failure.InnerException);
    }

    [TestMethod]
    public void Analyze_WithAZeroLengthReport_ThrowsWithTheInvalidReportCode()
    {
        using var sample = new SyntheticCoverage("Sample");
        File.WriteAllBytes(sample.Path("run.coverage.xml"), []);
        var failure = Assert.ThrowsExactly<InvalidDataException>(() => CoverageGate.Analyze(sample.Root.FullName, sample.Root.FullName));
        StringAssert.StartsWith(failure.Message, "COV003:");
    }

    [TestMethod]
    public void Analyze_WithAReportOlderThanTheRun_ThrowsWithTheStaleCode()
    {
        using var sample = Full();
        File.SetLastWriteTimeUtc(sample.Path("run.coverage.xml"), DateTime.UtcNow.AddHours(-1));
        var failure = Assert.ThrowsExactly<InvalidDataException>(() => CoverageGate.Analyze(sample.Root.FullName, sample.Root.FullName));
        Assert.AreEqual("COV002: Coverage report is older than the run: run.coverage.xml", failure.Message);
    }

    [TestMethod]
    public void Analyze_WithoutTheRunStartMarker_ThrowsWithTheMarkerCode()
    {
        using var sample = Full();
        File.Delete(sample.Path("run.started"));
        var failure = Assert.ThrowsExactly<InvalidDataException>(() => CoverageGate.Analyze(sample.Root.FullName, sample.Root.FullName));
        Assert.AreEqual("COV005: Run start marker is missing.", failure.Message);
    }

    [TestMethod]
    public void Analyze_WithoutTheBranchInventory_FailsAndSaysSo()
    {
        using var sample = new SyntheticCoverage("Sample");
        sample.WriteReport("run.coverage.xml", SyntheticCoverage.Module("Sample", 2, 2));
        Assert.IsFalse(CoverageGate.Analyze(sample.Root.FullName, sample.Root.FullName));
        CollectionAssert.Contains(Summary(sample).GetProperty("gaps").EnumerateArray().Select(g => g.GetString()).ToArray(),
            "Sample: branch inventory missing");
    }

    // ---- Gaps must be exact ------------------------------------------------------------------------

    [TestMethod]
    public void Analyze_WhenADecisionHitIsNotInTheInventory_FailsOnIdentityMismatch()
    {
        using var sample = Full(hits: ["Sample.cs:10:True", "Sample.cs:10:False", "Sample.cs:99:True"]);
        Assert.IsFalse(CoverageGate.Analyze(sample.Root.FullName, sample.Root.FullName));
        var gaps = Summary(sample).GetProperty("gaps").EnumerateArray().Select(g => g.GetString()).ToArray();
        CollectionAssert.Contains(gaps, "Sample: branch identity mismatch");
        Assert.AreEqual("Passed", StatusOf(Summary(sample), "branches"), "The inventory itself is fully hit. Only the stray result is wrong.");
    }

    [TestMethod]
    public void Analyze_WhenAMethodHasBlocksNeverRunButEveryLineIsCovered_NamesTheMethod()
    {
        using var sample = new SyntheticCoverage("Sample");
        var module = SyntheticCoverage.Module("Sample", 4, 4);
        var function = module.Descendants("function").Single();
        function.SetAttributeValue("blocks_covered", 3);
        function.SetAttributeValue("blocks_not_covered", 1);
        sample.WriteReport("run.coverage.xml", module);
        sample.WriteDecisions("Sample", Both, Both);
        Assert.IsFalse(CoverageGate.Analyze(sample.Root.FullName, sample.Root.FullName));
        var summary = Summary(sample);
        Assert.AreEqual("Passed", StatusOf(summary, "lines"));
        Assert.AreEqual("Passed", StatusOf(summary, "methods"), "The method ran, but not all of its blocks did.");
        Assert.AreEqual("Failed", StatusOf(summary, "blocks"));
        CollectionAssert.Contains(summary.GetProperty("gaps").EnumerateArray().Select(g => g.GetString()).ToArray(), "Sample: 0x1|Sample|T|M0");
    }

    [TestMethod]
    public void Analyze_WhenTheBranchInventoryIsOlderThanTheRun_FailsAsStale()
    {
        using var sample = Full();
        File.SetLastWriteTimeUtc(sample.Path("Sample.branches"), DateTime.UtcNow.AddHours(-2));
        Assert.IsFalse(CoverageGate.Analyze(sample.Root.FullName, sample.Root.FullName));
        CollectionAssert.Contains(Summary(sample).GetProperty("gaps").EnumerateArray().Select(g => g.GetString()).ToArray(),
            "Sample: stale branch results");
    }

    [TestMethod]
    public void Analyze_WhenADecisionResultFileIsOlderThanTheRun_FailsAsStale()
    {
        using var sample = Full();
        File.SetLastWriteTimeUtc(sample.Path("Sample.1.hits"), DateTime.UtcNow.AddHours(-2));
        Assert.IsFalse(CoverageGate.Analyze(sample.Root.FullName, sample.Root.FullName));
        CollectionAssert.Contains(Summary(sample).GetProperty("gaps").EnumerateArray().Select(g => g.GetString()).ToArray(),
            "Sample: stale branch results");
    }

    [TestMethod]
    public void Analyze_WhenAConstructCannotBeMeasured_BlocksApproval()
    {
        using var sample = Full();
        File.WriteAllLines(sample.Path("Sample.branches"), [.. Both, "Sample.cs:20:unsupported-logical-binding"]);
        File.WriteAllLines(sample.Path("Sample.1.hits"), Both);
        Assert.IsFalse(CoverageGate.Analyze(sample.Root.FullName, sample.Root.FullName));
        CollectionAssert.Contains(Summary(sample).GetProperty("gaps").EnumerateArray().Select(g => g.GetString()).ToArray(),
            "Sample: incomplete probe inventory");
    }

    [TestMethod]
    public void Analyze_WhenTwoReportsDisagreeOnTheBlocksOfAMethod_FailsInsteadOfGuessing()
    {
        using var sample = new SyntheticCoverage("Sample");
        sample.WriteReport("a.coverage.xml", SyntheticCoverage.Module("Sample", 4, 4));
        sample.WriteReport("b.coverage.xml", SyntheticCoverage.Module("Sample", 5, 5));
        sample.WriteDecisions("Sample", Both, Both);
        var failure = Assert.ThrowsExactly<InvalidDataException>(() => CoverageGate.Analyze(sample.Root.FullName, sample.Root.FullName));
        Assert.AreEqual("Incompatible block inventories.", failure.Message);
    }

    // ---- Consolidation: no averaging, no double counting --------------------------------------------

    [TestMethod]
    public void Analyze_WhenTwoReportsListTheSameMethod_CountsItOnce()
    {
        using var sample = new SyntheticCoverage("Sample");
        sample.WriteReport("a.coverage.xml", SyntheticCoverage.Module("Sample", 6, 6));
        sample.WriteReport("b.coverage.xml", SyntheticCoverage.Module("Sample", 6, 6));
        sample.WriteDecisions("Sample", Both, Both);
        Assert.IsTrue(CoverageGate.Analyze(sample.Root.FullName, sample.Root.FullName));
        var lines = Summary(sample).GetProperty("metrics").EnumerateArray().Single(m => m.GetProperty("metric").GetString() == "lines");
        Assert.AreEqual(6, lines.GetProperty("total").GetInt64());
    }

    [TestMethod]
    public void Analyze_WhenOneReportCoversALineAnotherMissed_TheLineIsCovered()
    {
        using var sample = new SyntheticCoverage("Sample");
        sample.WriteReport("a.coverage.xml", SyntheticCoverage.Module("Sample", 4, 2));
        sample.WriteReport("b.coverage.xml", SyntheticCoverage.Module("Sample", 4, 4));
        sample.WriteDecisions("Sample", Both, Both);
        Assert.IsTrue(CoverageGate.Analyze(sample.Root.FullName, sample.Root.FullName));
    }

    [TestMethod]
    public void Analyze_WhenTwoBuildsOfTheSameModuleAreMixed_FailsOnBinaryIdentity()
    {
        using var sample = new SyntheticCoverage("Sample");
        sample.WriteReport("a.coverage.xml", SyntheticCoverage.Module("Sample", 4, 4, id: "build-1"));
        sample.WriteReport("b.coverage.xml", SyntheticCoverage.Module("Sample", 4, 4, id: "build-2"));
        sample.WriteDecisions("Sample", Both, Both);
        Assert.IsFalse(CoverageGate.Analyze(sample.Root.FullName, sample.Root.FullName));
        CollectionAssert.Contains(Summary(sample).GetProperty("gaps").EnumerateArray().Select(g => g.GetString()).ToArray(),
            "Sample: uncertain binary identity");
    }

    [TestMethod]
    public void Analyze_WithSeveralModules_ReportsEachSeparatelyAndNeverAveragesThem()
    {
        using var sample = new SyntheticCoverage("Alpha", "Beta");
        sample.WriteReport("run.coverage.xml", SyntheticCoverage.Module("Alpha", 100, 100), SyntheticCoverage.Module("Beta", 100, 99));
        sample.WriteDecisions("Alpha", Both, Both);
        sample.WriteDecisions("Beta", Both, Both);
        Assert.IsFalse(CoverageGate.Analyze(sample.Root.FullName, sample.Root.FullName));
        var rows = Summary(sample).GetProperty("metrics").EnumerateArray().Where(m => m.GetProperty("metric").GetString() == "lines").ToArray();
        Assert.AreEqual("Passed", rows.Single(r => r.GetProperty("module").GetString() == "Alpha").GetProperty("status").GetString());
        Assert.AreEqual("Failed", rows.Single(r => r.GetProperty("module").GetString() == "Beta").GetProperty("status").GetString());
    }

    // ---- NotApplicable ---------------------------------------------------------------------------

    [TestMethod]
    [DataRow(0, 0, 0, "NotApplicable")]
    [DataRow(0, 0, 3, "Failed")]
    [DataRow(5, 5, 5, "Passed")]
    [DataRow(4, 5, 5, "Failed")]
    [DataRow(0, 5, 5, "Failed")]
    public void Decide_ForEachCombination_ReturnsTheExactStatus(long covered, long total, long inventory, string expected) =>
        Assert.AreEqual(expected, MetricStatus.Decide(covered, total, inventory));

    [TestMethod]
    public void Metric_WithoutAnInventory_NeverBecomesNotApplicable()
    {
        Assert.AreEqual("Failed", new Metric("M", "branches", 0, 0).Status);
        Assert.AreEqual("NotApplicable", new Metric("M", "branches", 0, 0, 0).Status);
        Assert.AreEqual("Passed", new Metric("M", "branches", 2, 2).Status);
        Assert.IsTrue(new Metric("M", "branches", 0, 0, 0).Passed);
        Assert.IsFalse(new Metric("M", "branches", 0, 0).Passed);
    }

    [TestMethod]
    public void Complete_WhenAModuleMeasuredNothingBecauseEverythingIsNotApplicable_Fails()
    {
        var empty = new[] { "lines", "methods", "blocks", "branches" }.Select(name => new Metric("Demo", name, 0, 0, 0)).ToArray();
        Assert.IsFalse(CoverageGate.Complete(empty, ["Demo"]));
        var mixed = new[]
        {
            new Metric("Demo", "lines", 3, 3, 3), new Metric("Demo", "methods", 1, 1, 1),
            new Metric("Demo", "blocks", 4, 4, 4), new Metric("Demo", "branches", 0, 0, 0)
        };
        Assert.IsTrue(CoverageGate.Complete(mixed, ["Demo"]), "A module with no decisions can still pass on its other metrics.");
    }

    [TestMethod]
    public void Analyze_ForAModuleWithNoDecisions_ReportsBranchesAsNotApplicableAndPasses()
    {
        using var sample = new SyntheticCoverage("Sample");
        sample.WriteReport("run.coverage.xml", SyntheticCoverage.Module("Sample", 3, 3));
        sample.WriteDecisions("Sample", [], []);
        Assert.IsTrue(CoverageGate.Analyze(sample.Root.FullName, sample.Root.FullName));
        Assert.AreEqual("NotApplicable", StatusOf(Summary(sample), "branches"));
        Assert.AreEqual("Passed", StatusOf(Summary(sample), "lines"));
    }

    // ---- A real native report -----------------------------------------------------------------------

    private static string RealSample => Path.Combine(AppContext.BaseDirectory, "Samples", "native-core.coverage.xml");

    /// <summary>Copies the real report and stamps it as written during the run. A plain copy keeps the build-time stamp, which the check rightly calls stale.</summary>
    private static void CopyRealSample(SyntheticCoverage sample)
    {
        File.Copy(RealSample, sample.Path("native.coverage.xml"));
        File.SetLastWriteTimeUtc(sample.Path("native.coverage.xml"), DateTime.UtcNow);
    }

    [TestMethod]
    public void Analyze_WithARealNativeReport_MatchesTheTotalsTheCollectorDeclared()
    {
        // The collector wrote these totals itself: 109 blocks covered, 4 not covered, 41 lines covered, 3 not covered.
        using var sample = new SyntheticCoverage("TalosStep.Core");
        CopyRealSample(sample);
        File.WriteAllLines(sample.Path("TalosStep.Core.branches"), Both);
        File.WriteAllLines(sample.Path("TalosStep.Core.1.hits"), Both);
        Assert.IsFalse(CoverageGate.Analyze(sample.Root.FullName, sample.Root.FullName), "The real report has uncovered code.");
        var summary = Summary(sample);
        long Count(string metric, string field) => summary.GetProperty("metrics").EnumerateArray()
            .Single(m => m.GetProperty("metric").GetString() == metric).GetProperty(field).GetInt64();
        Assert.AreEqual(109, Count("blocks", "covered"));
        Assert.AreEqual(113, Count("blocks", "total"));
        Assert.AreEqual(4, Count("blocks", "missing"));
        Assert.AreEqual(13, Count("methods", "total"));
        Assert.AreEqual(44, Count("lines", "total"), "41 covered plus 3 not covered.");
        Assert.AreEqual(41, Count("lines", "covered"));
        Assert.AreEqual(3, Count("lines", "missing"));
    }

    [TestMethod]
    public void Analyze_WithARealNativeReport_NamesEachUncoveredMethodAndFile()
    {
        using var sample = new SyntheticCoverage("TalosStep.Core");
        CopyRealSample(sample);
        File.WriteAllLines(sample.Path("TalosStep.Core.branches"), Both);
        File.WriteAllLines(sample.Path("TalosStep.Core.1.hits"), Both);
        CoverageGate.Analyze(sample.Root.FullName, sample.Root.FullName);
        var gaps = Summary(sample).GetProperty("gaps").EnumerateArray().Select(g => g.GetString()!).ToArray();
        Assert.AreEqual(2, gaps.Count(g => g.StartsWith("TalosStep.Core: 0x", StringComparison.Ordinal)), "Two methods have uncovered blocks.");
        Assert.IsTrue(gaps.Any(g => g.Contains("src/TalosStep.Core/", StringComparison.Ordinal) && g.EndsWith(".cs:" + g.Split(':')[^1], StringComparison.Ordinal)),
            "Uncovered lines are named by relative file and line.");
        Assert.IsFalse(gaps.Any(g => g.Contains("C:\\", StringComparison.Ordinal)), "No workstation path may appear.");
    }

    // ---- Requirement coverage, apart from code -----------------------------------------------------

    [TestMethod]
    public void RequirementCoverage_CountsOnlyRequirementsWithEveryCheckPassing()
    {
        Assert.IsTrue(new RequirementCoverage(38, 38).Complete);
        Assert.IsFalse(new RequirementCoverage(38, 37).Complete);
        Assert.AreEqual(1, new RequirementCoverage(38, 37).Missing);
        Assert.IsFalse(new RequirementCoverage(0, 0).Complete, "An empty matrix proves nothing.");
    }

    [TestMethod]
    public void Analyze_WithARequirementReport_ReportsTheTestedFractionSeparately()
    {
        using var sample = Full();
        File.WriteAllText(sample.Path("requirements.json"), """
            {"evidence":[{"id":"T01","missing":[]},{"id":"T02","missing":["X"]},{"id":"T03","missing":[]}]}
            """);
        Assert.IsTrue(CoverageGate.Analyze(sample.Root.FullName, sample.Root.FullName), "Requirement gaps do not change code coverage.");
        var requirements = Summary(sample).GetProperty("requirements");
        Assert.IsTrue(requirements.GetProperty("measured").GetBoolean());
        Assert.AreEqual(3, requirements.GetProperty("applicable").GetInt32());
        Assert.AreEqual(2, requirements.GetProperty("tested").GetInt32());
        Assert.AreEqual(1, requirements.GetProperty("missing").GetInt32());
    }

    [TestMethod]
    public void AttachRequirements_AfterTheSummaryExists_AddsTheFractionAndKeepsTheVerdict()
    {
        using var sample = Full(lines: 5, covered: 4);
        Assert.IsFalse(CoverageGate.Analyze(sample.Root.FullName, sample.Root.FullName));
        var before = Summary(sample);
        File.WriteAllText(sample.Path("requirements.json"), """{"evidence":[{"id":"T01","missing":[]},{"id":"T02","missing":["A"]}]}""");
        CoverageGate.AttachRequirements(sample.Root.FullName);
        var after = Summary(sample);
        Assert.AreEqual(before.GetProperty("pass").GetBoolean(), after.GetProperty("pass").GetBoolean(), "The code verdict must not change.");
        Assert.AreEqual(before.GetProperty("metrics").GetRawText(), after.GetProperty("metrics").GetRawText());
        Assert.AreEqual(before.GetProperty("gaps").GetRawText(), after.GetProperty("gaps").GetRawText());
        Assert.IsTrue(after.GetProperty("requirements").GetProperty("measured").GetBoolean());
        Assert.AreEqual(2, after.GetProperty("requirements").GetProperty("applicable").GetInt32());
        Assert.AreEqual(1, after.GetProperty("requirements").GetProperty("tested").GetInt32());
    }

    [TestMethod]
    public void AttachRequirements_WithoutACoverageSummary_ThrowsWithTheMissingReportCode()
    {
        using var sample = new SyntheticCoverage("Sample");
        var failure = Assert.ThrowsExactly<InvalidDataException>(() => CoverageGate.AttachRequirements(sample.Root.FullName));
        Assert.AreEqual("COV001: Coverage summary is missing.", failure.Message);
    }

    [TestMethod]
    public void Analyze_WithoutARequirementReport_SaysTheFractionWasNotMeasured()
    {
        using var sample = Full();
        CoverageGate.Analyze(sample.Root.FullName, sample.Root.FullName);
        var requirements = Summary(sample).GetProperty("requirements");
        Assert.IsFalse(requirements.GetProperty("measured").GetBoolean());
        Assert.AreEqual(0, requirements.GetProperty("applicable").GetInt32());
    }

    // ---- Culture independence --------------------------------------------------------------------

    [TestMethod]
    [DataRow("en-US")]
    [DataRow("pt-BR")]
    [DataRow("fr-FR")]
    public void Analyze_UnderAnyCulture_GivesTheSameSummaryAndTheSameMessages(string culture)
    {
        var previous = CultureInfo.CurrentCulture;
        var previousUi = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
            using var sample = Full(lines: 12345, covered: 12344, hits: ["Sample.cs:10:True"]);
            Assert.IsFalse(CoverageGate.Analyze(sample.Root.FullName, sample.Root.FullName));
            string text = File.ReadAllText(sample.Path("coverage-summary.json"));
            StringAssert.Contains(text, "\"covered\": 12344");
            StringAssert.Contains(text, "\"total\": 12345");
            Assert.IsFalse(text.Contains("12.344", StringComparison.Ordinal) || text.Contains("12,344", StringComparison.Ordinal),
                "Numbers must never use a culture-specific separator.");
            using var empty = new SyntheticCoverage("Sample");
            var failure = Assert.ThrowsExactly<InvalidDataException>(() => CoverageGate.Analyze(empty.Root.FullName, empty.Root.FullName));
            Assert.AreEqual("COV001: Coverage report is missing.", failure.Message);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
            CultureInfo.CurrentUICulture = previousUi;
        }
    }

    [TestMethod]
    public void Describe_WithACodeAndText_JoinsThemWithoutCultureDependence() =>
        Assert.AreEqual("COV999: Anything.", CoverageDiagnostics.Describe("COV999", "Anything."));

    [TestMethod]
    public void Codes_AreUniqueAndStable()
    {
        string[] codes = [CoverageDiagnostics.ReportMissing, CoverageDiagnostics.ReportStale, CoverageDiagnostics.ReportInvalid,
            CoverageDiagnostics.ReportEmpty, CoverageDiagnostics.StartMarkerMissing, CoverageDiagnostics.ModuleMissing];
        CollectionAssert.AreEqual(new[] { "COV001", "COV002", "COV003", "COV004", "COV005", "COV006" }, codes);
        Assert.AreEqual(codes.Length, codes.Distinct().Count());
    }
}
