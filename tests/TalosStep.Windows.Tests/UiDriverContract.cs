using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Core;

namespace TalosStep.Integration;

/// <summary>
/// One set of tests for every adapter. The real adapter drives a WPF window and a WinForms window, and a hand-written double stands in for the
/// desktop. All three must answer the same way, so a test of the framework that uses the double can be trusted to behave like the real thing.
/// Every control, name and value is synthetic.
/// </summary>
public abstract class UiDriverContract
{
    public TestContext TestContext { get; set; } = null!;

    protected static readonly Scope Address = new("Address", false);
    protected static readonly Scope Contact = new("Contact", false);
    protected static readonly Scope Confirmation = new("Confirmation", true);
    protected static readonly Scope Notice = new("Notice", true);

    /// <summary>The application under test and the way to talk to it. Disposing it closes the application.</summary>
    public sealed class ContractApp(IUiDriver driver, CancellationToken token, Action cleanup) : IDisposable
    {
        public ValueTask<Probe> Try(Operation operation, string selector, string? argument = null, params Scope[] scopes) =>
            driver.TryAsync(new Command(operation, selector, argument, scopes, new StepOrigin("When", "step")), token);

        /// <summary>Repeats a check the way the polling engine would, until it completes or ten seconds pass.</summary>
        public async Task Eventually(Operation operation, string selector, string? argument = null, params Scope[] scopes)
        {
            var until = DateTime.UtcNow.AddSeconds(10);
            while (await Try(operation, selector, argument, scopes) != Probe.Complete)
            {
                if (DateTime.UtcNow > until) Assert.Fail("Never completed: " + operation + " " + selector);
                await Task.Delay(50, token);
            }
        }

        public Task Sees(string text, params Scope[] scopes) => Eventually(Operation.Display, text, null, scopes);
        public void Dispose() => cleanup();
    }

    protected abstract Task<ContractApp> StartAsync(CancellationToken token);

    /// <summary>Another window takes the foreground. The default does nothing, for adapters that have no desktop.</summary>
    protected virtual Task<IDisposable> TakeFocusAsync(CancellationToken token) => Task.FromResult<IDisposable>(new Nothing());

    private sealed class Nothing : IDisposable { public void Dispose() { } }

    // ---- Writing and reading ----

    [TestMethod]
    public async Task Fill_AnEditableField_WritesTheValueAndItReadsBack()
    {
        using var app = await StartAsync(TestContext.CancellationToken);
        Assert.AreEqual(Probe.Complete, await app.Try(Operation.Value, "#Name", "initial"));
        Assert.AreEqual(Probe.Retry, await app.Try(Operation.Value, "#Name", "changed"));
        Assert.AreEqual(Probe.Complete, await app.Try(Operation.Fill, "#Name", "changed"));
        await app.Eventually(Operation.Value, "#Name", "changed");
    }

    [TestMethod]
    public async Task Fill_AReadOnlyField_IsNeverWrittenAndKeepsWaiting()
    {
        using var app = await StartAsync(TestContext.CancellationToken);
        Assert.AreEqual(Probe.Retry, await app.Try(Operation.Fill, "#Locked", "overwritten"));
        Assert.AreEqual(Probe.Complete, await app.Try(Operation.Value, "#Locked", "fixed"));
    }

    [TestMethod]
    public async Task Click_ADisabledControl_SendsNothingAndKeepsWaiting()
    {
        using var app = await StartAsync(TestContext.CancellationToken);
        Assert.AreEqual(Probe.Retry, await app.Try(Operation.Click, "#Disabled"));
        Assert.AreEqual(Probe.Retry, await app.Try(Operation.Enabled, "#Disabled"));
        Assert.AreEqual(Probe.Complete, await app.Try(Operation.Display, "#Disabled"));
    }

