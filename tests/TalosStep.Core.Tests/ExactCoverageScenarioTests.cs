using System.Globalization;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Gherkin;
using TalosStep.Quality;

namespace TalosStep.Tests;

/// <summary>Runs the English coverage scenarios against the real verifier with synthetic reports.</summary>
[TestClass]
public sealed class ExactCoverageScenarioTests
{
    private static readonly string[] Outcomes = ["Sample.cs:10:True", "Sample.cs:10:False"];

    private sealed class World : IDisposable
    {
        public SyntheticCoverage Sample { get; } = new("Sample", "Other");
        public int Lines { get; set; } = 10;
        public int Covered { get; set; } = 10;
        public string[] Hits { get; set; } = Outcomes;
        public bool OmitOtherModule { get; set; }
        public bool EmptyReport { get; set; }
        public bool? Passed { get; private set; }
        public string? Failure { get; private set; }
        public JsonElement Summary { get; private set; }

        public void Evaluate()
        {
            // One production module keeps the sample small. The second only exists to be omitted.
            if (!OmitOtherModule) Sample.Dispose();
            var sample = OmitOtherModule ? Sample : new SyntheticCoverage("Sample");
            if (EmptyReport) sample.WriteReport("run.coverage.xml");
            else sample.WriteReport("run.coverage.xml", SyntheticCoverage.Module("Sample", Lines, Covered));
            sample.WriteDecisions("Sample", Outcomes, Hits);
            try
            {
                Passed = CoverageGate.Analyze(sample.Root.FullName, sample.Root.FullName);
                using var document = JsonDocument.Parse(File.ReadAllBytes(sample.Path("coverage-summary.json")));
                Summary = document.RootElement.Clone();
            }
            catch (InvalidDataException failure) { Passed = false; Failure = failure.Message; }
            if (!OmitOtherModule) sample.Dispose();
        }

        public string[] Gaps => Summary.ValueKind == JsonValueKind.Undefined ? [] :
            Summary.GetProperty("gaps").EnumerateArray().Select(g => g.GetString()!).ToArray();

        public void Dispose() { if (Directory.Exists(Sample.Root.FullName)) Sample.Dispose(); }
    }

    private static Bindings<World> Steps() => new Bindings<World>()
        .Define("every executable line was reached", (w, _) => { w.Lines = 10; w.Covered = 10; })
        .Define("every conditional outcome was taken", (w, _) => w.Hits = Outcomes)
        .Define("one conditional outcome was never taken", (w, _) => w.Hits = ["Sample.cs:10:True"])
        .Define(@"(\d+) of (\d+) lines were reached", (m, _) => (Covered: int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture),
            Lines: int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)),
            (w, count, _) => { w.Covered = count.Covered; w.Lines = count.Lines; return Task.CompletedTask; })
        .Define("the report does not list one production module", (w, _) => w.OmitOtherModule = true)
        .Define("the report contains no modules", (w, _) => w.EmptyReport = true)
        .Define("I evaluate the coverage reports", (w, _) => w.Evaluate())
        .Define("the quality check fails", (w, _) => Assert.IsFalse(w.Passed))
        .Define("the quality check passes", (w, _) => Assert.IsTrue(w.Passed))
        .Define("the quality check fails with code COV004", (w, _) => StringAssert.StartsWith(w.Failure, "COV004:"))
        .Define("the uncovered outcome is identified", (w, _) => CollectionAssert.Contains(w.Gaps, "Sample: Sample.cs:10:False"))
        .Define("the uncovered line is identified", (w, _) => Assert.IsTrue(w.Gaps.Any(g => g.EndsWith("Sample.cs:10000", StringComparison.Ordinal))))
        .Define("the missing module is identified", (w, _) => CollectionAssert.Contains(w.Gaps, "Other: COV006: missing module"))
        .Define("no gap is listed", (w, _) => Assert.AreEqual(0, w.Gaps.Length));

    private static ScenarioCase[] Cases() =>
        FeatureReader.Read(Path.Combine(AppContext.BaseDirectory, "Features", "ExactCoverage.feature")).ToArray();

    [TestMethod]
    public void Read_TheCoverageFeature_HasFiveStableCases() =>
        CollectionAssert.AreEqual(new[] { "COV-001", "COV-002", "COV-003", "COV-004", "COV-005" }, Cases().Select(c => c.Id).ToArray());

    [TestMethod]
    [DataRow("COV-001")]
    [DataRow("COV-002")]
    [DataRow("COV-003")]
    [DataRow("COV-004")]
    [DataRow("COV-005")]
    public async Task Run_EachCoverageScenario_BehavesAsTheFeatureStates(string id)
    {
        using var world = new World();
        // Scenario COV-002 states 10000 lines, so its sample must cover that range. The step sets both numbers itself.
        await Steps().Resolve(Cases().Single(c => c.Id == id))(world, CancellationToken.None);
        Assert.IsNotNull(world.Passed);
    }

    [TestMethod]
    public void Resolve_EveryStepOfTheFeature_HasExactlyOneBinding()
    {
        var steps = Steps();
        foreach (var scenario in Cases()) steps.Resolve(scenario);
    }
}
