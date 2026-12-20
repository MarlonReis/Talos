using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Gherkin;

namespace TalosStep.Tests;

[TestClass]
public sealed class BindingsTests
{
    private static ScenarioCase Case(string steps) =>
        FeatureReader.Parse("Feature: F\nScenario: S\n" + steps, "b.feature").Single();

    [TestMethod]
    public void AFailingConversionNamesTheStepAndKeepsTheCause()
    {
        var bindings = new Bindings<List<int>>().Define(@"I add (\w+)",
            (match, _) => int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture),
            (list, value, _) => { list.Add(value); return Task.CompletedTask; });
        var failure = Assert.ThrowsExactly<FormatException>(() => bindings.Resolve(Case("Given I add 1\nWhen I add many")));
        Assert.AreEqual("b.feature(4,1): Invalid step argument.", failure.Message);
        Assert.IsInstanceOfType<FormatException>(failure.InnerException);
    }

    [TestMethod]
    public void NothingRunsWhenAnyStepIsUndefined()
    {
        var calls = new List<string>();
        var bindings = new Bindings<List<string>>().Define("known", (list, _) => list.Add("known"));
        var failure = Assert.ThrowsExactly<FormatException>(() => bindings.Resolve(Case("Given known\nWhen unknown")));
        Assert.AreEqual("b.feature(4,1): Undefined step.", failure.Message);
        Assert.AreEqual(0, calls.Count);
    }

    [TestMethod]
    public void TwoMatchingDefinitionsAreReportedAsAmbiguousAtTheStep()
    {
        var bindings = new Bindings<object>().Define("a step", (_, _) => { })
            .Define(@"a \w+", (_, _) => 0, (_, _, _) => Task.CompletedTask);
        var failure = Assert.ThrowsExactly<FormatException>(() => bindings.Resolve(Case("Given a step")));
        Assert.AreEqual("b.feature(3,1): Ambiguous step.", failure.Message);
    }

    [TestMethod]
    public void SentencesAreMatchedLiterallyAndInFull()
    {
        var bindings = new Bindings<object>().Define("price is 5.00 (net)", (_, _) => { });
        bindings.Resolve(Case("Given price is 5.00 (net)"));
        Assert.ThrowsExactly<FormatException>(() => bindings.Resolve(Case("Given price is 5x00 (net)")));
        Assert.ThrowsExactly<FormatException>(() => bindings.Resolve(Case("Given price is 5.00 (net) today")));
        Assert.ThrowsExactly<FormatException>(() => bindings.Resolve(Case("Given the price is 5.00 (net)")));
    }

    [TestMethod]
    public async Task StepsRunInOrderAndReceiveTheirOwnArguments()
    {
        var order = new List<string>();
        var bindings = new Bindings<List<string>>()
            .Define("first", (list, step) => list.Add(step.Keyword + ":" + step.Text))
            .Define(@"second (\d)", (match, _) => match.Groups[1].Value,
                async (list, value, _) => { await Task.Yield(); list.Add("second=" + value); });
        await bindings.Resolve(Case("Given first\nWhen second 7\nThen first"))(order, CancellationToken.None);
        CollectionAssert.AreEqual(new[] { "Given:first", "second=7", "Then:first" }, order);
    }

    [TestMethod]
    public async Task ACancelledTokenStopsBeforeTheNextStep()
    {
        using var source = new CancellationTokenSource();
        var order = new List<string>();
        var bindings = new Bindings<List<string>>()
            .Define("one", (list, _) => { list.Add("one"); source.Cancel(); })
            .Define("two", (list, _) => list.Add("two"));
        var run = bindings.Resolve(Case("Given one\nWhen two"));
        await Assert.ThrowsExactlyAsync<OperationCanceledException>(() => run(order, source.Token));
        CollectionAssert.AreEqual(new[] { "one" }, order);
        await Assert.ThrowsExactlyAsync<OperationCanceledException>(() => run(order, new CancellationToken(true)));
        Assert.AreEqual(1, order.Count);
    }

    [TestMethod]
    public async Task EachCallToTheResolvedDelegateRunsTheConversionResultAgain()
    {
        int conversions = 0;
        var bindings = new Bindings<List<int>>().Define("count", (_, _) => ++conversions, (list, value, _) =>
        {
            list.Add(value);
            return Task.CompletedTask;
        });
        var run = bindings.Resolve(Case("Given count"));
        var values = new List<int>();
        await run(values, CancellationToken.None);
        await run(values, CancellationToken.None);
        Assert.AreEqual(1, conversions);
        CollectionAssert.AreEqual(new[] { 1, 1 }, values);
    }

    [TestMethod]
    public void ARunawayPatternIsStoppedByTheMatchTimeout()
    {
        var bindings = new Bindings<object>().Define("(a+)+$", (_, _) => 0, (_, _, _) => Task.CompletedTask);
        var hostile = Case("Given " + new string('a', 60) + "!");
        Assert.ThrowsExactly<RegexMatchTimeoutException>(() => bindings.Resolve(hostile));
    }
}