    [TestMethod]
    public async Task Display_AnAbsentControlOrAnAbsentScope_KeepsWaitingAndAbsenceCanBeChecked()
    {
        using var app = await StartAsync(TestContext.CancellationToken);
        Assert.AreEqual(Probe.Retry, await app.Try(Operation.Display, "#Absent"));
        Assert.AreEqual(Probe.Retry, await app.Try(Operation.Display, "Save", null, new Scope("Nowhere", false)));
        Assert.AreEqual(Probe.Retry, await app.Try(Operation.Display, "Yes", null, Confirmation));
        Assert.AreEqual(Probe.Complete, await app.Try(Operation.Missing, "#Absent"));
        Assert.AreEqual(Probe.Retry, await app.Try(Operation.Missing, "#Name"));
        // Absence inside a scope that does not exist cannot be confirmed, so it keeps waiting too.
        Assert.AreEqual(Probe.Retry, await app.Try(Operation.Missing, "Save", null, new Scope("Nowhere", false)));
    }

    [TestMethod]
    public async Task Select_AControlThatHasNoSuchItem_KeepsWaitingInsteadOfFailing()
    {
        using var app = await StartAsync(TestContext.CancellationToken);
        Assert.AreEqual(Probe.Retry, await app.Try(Operation.Select, "#Plain", "plain text"));
    }

    [TestMethod]
    public async Task Select_AnItemByItsVisibleText_ChoosesItOnce()
    {
        using var app = await StartAsync(TestContext.CancellationToken);
        Assert.AreEqual(Probe.Complete, await app.Try(Operation.Select, "#Countries", "Chile"));
        await app.Sees("Selected Chile");
        Assert.AreEqual(Probe.Retry, await app.Try(Operation.Select, "#Countries", "Atlantis"));
    }

    [TestMethod]
    public async Task SetChecked_ToTheStateTheBoxAlreadyHas_SendsNothingSoItNeverTogglesTwice()
    {
        using var app = await StartAsync(TestContext.CancellationToken);
        Assert.AreEqual(Probe.Complete, await app.Try(Operation.SetChecked, "#Agree", "False"));
        await app.Sees("Idle");
        Assert.AreEqual(Probe.Complete, await app.Try(Operation.SetChecked, "#Agree", "True"));
        await app.Sees("Agree on");
        Assert.AreEqual(Probe.Complete, await app.Try(Operation.SetChecked, "#Agree", "True"));
        await app.Sees("Agree on");
        Assert.AreEqual(Probe.Complete, await app.Try(Operation.SetChecked, "#Agree", "False"));
        await app.Sees("Agree off");
    }

    [TestMethod]
    public async Task SetChecked_AThreeStateBox_IsRefusedInsteadOfGuessing()
    {
        using var app = await StartAsync(TestContext.CancellationToken);
        var failure = await Assert.ThrowsExactlyAsync<NotSupportedException>(async () => await app.Try(Operation.SetChecked, "#Maybe", "True"));
        Assert.AreEqual("Three-state toggle.", failure.Message);
    }

    [TestMethod]
    public async Task Scroll_AScrollableControl_AcceptsAPercentage()
    {
        using var app = await StartAsync(TestContext.CancellationToken);
        Assert.AreEqual(Probe.Complete, await app.Try(Operation.Scroll, "#Scroller", "50"));
        Assert.AreEqual(Probe.Complete, await app.Try(Operation.Scroll, "#Scroller", "0"));
    }

    [TestMethod]
    [DataRow(Operation.Click, "#Plain", null)]
    [DataRow(Operation.Fill, "#Plain", "x")]
    [DataRow(Operation.Value, "#Plain", "x")]
    [DataRow(Operation.SetChecked, "#Plain", "True")]
    [DataRow(Operation.Scroll, "#Plain", "10")]
    [DataRow(Operation.Select, "#Menu", "File")]
    public async Task AnAction_TheControlCannotPerform_IsAnErrorAndNotARetry(Operation operation, string selector, string? argument)
    {
        using var app = await StartAsync(TestContext.CancellationToken);
        var failure = await Assert.ThrowsExactlyAsync<NotSupportedException>(async () => await app.Try(operation, selector, argument));
        Assert.AreEqual("The control does not support the requested action.", failure.Message);
    }

