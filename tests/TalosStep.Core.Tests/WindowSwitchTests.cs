using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Core;

namespace TalosStep.Tests;

/// <summary>Checks the command that continues a plan in another window.</summary>
[TestClass]
public sealed class WindowSwitchTests
{
    private sealed class Recorder : IPlanExecutor
    {
        public List<Command> Commands { get; } = [];

        public Task<RunResult> ExecuteAsync(AttemptId id, IReadOnlyList<Command> commands, CancellationToken token)
        {
            Commands.AddRange(commands);
            return Task.FromResult(new RunResult(id, Outcome.Passed, [], null, null, []));
        }
    }

    [TestMethod]
    public async Task SwitchToWindow_AddsOneCommandWithTheNameOfTheWindow()
    {
        var recorder = new Recorder();
        await Talos.Configure().WithExecutor(recorder).Build().Direct("S-1").Click("#Enter").SwitchToWindow("#MainForm").ShouldDisplay("Welcome").RunAsync();
        CollectionAssert.AreEqual(new[] { Operation.Click, Operation.Window, Operation.Display }, recorder.Commands.Select(c => c.Operation).ToArray());
        Assert.AreEqual("#MainForm", recorder.Commands[1].Selector);
        Assert.IsNull(recorder.Commands[1].Argument);
    }

    [TestMethod]
    public void SwitchToWindow_InsideAPanelOrADialog_IsRefused()
    {
        var plan = Talos.Configure().WithExecutor(new Recorder()).Build().Direct("S-2");
        Assert.ThrowsExactly<InvalidOperationException>(() => plan.Within("Address", panel => panel.SwitchToWindow("Main")));
        Assert.ThrowsExactly<InvalidOperationException>(() => plan.InDialog("Notice", dialog => dialog.SwitchToWindow("Main")));
        Assert.ThrowsExactly<ArgumentException>(() => plan.SwitchToWindow(" "));
    }
}
