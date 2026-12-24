using System.IO;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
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
            if(name is not ("TalosStep" or "TalosStep.Core" or "TalosStep.Gherkin" or "TalosStep.Lifecycle" or "TalosStep.Windows" or "TalosStep.MSTest")) continue;
            var path=Directory.GetFiles(Path.Combine(root,"src",name,"bin","Release"),name+".dll",SearchOption.AllDirectories)
                .Single(p=>!p.Contains(Path.DirectorySeparatorChar+"ref"+Path.DirectorySeparatorChar,StringComparison.Ordinal));
            var built=SHA256.HashData(File.ReadAllBytes(path));
            // The build is deterministic, so the module version id is derived from the compiled content: another build has another id.
            Assert.AreEqual(ModuleId(path),assembly.ManifestModule.ModuleVersionId,"Loaded module identity mismatch.");
            // On Windows the coverage collector instruments in memory, so the loaded file must also be the built file, byte for byte. On Linux and
            // macOS it instruments the copy next to the tests on disk for the length of the run, so only the module identity can be compared there.
            if(OperatingSystem.IsWindows())
                Assert.IsTrue(SHA256.HashData(File.ReadAllBytes(assembly.Location)).SequenceEqual(built),"Loaded module identity mismatch.");
            var receipt=Path.Combine(target,"loaded-"+name);
            string digest=Convert.ToHexString(built);
            if(File.Exists(receipt))
                Assert.AreEqual(File.ReadAllText(receipt),digest,"Test suites loaded different builds.");
            File.WriteAllText(receipt,digest);
        }
    }

    private static Guid ModuleId(string path)
    {
        using var stream=File.OpenRead(path);
        using var reader=new PEReader(stream);
        var metadata=reader.GetMetadataReader();
        return metadata.GetGuid(metadata.GetModuleDefinition().Mvid);
    }
}