    [TestMethod]
    [DataRow(Operation.Screenshot)]
    [DataRow(Operation.Fixture)]
    public async Task AnOperation_ThatIsNotInput_IsRejected(Operation operation)
    {
        using var app = await StartAsync(TestContext.CancellationToken);
        var failure = await Assert.ThrowsExactlyAsync<NotSupportedException>(async () => await app.Try(operation, "#Name"));
        Assert.AreEqual("Unknown input operation.", failure.Message);
    }

    // ---- Scopes, dialogs and ambiguity ----

    [TestMethod]
    public async Task Click_TwoButtonsWithTheSameName_FailsWithAStableCodeAndSendsNothing()
    {
        using var app = await StartAsync(TestContext.CancellationToken);
        var failure = await Assert.ThrowsExactlyAsync<InvalidOperationException>(async () => await app.Try(Operation.Click, "Save"));
        Assert.AreEqual("AmbiguousElement: provide a unique ID or scope.", failure.Message);
        Assert.AreEqual("AmbiguousElement", failure.Data["Code"]);
        Assert.AreEqual(2, failure.Data["Matches"]);
        Assert.AreEqual(Probe.Retry, await app.Try(Operation.Display, "Yes", null, Confirmation), "No dialog may have opened.");
        Assert.AreEqual(Probe.Complete, await app.Try(Operation.Display, "Address saves: 0"));
        Assert.AreEqual(Probe.Complete, await app.Try(Operation.Display, "Contact saves: 0"));
    }

    [TestMethod]
    public async Task Click_ASaveButtonInAPanel_SavesThatPanelExactlyOnceAndLeavesTheOtherAlone()
    {
        using var app = await StartAsync(TestContext.CancellationToken);
        Assert.AreEqual(Probe.Complete, await app.Try(Operation.Click, "Save", null, Address));
        await app.Eventually(Operation.Click, "Yes", null, Confirmation);
        await app.Sees("Address saves: 1");
        await app.Sees("Contact saves: 0");
        await app.Sees("Address saved");
        // The dialog is gone and the main window is usable again, so the scope was restored.
        Assert.AreEqual(Probe.Retry, await app.Try(Operation.Display, "Yes", null, Confirmation));
        Assert.AreEqual(Probe.Complete, await app.Try(Operation.Fill, "#Name", "after the dialog"));
        await app.Eventually(Operation.Value, "#Name", "after the dialog");
    }

    [TestMethod]
    public async Task Click_TheSameCommandRepeatedAfterTheDialogOpened_AsksForTheConfirmationOnlyThroughItsScope()
    {
        using var app = await StartAsync(TestContext.CancellationToken);
        await app.Try(Operation.Click, "Save", null, Contact);
        await app.Eventually(Operation.Click, "Yes", null, Confirmation);
        await app.Sees("Contact saves: 1");
        await app.Sees("Address saves: 0");
    }

    // ---- Names that are data of the tested application ----

    [TestMethod]
    public async Task Display_ANameWithAnAccent_MatchesOnlyTheExactText()
    {
        using var app = await StartAsync(TestContext.CancellationToken);
        Assert.AreEqual(Probe.Complete, await app.Try(Operation.Display, "Validação"));
        Assert.AreEqual(Probe.Retry, await app.Try(Operation.Display, "Validacao"), "The accent must not be dropped.");
        Assert.AreEqual(Probe.Retry, await app.Try(Operation.Display, "validação"), "The letter case must be kept.");
        Assert.AreEqual(Probe.Retry, await app.Try(Operation.Display, "Validação "), "A trailing space is part of the text.");
        Assert.AreEqual(Probe.Retry, await app.Try(Operation.Display, "Valida\u0063\u0327\u0061\u0303o"), "A decomposed form is a different text.");
        Assert.AreEqual(Probe.Complete, await app.Try(Operation.Click, "#Localized"));
    }

