using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Gherkin;
using TalosStep.Mutation;

namespace TalosStep.Tests;

/// <summary>Runs the English mutation scenarios through the real campaign. The validator is compiled for each mutant, so the tests are real.</summary>
[TestClass]
public sealed class MutationDetectionScenarioTests
{
    private const string Original = "public static class Validator { public static bool Accept(int attempt) => attempt > 0; }";
    private const string Larger = "public static class Validator { public static bool Accept(int attempt) => attempt > 0 && attempt < 100 || attempt == 7; }";

    private sealed class World
    {
        public bool BoundaryTest { get; set; }
        public bool Repeats { get; set; } = true;
        public bool TimesOut { get; set; }
        public bool Partial { get; set; }
        public List<MutantResult> Results { get; private set; } = [];
        public int Generated { get; private set; }
        public bool? BoundaryPassesOnOriginal { get; private set; }
        public bool? BoundaryFailsOnMutant { get; private set; }
        public MutantResult Boundary => Results.Single(r => r.Alteration == "> -> >=");

        public async Task RunAsync()
        {
            string source = Partial ? Larger : Original;
            var changes = Changes(source);
            Generated = changes.Length;
            var runner = new Runner(source, BoundaryTest, Repeats, TimesOut);
            (_, Results) = await new CampaignRunner(runner, new Covered(), TimeProvider.System)
                .RunAsync(changes, Partial ? 1 : changes.Length, CancellationToken.None);
            // The boundary test expects zero to be rejected, so it passes exactly when the validator returns false.
            BoundaryPassesOnOriginal = Runner.Check(source, 0) == false;
            var mutant = changes.FirstOrDefault(c => c.Alteration == "> -> >=");
            BoundaryFailsOnMutant = mutant == null ? null : Runner.Check(mutant.Apply(source), 0) == true;
        }
    }

    private sealed class Covered : IBaselineCoverage { public bool Covers(Change change) => true; }

    private sealed class Runner(string source, bool boundaryTest, bool repeats, bool timesOut) : ITrialRunner
    {

        /// <summary>Returns what Accept gives for the input in the given code.</summary>
        public static bool Check(string code, int input)
        {
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
                .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p));
            var compilation = CSharpCompilation.Create("V" + Guid.NewGuid().ToString("N"), [CSharpSyntaxTree.ParseText(code)], references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            using var stream = new MemoryStream();
            Assert.IsTrue(compilation.Emit(stream).Success);
            stream.Position = 0;
            var assembly = new AssemblyLoadContext(null, true).LoadFromStream(stream);
            return (bool)assembly.GetType("Validator")!.GetMethod("Accept", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, [input])!;
        }

        public Task<SuiteRun> RunAsync(Change? change, string key, CancellationToken token)
        {
            string code = change == null ? source : change.Apply(source);
            var tests = boundaryTest ? new[] { "BoundaryTest", "OtherTest" } : ["OtherTest"];
            bool rejectsZero = !Check(code, 0);
            var digests = new Dictionary<string, string> { ["Sample"] = Discovery.Hash(code) };
            if (change != null && timesOut) return Task.FromResult(new SuiteRun(TrialStatus.Timeout, [], [], new Dictionary<string, string>()));
            bool fails = boundaryTest && !rejectsZero;
            // The first run of a mutant fails. A confirmation run passes when the failure was a one-off.
            if (change != null && key.EndsWith("-confirm", StringComparison.Ordinal) && !repeats) fails = false;
            return Task.FromResult(new SuiteRun(fails ? TrialStatus.Failed : TrialStatus.Passed, tests.Order().ToArray(),
                fails ? ["BoundaryTest"] : [], digests));
        }
    }

    private static Change[] Changes(string code)
    {
        var tree = CSharpSyntaxTree.ParseText(code, path: Path.GetFullPath("/r/src/Sample/Validator.cs"));
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p));
        return Discovery.Enumerate(Path.GetFullPath("/r"), new Unit("Sample", Path.GetFullPath("/r/src/Sample"),
            CSharpCompilation.Create("Sample", [tree], references))).ToArray();
    }

    private static Bindings<World> Steps() => new Bindings<World>()
        .Define("the original validator rejects attempt number 0", (_, _) => Assert.IsFalse(Runner.Check(Original, 0)))
        .Define("a test checks attempt number 0", (w, _) => w.BoundaryTest = true)
        .Define("no test checks attempt number 0", (w, _) => w.BoundaryTest = false)
        .Define("the lower bound changes to accept zero", (_, _) => 0, (w, _, _) => w.RunAsync())
        .Define("the failure does not repeat on a second run", (_, _) => 0, (w, _, _) => { w.Repeats = false; return w.RunAsync(); })
        .Define("the run exceeds its time limit", (_, _) => 0, (w, _, _) => { w.TimesOut = true; return w.RunAsync(); })
        .Define("only part of the inventory is executed", (_, _) => 0, (w, _, _) => { w.Partial = true; return w.RunAsync(); })
        .Define("the boundary test fails on the mutant", (w, _) => Assert.IsTrue(w.BoundaryFailsOnMutant))
        .Define("the same test passes on the original build", (w, _) => Assert.IsTrue(w.BoundaryPassesOnOriginal))
        .Define("the mutant is reported as Killed by that test", (w, _) =>
        {
            Assert.AreEqual(Outcomes.Killed, w.Boundary.Outcome);
            Assert.AreEqual("BoundaryTest", w.Boundary.KillingTest);
        })
        .Define("the mutant is reported as (Survived|InfrastructureError|Timeout)", (m, _) => m.Groups[1].Value, (w, state, _) =>
        {
            Assert.AreEqual(state, w.Boundary.Outcome);
            return Task.CompletedTask;
        })
        .Define("the campaign does not pass", (w, _) =>
            Assert.IsFalse(CampaignGate.Evaluate(w.Generated, w.Results.Select(r => r.Outcome).ToArray()).Passed));

    private static ScenarioCase[] Cases() =>
        FeatureReader.Read(Path.Combine(AppContext.BaseDirectory, "Features", "MutationDetection.feature")).ToArray();

    [TestMethod]
    public void Read_TheMutationFeature_HasFiveStableCases() =>
        CollectionAssert.AreEqual(new[] { "MUT-001", "MUT-002", "MUT-003", "MUT-004", "MUT-005" }, Cases().Select(c => c.Id).ToArray());

    [TestMethod]
    [DataRow("MUT-001")]
    [DataRow("MUT-002")]
    [DataRow("MUT-003")]
    [DataRow("MUT-004")]
    [DataRow("MUT-005")]
    public async Task Run_EachMutationScenario_BehavesAsTheFeatureStates(string id)
    {
        var world = new World();
        await Steps().Resolve(Cases().Single(c => c.Id == id))(world, CancellationToken.None);
        Assert.IsTrue(world.Results.Count > 0, "The scenario must have run a campaign.");
    }

    [TestMethod]
    public void Resolve_EveryStepOfTheFeature_HasExactlyOneBinding()
    {
        var steps = Steps();
        foreach (var scenario in Cases()) steps.Resolve(scenario);
    }
}
