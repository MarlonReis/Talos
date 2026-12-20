using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Quality;

namespace TalosStep.Tests;

[TestClass]
public sealed class BinaryProofTests
{
    [TestMethod]
    public void MatchModuleAndPortableSymbols()
    {
        var assembly = typeof(BinaryProof).Assembly;
        var proof = BinaryProof.Inspect(assembly.Location);
        Assert.AreEqual(assembly.ManifestModule.ModuleVersionId, proof.ModuleId);
        Assert.AreEqual("TalosStep.Quality", proof.Module);
        Assert.AreEqual(64, proof.AssemblySha256.Length);
        Assert.AreEqual(64, proof.SymbolsSha256.Length);
    }

    [TestMethod]
    public void RejectUnrelatedSymbols()
    {
        var temp = Directory.CreateTempSubdirectory("TalosStep-symbols-");
        try
        {
            var assembly = typeof(BinaryProof).Assembly.Location;
            var local = Path.Combine(temp.FullName, Path.GetFileName(assembly));
            File.Copy(assembly, local);
            File.Copy(Path.ChangeExtension(typeof(BinaryProofTests).Assembly.Location, ".pdb"),
                Path.ChangeExtension(local, ".pdb"));
            Assert.ThrowsExactly<InvalidDataException>(() => BinaryProof.Inspect(local));
        }
        finally { temp.Delete(true); }
    }

    [TestMethod]
    [DataRow("TalosStep.Core", "TalosStep", false)]
    [DataRow("TalosStep.Core.dll", "TalosStep", false)]
    [DataRow("TalosStep.Core", "TalosStep.Core", true)]
    [DataRow(@"C:\build\TalosStep.CORE.DLL", "TalosStep.Core", true)]
    [DataRow("/lib/TalosStep.dll", "TalosStep", true)]
    [DataRow("TalosStep.dll.bak", "TalosStep", false)]
    public void DottedAssemblyNamesStayIndependent(string name, string expected, bool matches)
    {
        Assert.AreEqual(matches, CoverageGate.MatchesModule(name, expected));
    }
}