    // ---- What happens around the window ----

    [TestMethod]
    public async Task Fill_WhileAnotherWindowHasTheFocus_StillReachesTheRightControl()
    {
        using var app = await StartAsync(TestContext.CancellationToken);
        using var other = await TakeFocusAsync(TestContext.CancellationToken);
        Assert.AreEqual(Probe.Complete, await app.Try(Operation.Fill, "#Name", "typed in the background"));
        await app.Eventually(Operation.Value, "#Name", "typed in the background");
        Assert.AreEqual(Probe.Complete, await app.Try(Operation.SetChecked, "#Agree", "True"));
        await app.Sees("Agree on");
    }

    [TestMethod]
    public async Task Click_WhileAnUnexpectedModalIsOpen_ReachesNothingBehindItAndTheModalStaysUsable()
    {
        using var app = await StartAsync(TestContext.CancellationToken);
        Assert.AreEqual(Probe.Complete, await app.Try(Operation.Click, "#Notice"));
        await app.Sees("Dismiss", Notice);
        // The main window is blocked by the modal. Nothing is sent to it and the step keeps waiting.
        Assert.AreEqual(Probe.Retry, await app.Try(Operation.Fill, "#Name", "blocked"));
        Assert.AreEqual(Probe.Retry, await app.Try(Operation.SetChecked, "#Agree", "True"));
        Assert.AreEqual(Probe.Retry, await app.Try(Operation.Click, "Save", null, Address));
        Assert.AreEqual(Probe.Complete, await app.Try(Operation.Display, "#Name"), "Looking is still allowed.");
        Assert.AreEqual(Probe.Complete, await app.Try(Operation.Click, "Dismiss", null, Notice));
        await app.Eventually(Operation.Fill, "#Name", "after the modal", Array.Empty<Scope>());
        await app.Eventually(Operation.Value, "#Name", "after the modal");
        await app.Sees("Idle");
    }
}

/// <summary>The real adapter against the WPF window of the example application.</summary>
[TestClass]
[TestCategory("Desktop")]
public sealed class WpfDriverContractTests : UiDriverContract
{
    // In WPF the rows of the scroll area are plain text and not items. A row is never chosen, and the step keeps waiting.
    [TestMethod]
    public async Task Select_ARowThatIsOnlyText_KeepsWaitingBecauseItIsNotAnItem()
    {
        using var app = await StartAsync(TestContext.CancellationToken);
        Assert.AreEqual(Probe.Retry, await app.Try(Operation.Select, "#Scroller", "Row 3"));
    }

    protected override Task<ContractApp> StartAsync(CancellationToken token) => RealApp.StartAsync(Fixture.Demo, "--controls", token);
    protected override Task<IDisposable> TakeFocusAsync(CancellationToken token) => RealApp.TakeFocusAsync(token);
}

/// <summary>The real adapter against the WinForms window of the helper application.</summary>
[TestClass]
[TestCategory("Desktop")]
public sealed class WinFormsDriverContractTests : UiDriverContract
{
    // The click ends the process while Windows is still delivering it. Once input has left the framework the result is unknown, and it is not sent again.
    [TestMethod]
    public async Task Click_AControlThatEndsTheApplicationDuringTheClick_IsReportedAsUnknownAndNeverRepeated()
    {
        using var app = await StartAsync(TestContext.CancellationToken);
        Assert.AreEqual(Probe.DispatchUnknown, await app.Try(Operation.Click, "#Quit"));
    }

    protected override Task<ContractApp> StartAsync(CancellationToken token) => RealApp.StartAsync(Fixture.Helper, "controls", token);
    protected override Task<IDisposable> TakeFocusAsync(CancellationToken token) => RealApp.TakeFocusAsync(token);
}

/// <summary>The hand-written double against the same tests. If it ever disagrees with the real adapter, this class fails first.</summary>
[TestClass]
public sealed class FakeDriverContractTests : UiDriverContract
{
    protected override Task<ContractApp> StartAsync(CancellationToken token) =>
        Task.FromResult(new ContractApp(new FakeUiDriver(), token, () => { }));
}

