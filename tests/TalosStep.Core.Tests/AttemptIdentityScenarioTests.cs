using System.Globalization;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Core;
using TalosStep.Gherkin;

namespace TalosStep.Tests;

/// <summary>Runs the English acceptance scenarios for attempt identity through the project's own Gherkin reader and bindings.</summary>
[TestClass]
public sealed class AttemptIdentityScenarioTests
{
    /// <summary>Counts how many times a process would be started. It is the only way the scenario can launch anything.</summary>
    private sealed class CountingExecutor : IPlanExecutor
    {
        public int Started { get; private set; }

        public Task<RunResult> ExecuteAsync(AttemptId attempt, IReadOnlyList<Command> commands, CancellationToken token)
        {
            Started++;
            return Task.FromResult(new RunResult(attempt, Outcome.Passed, [], null, null, []));
        }
    }

    private sealed class World
    {
        public CountingExecutor Executor { get; } = new();
        public string RunId { get; set; } = "";
        public string CaseId { get; set; } = "";
        public AttemptId? Attempt { get; set; }
        public Exception? Rejection { get; set; }
    }

    private static Bindings<World> Steps() => new Bindings<World>()
        .Define("a run with a valid case identifier", (world, _) =>
        {
            world.RunId = "run-1";
            world.CaseId = AttemptId.Validate("XML-001");
        })
        .Define(@"I request attempt number (-?\d+)", (match, _) => int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture),
            async (world, number, token) =>
            {
                try
                {
                    world.Attempt = new AttemptId(world.RunId, world.CaseId, number);
                    await world.Executor.ExecuteAsync(world.Attempt, [], token);
                }
                catch (ArgumentOutOfRangeException failure)
                {
                    world.Rejection = failure;
                }
            })
        .Define("the attempt is rejected", (world, _) =>
        {
            Assert.IsInstanceOfType<ArgumentOutOfRangeException>(world.Rejection);
            Assert.IsNull(world.Attempt);
        })
        .Define("the attempt is accepted", (world, _) =>
        {
            Assert.IsNull(world.Rejection);
            Assert.AreEqual("run-1/XML-001/attempt-01", world.Attempt!.ToString());
        })
        .Define("no process is started", (world, _) => Assert.AreEqual(0, world.Executor.Started))
        .Define("the process is started once", (world, _) => Assert.AreEqual(1, world.Executor.Started));

    private static ScenarioCase[] Cases() =>
        FeatureReader.Read(Path.Combine(AppContext.BaseDirectory, "Features", "AttemptIdentity.feature")).ToArray();

    [TestMethod]
    public void Read_TheIdentityFeature_FindsThreeCasesWithStableIds()
    {
        var cases = Cases();
        CollectionAssert.AreEqual(new[] { "ID-001", "ID-002", "ID-004", "ID-003" }, cases.Select(c => c.Id).ToArray());
        Assert.IsTrue(cases.All(c => c.Tags.Contains("Identity")));
        Assert.IsTrue(cases.All(c => c.Rule == "An attempt number is a positive integer"));
    }

    [TestMethod]
    public async Task Run_RejectingANonPositiveAttemptNumber_RejectsTheAttemptAndStartsNoProcess()
    {
        var world = new World();
        await Steps().Resolve(Cases().Single(c => c.Id == "ID-001"))(world, CancellationToken.None);
        Assert.AreEqual(0, world.Executor.Started);
        Assert.IsInstanceOfType<ArgumentOutOfRangeException>(world.Rejection);
    }

    [TestMethod]
    public async Task Run_EveryOutlineRow_RejectsTheAttemptAndStartsNoProcess()
    {
        var rows = Cases().Where(c => c.Example != null).ToArray();
        Assert.AreEqual(2, rows.Length);
        foreach (var row in rows)
        {
            var world = new World();
            await Steps().Resolve(row)(world, CancellationToken.None);
            Assert.AreEqual(0, world.Executor.Started, row.Title);
        }
        CollectionAssert.AreEqual(new[] { "Reject -1 as an attempt number", "Reject -2147483648 as an attempt number" },
            rows.Select(r => r.Title).ToArray());
    }

    [TestMethod]
    public async Task Run_TheFirstAttempt_IsAcceptedAndStartsTheProcessOnce()
    {
        var world = new World();
        await Steps().Resolve(Cases().Single(c => c.Id == "ID-003"))(world, CancellationToken.None);
        Assert.AreEqual(1, world.Executor.Started);
        Assert.IsNull(world.Rejection);
    }

    [TestMethod]
    public void Resolve_WithoutABindingForTheRejection_FailsBeforeAnyStepRuns()
    {
        var incomplete = new Bindings<World>().Define("a run with a valid case identifier", (_, _) => Assert.Fail("Must not run."));
        var failure = Assert.ThrowsExactly<FormatException>(() => incomplete.Resolve(Cases().First(c => c.Id == "ID-001")));
        StringAssert.EndsWith(failure.Message, "Undefined step.");
    }

    [TestMethod]
    public void Read_TheFeatureFile_IsEnglishAndDeclaresItsLanguageFirst()
    {
        string text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Features", "AttemptIdentity.feature"));
        Assert.IsTrue(text.StartsWith("# language: en", StringComparison.Ordinal));
        Assert.IsFalse(System.Text.RegularExpressions.Regex.IsMatch(text, @"\b(Dado|Quando|Então|Funcionalidade|Cenário)\b"));
    }
}
