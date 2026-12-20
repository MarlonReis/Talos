using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Core;

namespace TalosStep.Tests;

[TestClass]
public sealed class DesktopBackendTests
{
    private sealed class FakeBackend : IDesktopBackend
    {
        public IPlanExecutor Create(DesktopRequest request) => throw new NotSupportedException();
    }

    [TestMethod]
    public void Resolve_OnASystemOtherThanWindows_RefusesBeforeLookingForABackend()
    {
        bool looked = false;
        var error = Assert.ThrowsExactly<PlatformNotSupportedException>(() => DesktopBackends.Resolve(false, _ => { looked = true; return typeof(FakeBackend); }));
        Assert.IsFalse(looked);
        StringAssert.Contains(error.Message, "WithSessions");
    }

    [TestMethod]
    public void Resolve_OnWindowsWithoutTheBackendAssembly_AsksForTheWindowsPackage()
    {
        var error = Assert.ThrowsExactly<InvalidOperationException>(() => DesktopBackends.Resolve(true, _ => null));
        StringAssert.Contains(error.Message, "TalosStep.Windows");
    }

    [TestMethod]
    public void Resolve_ATypeThatIsNotABackend_IsRefused() =>
        Assert.ThrowsExactly<InvalidOperationException>(() => DesktopBackends.Resolve(true, _ => typeof(string)));

    [TestMethod]
    public void Resolve_OnWindows_LooksUpTheWindowsBackendByItsFixedNameAndCreatesIt()
    {
        string? asked = null;
        var backend = DesktopBackends.Resolve(true, name => { asked = name; return typeof(FakeBackend); });
        Assert.IsInstanceOfType<FakeBackend>(backend);
        Assert.AreEqual("TalosStep.WindowsBackend, TalosStep.Windows", asked);
    }

    [TestMethod]
    public void Resolve_OnThisSystemWithoutTheBackend_GivesTheErrorOfThisSystem()
    {
        // The portable suite does not reference TalosStep.Windows, so no system finds a backend here.
        if (OperatingSystem.IsWindows()) Assert.ThrowsExactly<InvalidOperationException>(() => DesktopBackends.Resolve());
        else Assert.ThrowsExactly<PlatformNotSupportedException>(() => DesktopBackends.Resolve());
    }

    [TestMethod]
    public void Build_WithSessionsOnAnySystem_NeedsNoDesktopBackend()
    {
        var suite = Talos.Configure().WithSessions(new NoSessions()).Build();
        Assert.IsNotNull(suite.Direct());
    }

    [TestMethod]
    public async Task Run_AClickInADialogInsideAPanel_ReachesTheSessionWithBothScopesInOrder()
    {
        var session = InMemorySession.Immediate();
        var suite = Talos.Configure().WithSessions(new InMemorySessions(session)).Build();
        var result = await suite.Direct().Within("#Orders", panel => panel.InDialog("Confirm", dialog => dialog.Click("#Save"))).RunAsync();
        Assert.AreEqual(Outcome.Passed, result.Status);
        var click = session.Seen.Single();
        CollectionAssert.AreEqual(new[] { new Scope("#Orders", false), new Scope("Confirm", true) }, click.Scopes.ToArray());
    }

    private sealed class NoSessions : IUiSessionFactory
    {
        public ValueTask<IUiSession> OpenAsync(AttemptId attempt, CancellationToken token) => throw new NotSupportedException();
    }
}
