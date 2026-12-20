using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Core;
using TalosStep.Gherkin;
using TalosStep.Tests;

namespace TalosStep.Integration;

/// <summary>Runs the English acceptance scenario for fluent execution through the project's own Gherkin reader, the fluent API and the portable runner.</summary>
[TestClass]
public sealed class FluentExecutionScenarioTests
{
    private sealed class World
    {
        public InMemorySession Session { get; set; } = null!;
        public RunResult? Result { get; set; }
    }

    private static readonly TimeSpan _deadline = TimeSpan.FromSeconds(10);

    private static Bindings<World> Steps() => new Bindings<World>()
        // The Display query answers Retry twice and Complete on the third check. Any click query is answered at once.
        .Define("the validation result takes three checks to appear", (world, _) => world.Session = InMemorySession.Delayed(Operation.Display, 2))
        .Define("I run the scenario", (_, step) => step, async (world, _, token) =>
        {
            var suite = Talos.Configure().StepTimeout(_deadline).PollEvery(TimeSpan.FromMilliseconds(1)).WithSessions(new InMemorySessions(world.Session)).Build();
            world.Result = await suite.Scenario("XML-001", "Accept a valid XML document")
                .Given("I have a valid XML document", ui => ui.Fill("#XmlPath", "a.xml"))
                .When("I validate the file", ui => ui.Click("#Validate"))
                .Then("the document is accepted", ui => ui.ShouldDisplay("Accepted"))
                .RunAsync(token);
        })
        .Define("the validation action is sent exactly once", (world, _) => Assert.AreEqual(1, world.Session.Calls(Operation.Click)))
        .Define("the result is observed before the deadline", (world, _) =>
        {
            Assert.AreEqual(Outcome.Passed, world.Result!.Status);
            Assert.AreEqual(3, world.Session.Calls(Operation.Display));
            Assert.IsTrue(world.Result.Steps.All(s => s.DurationMs < _deadline.TotalMilliseconds));
        });

    private static ScenarioCase[] Cases() =>
        FeatureReader.Read(Path.Combine(AppContext.BaseDirectory, "Features", "FluentExecution.feature")).ToArray();

    [TestMethod]
    public void Read_TheFluentExecutionFeature_FindsTheDelayedResponseCaseWithItsStableId()
    {
        var item = Cases().Single();
        Assert.AreEqual("FLU-001", item.Id);
        Assert.AreEqual("A delayed response does not cause a second click", item.Title);
        Assert.AreEqual(4, item.Steps.Count());
        Assert.IsTrue(item.Tags.Contains("Fluent"));
    }

    [TestMethod]
    public async Task Run_ADelayedResponse_SendsTheClickOnceAndObservesTheResultBeforeTheDeadline()
    {
        var world = new World();
        await Steps().Resolve(Cases().Single())(world, CancellationToken.None);
        Assert.AreEqual(1, world.Session.Calls(Operation.Click));
        Assert.AreEqual(3, world.Session.Calls(Operation.Display));
    }

    [TestMethod]
    public async Task Run_AResponseThatNeverAppears_StillSendsTheClickOnceAndFailsAtTheDeadline()
    {
        var session = InMemorySession.Delayed(Operation.Display, int.MaxValue);
        // The limit is wide enough that a slow, instrumented host still asks at least four times before the deadline.
        var suite = Talos.Configure().StepTimeout(TimeSpan.FromMilliseconds(1000)).PollEvery(TimeSpan.FromMilliseconds(1)).WithSessions(new InMemorySessions(session)).Build();
        var result = await suite.Direct().Click("#Validate").ShouldDisplay("Accepted").TryRunAsync();
        Assert.AreEqual(Outcome.TimedOut, result.Status);
        Assert.AreEqual(1, session.Calls(Operation.Click));
        Assert.IsTrue(session.Calls(Operation.Display) > 3);
    }

    [TestMethod]
    public void Read_TheFeatureFile_IsEnglishAndDeclaresItsLanguageFirst()
    {
        string text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Features", "FluentExecution.feature"));
        Assert.IsTrue(text.StartsWith("# language: en", StringComparison.Ordinal));
        Assert.IsFalse(System.Text.RegularExpressions.Regex.IsMatch(text, @"\b(Dado|Quando|Então|Funcionalidade|Cenário)\b"));
    }
}
