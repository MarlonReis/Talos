using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace TalosStep.Integration;

[TestClass]
public sealed class WindowsBackendTests
{
    [TestMethod]
    public void Resolve_OnWindowsWithTheBackendReferenced_FindsTheWindowsBackend() =>
        Assert.IsInstanceOfType<WindowsBackend>(DesktopBackends.Resolve());
}
