using System.Diagnostics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Core;
using TalosStep.Gherkin;

namespace TalosStep.Integration;

public sealed partial class ScopedControlsFeatureTests
{
    protected override Task RunCaseAsync(string file,string id)=>RunScopedAsync(Load(file,id));

    private sealed class Registration
    {
        public Process? Process { get; set; }
    }

    // The window is started once and attached to by every step. Each step is a plan of its own, and none of them closes the window.
    private static IDirect Attach() => Talos.Application(Fixture.Demo).AttachToWindow("Registration");

    private async Task RunScopedAsync(ScenarioCase item)
    {
        var steps = new Bindings<Registration>()
            .Define("the address and contact panels both have a save action", (_, step) => step, async (c, _, ct) =>
            {
                c.Process = Process.Start(new ProcessStartInfo(Fixture.Demo, "--registration") { UseShellExecute = false })!;
                Fixture.WaitForMainWindow(c.Process, TimeSpan.FromSeconds(15));
                // Both panels have a Save button, so an unscoped click is refused and nothing is clicked. That proves there are two.
                var refused = await Attach().Click("Save").TryRunAsync(ct);
                Assert.AreEqual("InvalidOperationException", refused.Steps.Single().State);
                Assert.AreEqual("AmbiguousElement", refused.Error?.Data["Code"]);
                Assert.AreEqual(2, refused.Error?.Data["Matches"]);
            })
            .Define("I save the address", (_, step) => step, async (_, _, ct) =>
            {
                var result = await Attach().Within("Address", panel => panel.Click("Save"))
                    .InDialog("Confirmation", dialog => dialog.Click("Yes")).RunAsync(ct);
                Assert.AreEqual(2, result.Steps.Count(s => s.Operation == Operation.Click));
            })
            .Define("the address is saved exactly once", (_, step) => step, async (_, _, ct) =>
            {
                await Attach().ShouldDisplay("Address saves: 1").ShouldDisplay("Address saved").RunAsync(ct);
                await Attach().ShouldNotDisplay("Address saves: 2").RunAsync(ct);
            })
            .Define("the contact details remain unchanged", (_, step) => step, async (_, _, ct) =>
            {
                await Attach().ShouldDisplay("Contact saves: 0").ShouldNotDisplay("Contact saved").RunAsync(ct);
            });
        var execute = steps.Resolve(item);
        var world = new Registration();
        try { await execute(world, TestContext.CancellationToken); }
        finally
        {
            if (world.Process is { } process)
            {
                if (!process.HasExited) { process.CloseMainWindow(); if (!process.WaitForExit(3000)) process.Kill(true); }
                process.Dispose();
            }
        }
    }
}