internal static class RealApp
{
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);

    public static async Task<UiDriverContract.ContractApp> StartAsync(string executable, string argument, CancellationToken token)
    {
        var process = Process.Start(new ProcessStartInfo(executable, argument) { UseShellExecute = false })!;
        var settings = new Settings
        {
            Application = executable, MainWindow = "Controls", ReadyControl = "#State",
            EvidenceDirectory = Fixture.Evidence, OpenTimeoutMs = 20000, PollMs = 50
        };
        var driver = new WindowDriver(settings, process.Id);
        void Cleanup()
        {
            driver.Dispose();
            try { if (!process.HasExited) process.Kill(true); } catch (InvalidOperationException) { }
            process.Dispose();
        }
        try
        {
            await driver.OpenAsync(TimeProvider.System, token);
            return new UiDriverContract.ContractApp(driver, token, Cleanup);
        }
        catch
        {
            Cleanup();
            throw;
        }
    }

    /// <summary>Starts a second window of the helper and brings it to the front, so the window under test is in the background.</summary>
    public static Task<IDisposable> TakeFocusAsync(CancellationToken token)
    {
        var info = new ProcessStartInfo(Fixture.Helper) { UseShellExecute = false };
        info.ArgumentList.Add("window");
        info.ArgumentList.Add("Other window " + Guid.NewGuid().ToString("N"));
        var other = Process.Start(info)!;
        Fixture.WaitForMainWindow(other, TimeSpan.FromSeconds(15));
        SetForegroundWindow(other.MainWindowHandle);
        return Task.FromResult<IDisposable>(new Foreign(other));
    }

    private sealed class Foreign(Process process) : IDisposable
    {
        public void Dispose()
        {
            try { if (!process.HasExited) process.Kill(true); } catch (InvalidOperationException) { }
            process.Dispose();
        }
    }
}

/// <summary>
/// A tiny application written by hand. It has the controls of the proof windows and answers the way the real adapter does: it waits (Retry) when a
/// control or a scope is missing, disabled, read-only or blocked by a modal, it fails on ambiguity and on an action the control cannot take, and it
/// never acts twice on one command.
/// </summary>
internal sealed class FakeUiDriver : IUiDriver
{
    private sealed record Node(string? Id, string Name, string Container, string Kind, bool Enabled = true);

    private string _name = "initial";
    private string _state = "Idle";
    private bool _agree;
    private readonly Dictionary<string, int> _saves = new() { ["Address"] = 0, ["Contact"] = 0 };
    private string? _confirming;
    private bool _notice;
    private static readonly string[] _items = ["Brazil", "Chile", "Peru"];

    private Node[] Nodes() =>
    [
        new("State", _state, "main", "Text"), new("Name", "Name", "main", "Edit"), new("Locked", "Locked", "main", "Edit"),
        new("Countries", "Countries", "main", "List"), new("Agree", "Agree", "main", "Check"), new("Maybe", "Maybe", "main", "Check"),
        new("Disabled", "Disabled", "main", "Button", false), new("Scroller", "Scroller", "main", "List"), new("Plain", "Plain", "main", "Text"),
        new("Localized", "Validação", "main", "Button"), new("Menu", "Menu", "main", "Menu"), new("Notice", "Open notice", "main", "Button"),
        new("Address", "Address", "main", "Group"), new("Contact", "Contact", "main", "Group"),
        new(null, "Save", "Address", "Button"), new(null, "Address saves: " + _saves["Address"], "Address", "Text"),
        new(null, "Save", "Contact", "Button"), new(null, "Contact saves: " + _saves["Contact"], "Contact", "Text"),
        new(null, "Yes", "Confirmation", "Button"), new(null, "Dismiss", "Notice", "Button")
    ];

    private static bool Matches(Node node, string selector) =>
        selector.StartsWith('#') ? node.Id == selector[1..] : node.Name == selector;

