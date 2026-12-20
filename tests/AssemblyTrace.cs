using System.IO;
using System.Security.Cryptography;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace TalosStep.Tests;

[TestClass]
public sealed class AssemblyTrace
{
    [AssemblyCleanup]
    public static void RecordLoadedModules()
    {
        string? target=Environment.GetEnvironmentVariable("TALOSSTEP_RUN_REPORT");
        string? root=Environment.GetEnvironmentVariable("TALOSSTEP_ROOT");
        if(target==null || root==null) return;
        foreach(var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if(assembly.IsDynamic || string.IsNullOrEmpty(assembly.Location)) continue;
            string? name=assembly.GetName().Name;
            if(name is not ("TalosStep" or "TalosStep.Core" or "TalosStep.Gherkin" or "TalosStep.Lifecycle")) continue;
            var path=Directory.GetFiles(Path.Combine(root,"src",name,"bin","Release"),name+".dll",SearchOption.AllDirectories)
                .Single(p=>!p.Contains(Path.DirectorySeparatorChar+"ref"+Path.DirectorySeparatorChar,StringComparison.Ordinal));
            var actual=SHA256.HashData(File.ReadAllBytes(assembly.Location));
            Assert.IsTrue(actual.SequenceEqual(SHA256.HashData(File.ReadAllBytes(path))),"Loaded module identity mismatch.");
            var receipt=Path.Combine(target,"loaded-"+name);
            string digest=Convert.ToHexString(actual);
            if(File.Exists(receipt))
                Assert.AreEqual(File.ReadAllText(receipt),digest,"Test suites loaded different builds.");
            File.WriteAllText(receipt,digest);
        }
    }
}
