using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Mutation;

namespace TalosStep.Tests;

/// <summary>
/// Runs the real campaign logic against a tiny validator that is compiled for every mutant. The tests run for real, so a mutant that
/// changes behavior is caught by a failing check and one that does not is reported as it truly behaves.
/// </summary>
[TestClass]
public sealed class MutationCampaignTests
{
    private const string Source = "public static class Validator { public static bool Accept(int attempt) => attempt > 0; }";
    private const string File = "src/Sample/Validator.cs";

    private static readonly string[] Digests = ["a"];

    private sealed record Check(string Name, int Input, bool Expected);

    /// <summary>Compiles the validator and runs the named checks. A failed check carries an assertion message, like a real MSTest failure.</summary>
    private sealed class InMemoryRunner(Check[] checks, string original = Source) : ITrialRunner
    {
        public int Runs { get; private set; }
        public Func<Change?, string, SuiteRun?>? Override { get; set; }

        public Task<SuiteRun> RunAsync(Change? change, string key, CancellationToken token)
        {
            Runs++;
            if (Override?.Invoke(change, key) is { } forced) return Task.FromResult(forced);
            string code = change == null ? original : change.Apply(original);
            var failures = new List<string>();
            var accept = Load(code);
            foreach (var check in checks)
                if (accept(check.Input) != check.Expected) failures.Add(check.Name);
            string digest = Discovery.Hash(code);
            var digests = new Dictionary<string, string> { ["Sample"] = digest };
            string status = failures.Count == 0 ? TrialStatus.Passed : TrialStatus.Failed;
            return Task.FromResult(new SuiteRun(status, checks.Select(c => c.Name).Order().ToArray(), [.. failures], digests));
        }

