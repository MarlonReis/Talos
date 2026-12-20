using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Mutation;

namespace TalosStep.Tests;

[TestClass]
public sealed class MutationResumeTests
{
    private const string Source = "public static class V { public static bool A(int n) => n > 0 && n < 10 || n == 7; }";

    private static Change[] Changes()
    {
        var tree = CSharpSyntaxTree.ParseText(Source, path: Path.GetFullPath("/r/src/Sample/V.cs"));
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p));
        return Discovery.Enumerate(Path.GetFullPath("/r"), new Unit("Sample", Path.GetFullPath("/r/src/Sample"),
            CSharpCompilation.Create("Sample", [tree], references))).ToArray();
    }

    private sealed class Covered : IBaselineCoverage { public bool Covers(Change change) => true; }

    /// <summary>Always kills, and remembers which mutants it was asked to run.</summary>
    private sealed class KillingRunner : ITrialRunner
    {
        public List<string> Asked { get; } = [];
        private static readonly Dictionary<string, string> Same = new() { ["Sample"] = new string('a', 64) };

        public Task<SuiteRun> RunAsync(Change? change, string key, CancellationToken token)
        {
            if (change != null && !key.Contains('-', StringComparison.Ordinal)) Asked.Add(change.Id);
            if (change == null) return Task.FromResult(new SuiteRun(TrialStatus.Passed, ["T"], [], Same));
            return Task.FromResult(new SuiteRun(TrialStatus.Failed, ["T"], ["T"], new Dictionary<string, string> { ["Sample"] = new string('b', 64) }));
        }
    }

    private static Task<(Baseline Baseline, List<MutantResult> Results)> Run(ITrialRunner runner, Change[] changes,
        Action<IReadOnlyList<MutantResult>>? onResult = null, IReadOnlyList<MutantResult>? done = null) =>
        new CampaignRunner(runner, new Covered(), TimeProvider.System).RunAsync(changes, changes.Length, CancellationToken.None, onResult, done);

    [TestMethod]
    public async Task Run_ReportsProgressAfterEveryMutant()
    {
        var changes = Changes();
        var counts = new List<int>();
        await Run(new KillingRunner(), changes, soFar => counts.Add(soFar.Count));
        CollectionAssert.AreEqual(Enumerable.Range(1, changes.Length).ToArray(), counts.ToArray());
    }

    [TestMethod]
    public async Task Run_WhenResumed_DoesNotRunTheFinishedMutantsAgain()
    {
        var changes = Changes();
        var first = new KillingRunner();
        var (_, partial) = await new CampaignRunner(first, new Covered(), TimeProvider.System).RunAsync(changes, 3, CancellationToken.None);
        Assert.AreEqual(3, partial.Count);
        var second = new KillingRunner();
        var (_, results) = await Run(second, changes, done: partial);
        CollectionAssert.AreEqual(changes.Skip(3).Select(c => c.Id).ToArray(), second.Asked.ToArray(), "Only the remaining mutants run.");
        CollectionAssert.AreEqual(changes.Select(c => c.Id).ToArray(), results.Select(r => r.MutantId).ToArray(), "The saved ones come first, in order.");
    }

    [TestMethod]
    public async Task Run_WhenResumed_GivesTheSameOutcomesAsAnUninterruptedRun()
    {
        var changes = Changes();
        var (_, whole) = await Run(new KillingRunner(), changes);
        var (_, partial) = await new CampaignRunner(new KillingRunner(), new Covered(), TimeProvider.System).RunAsync(changes, 2, CancellationToken.None);
        var (_, resumed) = await Run(new KillingRunner(), changes, done: partial);
        CollectionAssert.AreEqual(whole.Select(r => (r.MutantId, r.Outcome)).ToArray(), resumed.Select(r => (r.MutantId, r.Outcome)).ToArray());
    }

    [TestMethod]
    public async Task Run_WhenEverythingWasAlreadyDone_RunsNoMutantAndStillPasses()
    {
        var changes = Changes();
        var (_, whole) = await Run(new KillingRunner(), changes);
        var runner = new KillingRunner();
        var (_, again) = await Run(runner, changes, done: whole);
        Assert.AreEqual(0, runner.Asked.Count);
        Assert.AreEqual(changes.Length, again.Count);
        Assert.IsTrue(CampaignGate.Evaluate(changes.Length, again.Select(r => r.Outcome).ToArray()).Passed);
    }

    [TestMethod]
    public async Task Run_WithASavedResultForAnotherInventory_Refuses()
    {
        var changes = Changes();
        var (_, whole) = await Run(new KillingRunner(), changes);
        var foreign = whole.Take(1).Select(r => r with { MutantId = "000000000000000000000000" }).ToList();
        var failure = await Assert.ThrowsExactlyAsync<InvalidDataException>(() => Run(new KillingRunner(), changes, done: foreign));
        Assert.AreEqual("The saved results do not belong to this inventory.", failure.Message);
    }

    [TestMethod]
    public async Task Run_WithTheSameSavedResultTwice_Refuses()
    {
        var changes = Changes();
        var (_, whole) = await Run(new KillingRunner(), changes);
        await Assert.ThrowsExactlyAsync<InvalidDataException>(() => Run(new KillingRunner(), changes, done: [whole[0], whole[0]]));
    }

    // ---- The saved file ----------------------------------------------------------------------------------------

    private static MutantResult Result(string id) => new(id, "src/Sample/V.cs", 1, "ReplaceOperator", Outcomes.Killed, "T", 5, "> -> >=",
        new string('a', 64), new string('b', 64), true, "trials/" + id);

    [TestMethod]
    public void SaveThenLoad_ReturnsTheSameResults()
    {
        string path = Path.Combine(Path.GetTempPath(), "talos-progress-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            Progress.Save(path, "inventory-1", [Result("a"), Result("b")]);
            var loaded = Progress.Load(path, "inventory-1");
            CollectionAssert.AreEqual(new[] { "a", "b" }, loaded.Select(r => r.MutantId).ToArray());
            Assert.AreEqual("T", loaded[0].KillingTest);
            Assert.IsFalse(File.Exists(path + ".tmp"), "The temporary file is replaced, not left behind.");
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    public void Save_Twice_ReplacesTheFileWithTheLatestResults()
    {
        string path = Path.Combine(Path.GetTempPath(), "talos-progress-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            Progress.Save(path, "i", [Result("a")]);
            Progress.Save(path, "i", [Result("a"), Result("b"), Result("c")]);
            Assert.AreEqual(3, Progress.Load(path, "i").Count);
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    public void Load_ForAnotherInventory_Refuses()
    {
        string path = Path.Combine(Path.GetTempPath(), "talos-progress-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            Progress.Save(path, "inventory-1", [Result("a")]);
            var failure = Assert.ThrowsExactly<InvalidDataException>(() => Progress.Load(path, "inventory-2"));
            Assert.AreEqual("The saved progress belongs to a different inventory and cannot be resumed.", failure.Message);
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    public void Load_ForOtherOperatorRules_Refuses()
    {
        string path = Path.Combine(Path.GetTempPath(), "talos-progress-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            Progress.Save(path, "i", [Result("a")]);
            File.WriteAllText(path, File.ReadAllText(path).Replace("\"catalogVersion\": " + CatalogRules.Version, "\"catalogVersion\": " + (CatalogRules.Version - 1)));
            var failure = Assert.ThrowsExactly<InvalidDataException>(() => Progress.Load(path, "i"));
            Assert.AreEqual("The saved progress was made with other operator rules and cannot be resumed.", failure.Message);
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    public void Load_WithNothingSaved_Refuses()
    {
        string path = Path.Combine(Path.GetTempPath(), "talos-progress-" + Guid.NewGuid().ToString("N") + ".json");
        var failure = Assert.ThrowsExactly<InvalidDataException>(() => Progress.Load(path, "i"));
        Assert.AreEqual("There is no saved progress to resume in this folder.", failure.Message);
    }

    [TestMethod]
    public void Load_WithAnEmptyDocument_Refuses()
    {
        string path = Path.Combine(Path.GetTempPath(), "talos-progress-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, "null");
            Assert.ThrowsExactly<InvalidDataException>(() => Progress.Load(path, "i"));
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    public void Options_WithResume_SetsTheFlag()
    {
        Assert.IsTrue(Options.Parse(["--resume"]).Resume);
        Assert.IsFalse(Options.Parse([]).Resume);
        var combined = Options.Parse(["--scope", "portable", "--resume", "10"]);
        Assert.IsTrue(combined.Resume);
        Assert.AreEqual(10, combined.Limit);
    }
}
