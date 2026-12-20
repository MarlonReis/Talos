using System.Collections.Immutable;
using System.Diagnostics;
using System.Windows.Automation;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Core;
using TalosStep.Tests;

namespace TalosStep.Integration;

/// <summary>The rules of finding and acting on a control, tested without a desktop. Windows is only needed to prove that the rules agree with it.</summary>
[TestClass]
public sealed class AutomationRulesTests
{
    // ---- Locators ----

    [TestMethod]
    public void For_ASelectorWithAHash_IsAnAutomationIdWithoutTheHash()
    {
        var locator = Locator.For("#XmlPath");
        Assert.AreEqual((LocatorKind.AutomationId, "XmlPath"), (locator.Kind, locator.Value));
        Assert.AreEqual(0, locator.Types.Length);
        Assert.AreEqual(0, locator.Ancestors.Length);
    }

    [TestMethod]
    public void For_AnyOtherSelector_IsAnAccessibleNameKeptExactlyAsWritten()
    {
        foreach (string name in new[] { "Validate", "Validação", " spaced ", "UPPER", "with # inside", "" })
        {
            var locator = Locator.For(name);
            Assert.AreEqual((LocatorKind.Name, name), (locator.Kind, locator.Value));
        }
    }

    [TestMethod]
    public void From_ACommand_CarriesItsSelectorAndItsScopesInOrder()
    {
        var scopes = new Scope[] { new("Address", false), new("Confirmation", true) };
        var command = new Command(Operation.Click, "Save", null, scopes, new StepOrigin("When", "save"));
        var locator = Locator.From(command);
        Assert.AreEqual((LocatorKind.Name, "Save"), (locator.Kind, locator.Value));
        CollectionAssert.AreEqual(scopes, locator.Ancestors.ToArray());
        Assert.AreEqual(0, Locator.From(command with { Scopes = [] }).Ancestors.Length);
    }

    [TestMethod]
    public void With_AnotherValue_LeavesTheOriginalLocatorUnchanged()
    {
        var original = Locator.For("#One", ControlActions.SelectableItems, [new Scope("Panel", false)]);
        var changed = original with { Value = "Two", Types = [], Ancestors = [] };
        Assert.AreEqual("One", original.Value);
        Assert.AreEqual(ControlActions.SelectableItems.Length, original.Types.Length);
        Assert.AreEqual(1, original.Ancestors.Length);
        Assert.AreEqual("Two", changed.Value);
        Assert.AreEqual(0, changed.Ancestors.Length);
    }

    [TestMethod]
    public void Accepts_TheSameTextOnly_ComparingEveryCharacterAndTheLetterCase()
    {
        var byName = Locator.For("Validação");
        Assert.IsTrue(byName.Accepts("Validação", "ignored"));
        Assert.IsFalse(byName.Accepts("Validacao", "Validação"), "An accent cannot be dropped.");
        Assert.IsFalse(byName.Accepts("validação", ""), "The letter case counts.");
        Assert.IsFalse(byName.Accepts("Validação ", ""), "A trailing space counts.");
        Assert.IsFalse(byName.Accepts("Valida\u0063\u0327\u0061\u0303o", ""), "Two spellings of the same letters are two texts.");
        Assert.IsFalse(byName.Accepts("", "Validação"), "The id is not the name.");
        var byId = Locator.For("#Save");
        Assert.IsTrue(byId.Accepts("anything", "Save"));
        Assert.IsFalse(byId.Accepts("Save", "save"));
        Assert.IsFalse(byId.Accepts("Save", "Other"), "The name is not the id.");
    }

    [TestMethod]
    public void ToCondition_ByNameAndById_ReadsTheMatchingProperty()
    {
        var byName = Expect.Succeeds(() => (PropertyCondition)Locator.For("Save").ToCondition());
        Assert.AreEqual((AutomationElement.NameProperty, "Save"), (byName.Property, byName.Value));
        var byId = Expect.Succeeds(() => (PropertyCondition)Locator.For("#Save").ToCondition());
        Assert.AreEqual((AutomationElement.AutomationIdProperty, "Save"), (byId.Property, byId.Value));
    }