    public ValueTask<Probe> TryAsync(Command command, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return ValueTask.FromResult(Dispatch(command));
    }

    private Probe Dispatch(Command command)
    {
        string container = "main";
        foreach (var scope in command.Scopes)
        {
            if (scope.Dialog)
            {
                bool open = (scope.Selector == "Confirmation" && _confirming != null) || (scope.Selector == "Notice" && _notice);
                if (!open) return Probe.Retry;
                container = scope.Selector;
            }
            else
            {
                if (container != "main" || !Nodes().Any(n => n.Kind == "Group" && Matches(n, scope.Selector))) return Probe.Retry;
                container = scope.Selector;
            }
        }
        var inside = Nodes().Where(n => n.Container == container || (container == "main" && n.Container is "Address" or "Contact")).Where(n => Matches(n, command.Selector)).ToArray();
        if (inside.Length > 1)
        {
            var ambiguity = new InvalidOperationException("AmbiguousElement: provide a unique ID or scope.");
            ambiguity.Data["Code"] = "AmbiguousElement";
            ambiguity.Data["Matches"] = inside.Length;
            throw ambiguity;
        }
        if (command.Operation == Operation.Missing) return inside.Length == 0 ? Probe.Complete : Probe.Retry;
        if (inside.Length == 0) return Probe.Retry;
        var node = inside[0];
        if (command.Operation == Operation.Display) return Probe.Complete;
        if (!node.Enabled) return Probe.Retry;
        if (command.Operation == Operation.Enabled) return Probe.Complete;
        return Input(command, node, container);
    }

    private static NotSupportedException Unsupported() => new("The control does not support the requested action.");

    // An open modal blocks every window except itself.
    private bool Blocked(string container) => _notice && container != "Notice";

    private Probe Input(Command command, Node node, string container)
    {
        switch (command.Operation)
        {
            case Operation.Value:
                return node.Kind == "Edit" ? (Current(node) == command.Argument ? Probe.Complete : Probe.Retry) : throw Unsupported();
            case Operation.Click:
                if (node.Kind != "Button") throw Unsupported();
                if (Blocked(container)) return Probe.Retry;
                Press(node, container);
                return Probe.Complete;
            case Operation.Fill:
                if (node.Kind != "Edit") throw Unsupported();
                if (Blocked(container)) return Probe.Retry;
                if (node.Id == "Locked") return Probe.Retry;
                _name = command.Argument!;
                return Probe.Complete;
            case Operation.Select:
                if (node.Kind == "Menu" && command.Argument == "File") throw Unsupported();
                // A control without that item has nothing to select yet. Only a real item that cannot be selected is an error.
                if (node.Kind != "List") return Probe.Retry;
                if (Blocked(container)) return Probe.Retry;
                if (!_items.Contains(command.Argument)) return Probe.Retry;
                _state = "Selected " + command.Argument;
                return Probe.Complete;
            case Operation.SetChecked:
                if (node.Kind != "Check") throw Unsupported();
                if (node.Id == "Maybe") throw new NotSupportedException("Three-state toggle.");
                if (Blocked(container)) return Probe.Retry;
                if (_agree == bool.Parse(command.Argument!)) return Probe.Complete;
                _agree = !_agree;
                _state = _agree ? "Agree on" : "Agree off";
                return Probe.Complete;
            case Operation.Scroll:
                if (node.Kind != "List") throw Unsupported();
                return Probe.Complete;
            default:
                throw new NotSupportedException("Unknown input operation.");
        }
    }

    private string Current(Node node) => node.Id == "Name" ? _name : "fixed";

    private void Press(Node node, string container)
    {
        if (node.Id == "Notice") _notice = true;
        else if (container == "Notice") _notice = false;
        else if (container == "Confirmation")
        {
            _saves[_confirming!]++;
            _state = _confirming + " saved";
            _confirming = null;
        }
        else if (node.Name == "Save") _confirming = container;
    }
}
