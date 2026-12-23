using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Mutation;
using TalosStep.Quality;

namespace TalosStep.Tests;

[TestClass]
public sealed class PortableGateTests
{
    private static string Root()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder != null && !File.Exists(Path.Combine(folder.FullName, "TalosStep.slnx"))) folder = folder.Parent;
        return folder?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    [TestMethod]
    public void Gated_ForAFullRun_IsEveryProductionModule() =>
        CollectionAssert.AreEqual(Inventory.Production(Root()), Inventory.Gated(Root(), false));

    [TestMethod]
    public void Gated_ForAPortableRun_IsOnlyThePortableModules() =>
        CollectionAssert.AreEqual(new[] { "TalosStep.Core", "TalosStep.Gherkin", "TalosStep.MSTest" }, Inventory.Gated(Root(), true));

    [TestMethod]
    public void PortableModules_OfTheCoverageGateAndTheMutationScope_AreTheSame() =>
        CollectionAssert.AreEqual(MutationScope.PortableModules, Inventory.PortableModules);

    [TestMethod]
    public void Gated_ForAPortableRunWhoseModuleLeftProduction_Throws()
    {
        var root = Directory.CreateTempSubdirectory("TalosStep-portable-");
        try
        {
            foreach (var (folder, name) in new[] { ("src", "TalosStep.Core") })
            {
                Directory.CreateDirectory(Path.Combine(root.FullName, folder, name));
                File.WriteAllText(Path.Combine(root.FullName, folder, name, name + ".csproj"), "<Project />");
            }
            foreach (var folder in new[] { "tools", "tests", "examples" }) Directory.CreateDirectory(Path.Combine(root.FullName, folder));
            File.WriteAllText(Path.Combine(root.FullName, "production.json"), "{\"TalosStep.Core\":\"production\"}");
            Assert.AreEqual(1, Inventory.Gated(root.FullName, false).Length);
            Assert.ThrowsExactly<InvalidDataException>(() => Inventory.Gated(root.FullName, true));
        }
        finally { root.Delete(true); }
    }
}