        private static Func<int, bool> Load(string code)
        {
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
                .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p));
            var compilation = CSharpCompilation.Create("V" + Guid.NewGuid().ToString("N"), [CSharpSyntaxTree.ParseText(code)], references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            using var stream = new MemoryStream();
            Assert.IsTrue(compilation.Emit(stream).Success, "The mutant must compile.");
            stream.Position = 0;
            var context = new AssemblyLoadContext(null, true);
            var assembly = context.LoadFromStream(stream);
            var method = assembly.GetType("Validator")!.GetMethod("Accept", BindingFlags.Public | BindingFlags.Static)!;
            return input => (bool)method.Invoke(null, [input])!;
        }
    }

    private sealed class AllCovered : IBaselineCoverage { public bool Covers(Change change) => true; }

    private sealed class NoneCovered : IBaselineCoverage { public bool Covers(Change change) => false; }

    private static Change[] Changes(string code = Source)
    {
        var tree = CSharpSyntaxTree.ParseText(code, path: Path.GetFullPath("/r/" + File));
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p));
        var unit = new Unit("Sample", Path.GetFullPath("/r/src/Sample"), CSharpCompilation.Create("Sample", [tree], references));
        return Discovery.Enumerate(Path.GetFullPath("/r"), unit).ToArray();
    }

    private static Task<(Baseline Baseline, List<MutantResult> Results)> Campaign(ITrialRunner runner, IBaselineCoverage coverage, Change[] changes, int? limit = null) =>
        new CampaignRunner(runner, coverage, TimeProvider.System).RunAsync(changes, limit ?? changes.Length, CancellationToken.None);

    // ---- The acceptance scenario ------------------------------------------------------------------------------

    [TestMethod]
    public async Task Run_WithoutABoundaryTest_TheBoundaryMutantSurvives()
    {
        // The original validator accepts 1 and rejects 5 and -3, but nothing checks the lower bound itself.
        var runner = new InMemoryRunner([new("AcceptsOne", 1, true), new("RejectsNegative", -3, false)]);
        var (_, results) = await Campaign(runner, new AllCovered(), Changes());
        var boundary = results.Single(r => r.OperatorName == "ReplaceOperator" && r.Alteration == "> -> >=");
        Assert.AreEqual(Outcomes.Survived, boundary.Outcome);
        Assert.IsNull(boundary.KillingTest);
    }

    [TestMethod]
    public async Task Run_AfterAddingTheBoundaryTest_TheSameMutantIsKilledAndConfirmed()
    {
        var runner = new InMemoryRunner([new("AcceptsOne", 1, true), new("RejectsNegative", -3, false), new("RejectsZero", 0, false)]);
        var (baseline, results) = await Campaign(runner, new AllCovered(), Changes());
        var boundary = results.Single(r => r.OperatorName == "ReplaceOperator" && r.Alteration == "> -> >=");
        Assert.AreEqual(Outcomes.Killed, boundary.Outcome);
        Assert.AreEqual("RejectsZero", boundary.KillingTest);
        Assert.AreEqual(3, baseline.Tests.Length);
        Assert.AreNotEqual(boundary.OriginalSha256, boundary.MutantSha256, "The mutant is a different binary from the original.");
    }

    [TestMethod]
    public async Task Run_TheBoundaryTest_PassesOnTheOriginalBuild()
    {
        var checks = new Check[] { new("RejectsZero", 0, false) };
        var original = await new InMemoryRunner(checks).RunAsync(null, "baseline", CancellationToken.None);
        Assert.AreEqual(TrialStatus.Passed, original.Status);
        Assert.AreEqual(0, original.Failures.Length);
    }

    [TestMethod]
    public async Task Run_AKill_RunsTheOriginalAgainAsAControl()
    {
        var keys = new List<string>();
        var runner = new InMemoryRunner([new("RejectsZero", 0, false)]);
        var recording = new RecordingRunner(runner, keys);
        var changes = Changes().Where(c => c.Alteration == "> -> >=").ToArray();
        await Campaign(recording, new AllCovered(), changes);
        CollectionAssert.AreEqual(new[] { "baseline", changes[0].Id, changes[0].Id + "-confirm", changes[0].Id + "-control" }, keys);
    }

    private sealed class RecordingRunner(ITrialRunner inner, List<string> keys) : ITrialRunner
    {
        public Task<SuiteRun> RunAsync(Change? change, string key, CancellationToken token)
        {
            keys.Add(key);
            return inner.RunAsync(change, key, token);
        }
    }

    // ---- Things that must block approval ---------------------------------------------------------------------

    [TestMethod]
    public async Task Run_WhenATrialTimesOut_TheMutantIsTimeoutAndTheCampaignFails()
    {
        var changes = Changes().Where(c => c.Alteration == "> -> >=").ToArray();
        var runner = new InMemoryRunner([new("RejectsZero", 0, false)])
        {
            Override = (change, _) => change == null ? null : new SuiteRun(TrialStatus.Timeout, [], [], new Dictionary<string, string>())
        };
        var (_, results) = await Campaign(runner, new AllCovered(), changes);
        Assert.AreEqual(Outcomes.Timeout, results.Single().Outcome);
        Assert.IsFalse(CampaignGate.Evaluate(changes.Length, results.Select(r => r.Outcome).ToArray()).Passed);
    }

    [TestMethod]
    public async Task Run_WhenAMutantDoesNotCompile_ItIsInvalidAndNeverKilled()
    {
        var changes = Changes().Where(c => c.Alteration == "> -> >=").ToArray();
        var runner = new InMemoryRunner([new("RejectsZero", 0, false)])
        {
            Override = (change, _) => change == null ? null : new SuiteRun(TrialStatus.Invalid, [], [], new Dictionary<string, string>())
        };
        var (_, results) = await Campaign(runner, new AllCovered(), changes);
        Assert.AreEqual(Outcomes.Invalid, results.Single().Outcome);
    }

    [TestMethod]
    public async Task Run_WhenALineWasNeverExecutedByTheOriginalSuite_TheMutantIsNoCoverage()
    {
        var changes = Changes().Where(c => c.Alteration == "> -> >=").ToArray();
        var (_, results) = await Campaign(new InMemoryRunner([new("AcceptsOne", 1, true)]), new NoneCovered(), changes);
        Assert.AreEqual(Outcomes.NoCoverage, results.Single().Outcome);
        Assert.IsFalse(results.Single().BaselineLineHit);
    }

    [TestMethod]
    public async Task Run_WhenTheChangeProducesTheSameBinary_TheMutantIsEquivalentSuspected()
    {
        var changes = Changes().Where(c => c.Alteration == "> -> >=").ToArray();
        // The runner reports the original's digest for the mutant, as an optimizer-neutral change would.
        var runner = new InMemoryRunner([new("RejectsZero", 0, false)])
        {
            Override = (change, _) => change == null ? null :
                new SuiteRun(TrialStatus.Failed, ["RejectsZero"], ["RejectsZero"], new Dictionary<string, string> { ["Sample"] = Discovery.Hash(Source) })
        };
        var (_, results) = await Campaign(runner, new AllCovered(), changes);
        Assert.AreEqual(Outcomes.EquivalentSuspected, results.Single().Outcome);
        Assert.IsFalse(CampaignGate.Evaluate(1, [results.Single().Outcome]).Passed, "A suspected equivalent blocks approval until analysed.");
    }

    [TestMethod]
    public async Task Run_WhenAFailureDoesNotRepeat_TheMutantIsNotKilled()
    {
        var changes = Changes().Where(c => c.Alteration == "> -> >=").ToArray();
        var real = new InMemoryRunner([new("RejectsZero", 0, false)]);
        var calls = 0;
        real.Override = (change, key) => change != null && key.EndsWith("-confirm", StringComparison.Ordinal) && ++calls > 0
            ? new SuiteRun(TrialStatus.Passed, ["RejectsZero"], [], new Dictionary<string, string> { ["Sample"] = Discovery.Hash(changes[0].Apply(Source)) }) : null;
        var (_, results) = await Campaign(real, new AllCovered(), changes);
        Assert.AreEqual(Outcomes.InfrastructureError, results.Single().Outcome, "A flaky failure cannot kill.");
        Assert.AreEqual(1, calls);
    }

    [TestMethod]
    public async Task Run_WithALimitBelowTheInventory_IsPartialAndTheGateRefusesIt()
    {
        const string larger = "public static class Validator { public static bool Accept(int attempt) => attempt > 0 && attempt < 100 || attempt == 7; }";
        var changes = Changes(larger);
        Assert.IsTrue(changes.Length > 2, "The larger validator must give more than two mutants.");
        var (_, results) = await Campaign(new InMemoryRunner([new("RejectsZero", 0, false)], larger), new AllCovered(), changes, limit: 2);
        Assert.AreEqual(2, results.Count);
        var verdict = CampaignGate.Evaluate(changes.Length, results.Select(r => r.Outcome).ToArray());
        Assert.IsFalse(verdict.Passed);
        StringAssert.StartsWith(verdict.Reasons[0], "Only 2 of " + changes.Length);
    }

    [TestMethod]
    public async Task Run_WithNoMutantsToExecute_ThrowsInsteadOfPassing()
    {
        var failure = await Assert.ThrowsExactlyAsync<InvalidDataException>(() => Campaign(new InMemoryRunner([]), new AllCovered(), []));
        Assert.AreEqual("The mutation inventory is empty.", failure.Message);
    }

    [TestMethod]
    public async Task Run_WhenTheOriginalSuiteIsNotClean_ThrowsBeforeTryingAnyMutant()
    {
        var runner = new InMemoryRunner([new("Broken", 1, false)]);
        var failure = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => Campaign(runner, new AllCovered(), Changes()));
        Assert.AreEqual("The original suite is not clean.", failure.Message);
        Assert.AreEqual(1, runner.Runs, "Only the baseline ran.");
    }

    [TestMethod]
    public async Task Run_WhenTheBaselineDoesNotRecordAModule_ThrowsInsteadOfGuessing()
    {
        var runner = new InMemoryRunner([new("RejectsZero", 0, false)])
        {
            Override = (change, _) => change == null ? new SuiteRun(TrialStatus.Passed, ["RejectsZero"], [], new Dictionary<string, string>()) : null
        };
        var failure = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => Campaign(runner, new AllCovered(), Changes()));
        Assert.AreEqual("Baseline module missing.", failure.Message);
    }

    [TestMethod]
    public async Task Run_WithACancelledToken_StopsWithoutRecordingAResult()
    {
        using var cancel = new CancellationTokenSource();
        var runner = new InMemoryRunner([new("RejectsZero", 0, false)]);
        cancel.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            new CampaignRunner(runner, new AllCovered(), TimeProvider.System).RunAsync(Changes(), 5, cancel.Token));
    }

    [TestMethod]
    public async Task Run_WithALimitOfZero_Throws() =>
        await Assert.ThrowsExactlyAsync<ArgumentOutOfRangeException>(() => Campaign(new InMemoryRunner([]), new AllCovered(), Changes(), limit: 0));

    [TestMethod]
    public async Task Run_EveryGeneratedMutant_GetsExactlyOneResultWithItsOwnId()
    {
        var changes = Changes();
        var (_, results) = await Campaign(new InMemoryRunner([new("AcceptsOne", 1, true), new("RejectsZero", 0, false), new("RejectsNegative", -3, false)]),
            new AllCovered(), changes);
        CollectionAssert.AreEqual(changes.Select(c => c.Id).ToArray(), results.Select(r => r.MutantId).ToArray());
        Assert.IsTrue(results.All(r => Outcomes.All.Contains(r.Outcome)));
        Assert.IsTrue(results.All(r => r.SourceFile == File && r.Line == 1));
    }

    // ---- Report ------------------------------------------------------------------------------------------------

    [TestMethod]
    public async Task Summary_ForAPassingCampaign_StatesThePassAndEveryRequiredField()
    {
        var changes = Changes();
        var runner = new InMemoryRunner([new("AcceptsOne", 1, true), new("RejectsZero", 0, false), new("RejectsNegative", -3, false), new("RejectsTen", 10, true)]);
        var (baseline, results) = await Campaign(runner, new AllCovered(), changes);
        var context = new CampaignContext("rev", ".NET", "Release", "portable", ["Sample"], "core", baseline.Tests.Length, baseline.Digests);
        string json = System.Text.Json.JsonSerializer.Serialize(Report.Summary(changes, results, context, null, partial: false), Report.Json);
        using var document = System.Text.Json.JsonDocument.Parse(json);
        var root = document.RootElement;
        Assert.AreEqual(CatalogRules.Version, root.GetProperty("catalogVersion").GetInt32());
        Assert.AreEqual(changes.Length, root.GetProperty("generated").GetInt32());
        Assert.AreEqual(root.GetProperty("generated").GetInt32(), root.GetProperty("executed").GetInt32());
        foreach (var field in new[] { "mutantId", "sourceFile", "line", "operatorName", "outcome", "killingTest", "durationMs" })
            Assert.IsTrue(root.GetProperty("results")[0].TryGetProperty(field, out _), "Missing field " + field);
        Assert.AreEqual(root.GetProperty("killed").GetInt32() == changes.Length, root.GetProperty("passed").GetBoolean());
        foreach (var state in Outcomes.All) Assert.IsTrue(root.GetProperty("outcomes").TryGetProperty(state, out _), state);
    }

    [TestMethod]
    public async Task Summary_ForAPartialRun_NeverClaimsToHavePassed()
    {
        var changes = Changes();
        var (baseline, results) = await Campaign(new InMemoryRunner([new("RejectsZero", 0, false)]), new AllCovered(), changes, limit: 1);
        var context = new CampaignContext("rev", ".NET", "Release", "portable", ["Sample"], "core", baseline.Tests.Length, baseline.Digests);
        using var document = System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(
            Report.Summary(changes, results, context, null, partial: true), Report.Json));
        Assert.IsFalse(document.RootElement.GetProperty("passed").GetBoolean());
        Assert.IsTrue(document.RootElement.GetProperty("partial").GetBoolean());
    }
}