    [TestMethod]
    public void ToCondition_WithOneType_RequiresThatTypeAsWell()
    {
        var condition = Expect.Succeeds(() => (AndCondition)Locator.For("Brazil", [ControlType.ListItem]).ToCondition());
        var parts = Expect.Succeeds(() => condition.GetConditions().Cast<PropertyCondition>().ToArray());
        Assert.AreEqual(2, parts.Length);
        Assert.AreEqual(AutomationElement.NameProperty, parts[0].Property);
        // A control type condition stores the numeric id of the type.
        Assert.AreEqual((AutomationElement.ControlTypeProperty, ControlType.ListItem.Id), (parts[1].Property, (int)parts[1].Value));
    }

    [TestMethod]
    public void ToCondition_WithSeveralTypes_AcceptsAnyOfThemButStillRequiresTheName()
    {
        var condition = Expect.Succeeds(() => (AndCondition)Locator.For("Brazil", ControlActions.SelectableItems).ToCondition());
        var parts = condition.GetConditions();
        Assert.AreEqual(2, parts.Length);
        var types = Expect.Succeeds(() => ((OrCondition)parts[1]).GetConditions().Cast<PropertyCondition>().Select(c => (int)c.Value).ToArray());
        CollectionAssert.AreEquivalent(ControlActions.SelectableItems.Select(t => t.Id).ToArray(), types);
    }

    [TestMethod]
    public void SelectableItems_AreItemsThatAreMeantToBeChosenAndNeverPlainText()
    {
        CollectionAssert.IsSubsetOf(new[] { ControlType.ListItem, ControlType.TreeItem, ControlType.TabItem }, ControlActions.SelectableItems.ToArray());
        Assert.IsFalse(ControlActions.SelectableItems.Contains(ControlType.Text));
        Assert.IsFalse(ControlActions.SelectableItems.Contains(ControlType.Button));
    }

    // ---- Actions ----

    [TestMethod]
    [DataRow(Operation.Value)]
    [DataRow(Operation.Click)]
    [DataRow(Operation.Fill)]
    [DataRow(Operation.Select)]
    [DataRow(Operation.SetChecked)]
    [DataRow(Operation.Scroll)]
    public void For_AnInputOperation_HasOneActionOfItsOwn(Operation operation)
    {
        Assert.IsNotNull(ControlActions.For(operation));
    }

    [TestMethod]
    [DataRow(Operation.Display)]
    [DataRow(Operation.Missing)]
    [DataRow(Operation.Enabled)]
    [DataRow(Operation.Screenshot)]
    [DataRow(Operation.Fixture)]
    public void For_AnOperationThatIsNotInput_HasNoAction(Operation operation)
    {
        Assert.IsNull(ControlActions.For(operation));
    }

    [TestMethod]
    public void For_EveryInputOperation_IsADifferentAction()
    {
        var operations = new[] { Operation.Value, Operation.Click, Operation.Fill, Operation.Select, Operation.SetChecked, Operation.Scroll };
        Assert.AreEqual(operations.Length, operations.Select(ControlActions.For).Distinct().Count());
    }

    [TestMethod]
    public void Prepared_AFinishedStepHasNothingToSendAndAnInputStepHasNoOutcomeYet()
    {
        var finished = Prepared.Finished(Probe.Retry);
        Assert.AreEqual(Probe.Retry, finished.Immediate);
        Assert.IsNull(finished.Send);
        int sent = 0;
        var input = Prepared.Input(() => sent++);
        Assert.IsNull(input.Immediate);
        Assert.AreEqual(0, sent, "Preparing must not send.");
        input.Send!();
        Assert.AreEqual(1, sent);
    }

    // ---- The deadline and the provider ----

    [TestMethod]
    public async Task InvokeAsync_AProviderThatNeverReturns_ReleasesTheCallerAtItsDeadlineAndNeverAtTheProvidersPace()
    {
        using var release = new ManualResetEventSlim();
        var worker = new MtaWorker(TimeSpan.FromMilliseconds(200));
        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
            var watch = Stopwatch.StartNew();
            await Assert.ThrowsAsync<OperationCanceledException>(async () => await worker.InvokeAsync(() => { release.Wait(); return 1; }, deadline.Token));
            Assert.IsTrue(watch.Elapsed < TimeSpan.FromSeconds(5), "The caller waited for the provider: " + watch.Elapsed);
            // The next call waits behind the stuck one. It is released by its own deadline too.
            using var second = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
            await Assert.ThrowsAsync<OperationCanceledException>(async () => await worker.InvokeAsync(() => 2, second.Token));
        }
        finally
        {
            release.Set();
            try { worker.Dispose(); }
            catch (InfrastructureException) { WorkerHealth.Shared.Reset(); }
        }
    }
}
