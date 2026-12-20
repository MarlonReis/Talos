using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace TalosStep.Tests;

/// <summary>Compiles snippets so a test can tell whether a generated change is valid C#, without running a campaign.</summary>
internal static class MutationCheck
{
    public static string[] Errors(string code)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p));
        var compilation = CSharpCompilation.Create("Check", [CSharpSyntaxTree.ParseText(code)], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        return compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.Id + " " + d.GetMessage()).ToArray();
    }
}
