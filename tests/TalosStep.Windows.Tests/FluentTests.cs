using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Core;
using TalosStep.Tests;

namespace TalosStep.Integration;

[TestClass]
public sealed class FluentTests
{
    private sealed class Recorder(Outcome status = Outcome.Passed, Exception? error = null) : IPlanExecutor
    {
        public List<Command> Commands { get; } = [];
        public AttemptId? Attempt { get; private set; }
        public Task<RunResult> ExecuteAsync(AttemptId id, IReadOnlyList<Command> commands, CancellationToken token)
        {
            Attempt = id;
            Commands.AddRange(commands);
            return Task.FromResult(new RunResult(id, status, [], null, error, []));
        }
    }

    private static Suite Suite(IPlanExecutor executor) => Talos.Configure().WithExecutor(executor).Build();

    [TestMethod]
    public async Task EveryContinuationKeepsThePhaseOfTheStepBeforeIt()
    {
        var recorder = new Recorder();
        IGiven given = Suite(recorder).Scenario("S-1", "Phases").Given("a", x => x.Click("A"));
        IGiven givenAnd = given.And("b", x => x.Click("B"));
        IGiven givenBut = givenAnd.But("c", x => x.Click("C"));
        IWhen when = givenBut.When("d", x => x.Click("D"));
        IWhen whenAnd = when.And("e", x => x.Click("E"));
        IWhen whenBut = whenAnd.But("f", x => x.Click("F"));
        IThen then = whenBut.Then("g", x => x.ShouldDisplay("G"));
        IThen thenAnd = then.And("h", x => x.ShouldDisplay("H"));
        IThen thenBut = thenAnd.But("i", x => x.ShouldNotDisplay("I"));
        await thenBut.RunAsync();
        CollectionAssert.AreEqual(new[] { "Given", "Given", "Given", "When", "When", "When", "Then", "Then", "Then" },
            recorder.Commands.Select(c => c.Origin.Keyword).ToArray());
        CollectionAssert.AreEqual(new[] { "A", "B", "C", "D", "E", "F", "G", "H", "I" }, recorder.Commands.Select(c => c.Selector).ToArray());
        CollectionAssert.AreEqual(new[] { "a", "b", "c", "d", "e", "f", "g", "h", "i" }, recorder.Commands.Select(c => c.Origin.Text).ToArray());
    }

    [TestMethod]
    public async Task ContinuationsRejectBlankText()
    {
        var suite = Suite(new Recorder());
        var given = suite.Scenario("S-2", "Blank").Given("a", _ => { });
        Assert.ThrowsExactly<ArgumentException>(() => given.And(" ", _ => { }));
        Assert.ThrowsExactly<ArgumentException>(() => given.But("", _ => { }));
        var when = given.When("b", _ => { });
        Assert.ThrowsExactly<ArgumentException>(() => when.And(" ", _ => { }));
        Assert.ThrowsExactly<ArgumentException>(() => when.But("", _ => { }));
        var then = when.Then("c", x => x.ShouldDisplay("C"));
        Assert.ThrowsExactly<ArgumentException>(() => then.And(" ", _ => { }));
        Assert.ThrowsExactly<ArgumentException>(() => then.But("", _ => { }));
        await then.RunAsync();
    }

    [TestMethod]
    public async Task TryRunReturnsTheResultInsteadOfThrowing()
    {
        var failure = new FormatException("failed in the executor");
        var recorder = new Recorder(Outcome.Failed, failure);
        var result = await Expect.SucceedsAsync(() => Suite(recorder).Scenario("S-3", "Soft").Given("a", x => x.Click("A")).When("b", x => x.Click("B"))
            .Then("c", x => x.ShouldDisplay("C")).TryRunAsync());
        Assert.AreEqual(Outcome.Failed, result.Status);
        Assert.AreSame(failure, result.Error);
        var thrown = await Assert.ThrowsExactlyAsync<FormatException>(() => Suite(new Recorder(Outcome.Failed, failure)).Scenario("S-4", "Hard")
            .Given("a", x => x.Click("A")).When("b", x => x.Click("B")).Then("c", x => x.ShouldDisplay("C")).RunAsync());
        Assert.AreSame(failure, thrown);
    }

