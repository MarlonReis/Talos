using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Mutation;

namespace TalosStep.Tests;

[TestClass]
public sealed class BranchProbeCollisionTests
{
    private static readonly MetadataReference[] Framework = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator).Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToArray();

    private static CSharpCompilation Module(string name, string code, params MetadataReference[] references) =>
        CSharpCompilation.Create(name, [CSharpSyntaxTree.ParseText(BranchProbe.FileHeader + code), CSharpSyntaxTree.ParseText(BranchProbe.RuntimeSource)],
            [.. Framework, .. references],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable, generalDiagnosticOption: ReportDiagnostic.Error));

    private static MetadataReference Emit(CSharpCompilation compilation)
    {
        using var image = new MemoryStream();
        var result = compilation.Emit(image);
        Assert.IsTrue(result.Success, string.Join("; ", result.Diagnostics));
        return MetadataReference.CreateFromImage(image.ToArray());
    }

    [TestMethod]
    public void Instrumented_AModuleThatSeesTheInternalsOfAnotherInstrumentedModule_StillCompilesWithWarningsAsErrors()
    {
        // TalosStep.Windows sees the internals of TalosStep, so after instrumentation it sees two probe types. Its own must win without an error.
        var portable = Emit(Module("Portable", """
            [assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Backend")]
            public static class Rules { public static bool Even(int n) => global::TalosBranch.Probe.Mark("a", n % 2 == 0); }
            """));
        var backend = Module("Backend", """
            public static class Driver { public static bool Ready(bool open) => global::TalosBranch.Probe.Mark("b", open) && Rules.Even(2); }
            """, portable);
        var errors = backend.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.AreEqual(0, errors.Length, string.Join("; ", errors.Select(e => e.ToString())));
        Assert.AreEqual(backend.Assembly, backend.GetTypeByMetadataName("TalosBranch.Probe")!.ContainingAssembly);
    }
}
