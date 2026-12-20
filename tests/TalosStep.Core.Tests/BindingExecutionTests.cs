using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Gherkin;

namespace TalosStep.Tests;

[TestClass]
public sealed class BindingExecutionTests
{
    private static ScenarioCase Case(string steps) => FeatureReader.Parse("Feature: F\nScenario: S\n" + steps, "b.feature").Single();

    [TestMethod]
    public async Task DefineAsync_AnAsynchronousCallback_IsAwaitedBeforeTheNextStepStarts()
    {
        var order = new List<string>();
        var bindings = new Bindings<List<string>>()
            .DefineAsync("slow", async (list, step, token) =>
            {
                list.Add("start " + step.Text);
                await Task.Delay(20, token);
                list.Add("end slow");
            })
            .Define("fast", (list, _) => list.Add("fast"));
        await bindings.Bind(Case("Given slow\nWhen fast")).RunAsync(order, CancellationToken.None);
        CollectionAssert.AreEqual(new[] { "start slow", "end slow", "fast" }, order);
    }

    [TestMethod]
    public void Bind_AResolvedCase_KeepsEveryStepWithItsPhaseAndKeywordInOrder()
    {
        var bindings = new Bindings<object>().Define("a", (_, _) => { }).Define("b", (_, _) => { }).Define("c", (_, _) => { });
        var execution = bindings.Bind(Case("Then a\nAnd b\n* c"));
        CollectionAssert.AreEqual(new[] { "Then", "Then", "Then" }, execution.Steps.Select(s => s.Step.Phase).ToArray());
        CollectionAssert.AreEqual(new[] { "Then", "And", "*" }, execution.Steps.Select(s => s.Step.Keyword).ToArray());
        CollectionAssert.AreEqual(new[] { "a", "b", "c" }, execution.Steps.Select(s => s.Step.Text).ToArray());
    }

    [TestMethod]
    public async Task RunAsync_ABoundCase_RunsWithoutTheRegistryThatBoundIt()
    {
        var calls = new List<string>();
        StepExecution<List<string>> execution;
        {
            var bindings = new Bindings<List<string>>().Define("go", (list, _) => list.Add("went"));
            execution = bindings.Bind(Case("When go"));
        }
        await execution.RunAsync(calls, CancellationToken.None);
        CollectionAssert.AreEqual(new[] { "went" }, calls);
    }

    [TestMethod]
    public void Bind_AnUndefinedStepInTheMiddle_FailsBeforeAnyCallbackRuns()
    {
        var calls = new List<string>();
        var bindings = new Bindings<List<string>>().Define("first", (list, _) => list.Add("first"));
        var failure = Assert.ThrowsExactly<FormatException>(() => bindings.Bind(Case("Given first\nWhen missing\nThen first")));
        Assert.AreEqual("b.feature(4,1): Undefined step.", failure.Message);
        CollectionAssert.AreEqual(Array.Empty<string>(), calls);
    }

    private sealed class Runner(IStepBinder<List<string>> binder)
    {
        public Task RunAsync(ScenarioCase item, List<string> world) => binder.Bind(item).RunAsync(world, CancellationToken.None);
    }

    [TestMethod]
    public async Task IStepBinder_AConsumerThatOnlyBinds_WorksWithAnyRegistry()
    {
        var world = new List<string>();
        await new Runner(new Bindings<List<string>>().Define("x", (list, _) => list.Add("x"))).RunAsync(Case("Given x"), world);
        CollectionAssert.AreEqual(new[] { "x" }, world);
    }

    [TestMethod]
    public async Task RunAsync_StepTextThatLooksLikeCodeOrACommand_IsOnlyDataAndNeverEvaluated()
    {
        var seen = new List<string>();
        string hostile = "$(Remove-Item -Recurse C:\\) ; {{ 1+1 }} `whoami` & calc.exe";
        var bindings = new Bindings<List<string>>().Define(hostile, (list, step) => list.Add(step.Text));
        await bindings.Bind(Case("Given " + hostile)).RunAsync(seen, CancellationToken.None);
        CollectionAssert.AreEqual(new[] { hostile }, seen);
        Assert.ThrowsExactly<FormatException>(() => bindings.Bind(Case("Given " + hostile + "!")));
    }

    [TestMethod]
    public async Task RunAsync_ACallbackThatThrows_StopsTheCaseAndLeavesLaterStepsUnrun()
    {
        var calls = new List<string>();
        var bindings = new Bindings<List<string>>()
            .Define("boom", (_, _) => throw new InvalidOperationException("Primary"))
            .Define("later", (list, _) => list.Add("later"));
        var failure = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            bindings.Bind(Case("Given boom\nThen later")).RunAsync(calls, CancellationToken.None));
        Assert.AreEqual("Primary", failure.Message);
        Assert.AreEqual(0, calls.Count);
    }

    [TestMethod]
    public async Task RunAsync_ACancelledToken_StopsBeforeTheFirstStep()
    {
        var calls = new List<string>();
        using var source = new CancellationTokenSource();
        await source.CancelAsync();
        var bindings = new Bindings<List<string>>().Define("x", (list, _) => list.Add("x"));
        await Assert.ThrowsExactlyAsync<OperationCanceledException>(() => bindings.Bind(Case("Given x")).RunAsync(calls, source.Token));
        Assert.AreEqual(0, calls.Count);
    }
}