    [TestMethod]
    public async Task ABusinessPlanRunsStrictlyOrSoftly()
    {
        var failure = new TimeoutException("slow");
        var strict = Suite(new Recorder(Outcome.TimedOut, failure)).BusinessCase("B-1");
        strict.Check(new StepOrigin("Then", "x"), x => x.ShouldDisplay("A"));
        await Assert.ThrowsExactlyAsync<TimeoutException>(() => strict.RunAsync());
        var soft = Suite(new Recorder(Outcome.TimedOut, failure)).BusinessCase("B-2");
        soft.Check(new StepOrigin("Then", "x"), x => x.ShouldDisplay("A"));
        Assert.AreEqual(Outcome.TimedOut, (await Expect.SucceedsAsync(() => soft.TryRunAsync())).Status);
        var ok = Suite(new Recorder()).BusinessCase("B-3");
        ok.Act(new StepOrigin("When", "y"), x => x.Click("A"));
        Assert.AreEqual(Outcome.Passed, (await ok.RunAsync()).Status);
    }

    private sealed class SlowExecutor(Task gate) : IPlanExecutor
    {
        public async Task<RunResult> ExecuteAsync(AttemptId id, IReadOnlyList<Command> commands, CancellationToken token)
        {
            await gate.ConfigureAwait(false);
            return new(id, Outcome.Passed, [], null, null, []);
        }
    }

    [TestMethod]
    public async Task RunAsync_WhileTheExecutorIsBusy_DoesNotContinueOnTheCaller()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var plan = Suite(new SlowExecutor(gate.Task)).Direct().Click("A");
        Assert.AreEqual(0, await CallerContext.CountContinuationsAsync(() => plan.RunAsync(), gate.SetResult));
    }

    [TestMethod]
    public async Task ARunResultWithoutAnErrorButNotPassedStillFailsStrictly()
    {
        var plan = Suite(new Recorder(Outcome.Cancelled)).Direct().Click("A");
        var soft = await Expect.SucceedsAsync(() => plan.TryRunAsync());
        Assert.AreEqual(Outcome.Cancelled, soft.Status);
        var hard = Suite(new Recorder(Outcome.Cancelled)).Direct().Click("A");
        var failure = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => hard.RunAsync());
        Assert.AreEqual("Cancelled", failure.Message);
    }

    [TestMethod]
    public async Task EachSuiteCallGetsAFreshRunAndTheRequestedIdentity()
    {
        var recorder = new Recorder();
        var suite = Suite(recorder);
        await suite.Direct("first", 2).Click("A").RunAsync();
        Assert.AreEqual(("first", 2), (recorder.Attempt!.CaseId, recorder.Attempt.Number));
        string firstRun = recorder.Attempt.RunId;
        await suite.Direct().Click("A").RunAsync();
        Assert.AreEqual(("direct", 1), (recorder.Attempt.CaseId, recorder.Attempt.Number));
        Assert.AreNotEqual(firstRun, recorder.Attempt.RunId);
        await suite.Scenario("sc", "Title", 3).Given("a", x => x.Click("A")).When("b", x => x.Click("B")).Then("c", x => x.ShouldDisplay("C")).RunAsync();
        Assert.AreEqual(("sc", 3), (recorder.Attempt.CaseId, recorder.Attempt.Number));
    }

    [TestMethod]
    public void TheWindowShortcutUsesTheConfiguredApplication()
    {
        const string key = "TALOSSTEP_APPLICATION";
        string? old = Environment.GetEnvironmentVariable(key);
        try
        {
            Environment.SetEnvironmentVariable(key, Fixture.Demo);
            Assert.IsNotNull(Talos.Window("XML Validator"));
            Environment.SetEnvironmentVariable(key, null);
            Assert.ThrowsExactly<ArgumentException>(() => Talos.Window("XML Validator"));
        }
        finally { Environment.SetEnvironmentVariable(key, old); }
    }
}
