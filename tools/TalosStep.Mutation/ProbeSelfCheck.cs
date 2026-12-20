using System.Runtime.Loader;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace TalosStep.Mutation;

internal static class ProbeSelfCheck
{
    private const string _sample="""
        using System.Threading.Tasks;
        public static class Sample
        {
            public static async Task<int> Run(int count, string text)
            {
                int calls=0;
                bool Next() { ++calls; return true; }
                await Task.Yield();
                int size=text?.Length ?? 0;
                if(count>0 && Next()) size+=2;
                if(text is string label) size+=label.Length;
                int value=count switch {0=>10,_=>20};
                foreach(int n in new[]{1,2}) value+=n;
                while(count>0) { count--; value++; }
                return value+size+(text==null ? 1 : 2)+calls;
            }
        }
        """;

    public static void Run(string output)
    {
        var path=Directory.CreateTempSubdirectory("TalosStep-probe-");
        var prior=Environment.GetEnvironmentVariable("TALOSSTEP_PROBES");
        try
        {
            Environment.SetEnvironmentVariable("TALOSSTEP_PROBES",path.FullName);
            var references=((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
                .Distinct().Select(n=>MetadataReference.CreateFromFile(n)).ToArray();
            var tree=CSharpSyntaxTree.ParseText(_sample);
            var baseline=CSharpCompilation.Create("Unmodified",[tree],references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            List<string> expected=[];
            var probe=new BranchProbe(baseline.GetSemanticModel(tree),"Sample.cs",expected);
            var rewritten=probe.Visit(tree.GetRoot())!;
            var variant=baseline.WithAssemblyName("ProbeCheck").RemoveAllSyntaxTrees()
                .AddSyntaxTrees(CSharpSyntaxTree.ParseText(rewritten.ToFullString()),CSharpSyntaxTree.ParseText(BranchProbe.RuntimeSource));
            var old=RunCases(baseline);
            var current=RunCases(variant);
            var hits=Directory.GetFiles(path.FullName,"ProbeCheck.*.hits").SelectMany(File.ReadAllLines).ToHashSet();
            var pass=old.SequenceEqual(new[]{14,35}) && old.SequenceEqual(current) &&
                expected.Count>0 && expected.Count==hits.Count && hits.SetEquals(expected);
            File.WriteAllText(Path.Combine(output,"probe-self-check.json"),JsonSerializer.Serialize(new
            {
                pass, originalResults=old, rewrittenResults=current, expected, hits=hits.Order().ToArray()
            }));
            if(!pass) throw new InvalidDataException("Probe verification failed.");
        }
        finally
        {
            Environment.SetEnvironmentVariable("TALOSSTEP_PROBES",prior);
            path.Delete(true);
        }
    }

    private static int[] RunCases(CSharpCompilation compilation)
    {
        using var bytes=new MemoryStream();
        var result=compilation.Emit(bytes);
        if(!result.Success) throw new InvalidDataException(string.Join(Environment.NewLine,result.Diagnostics));
        bytes.Position=0;
        var context=new AssemblyLoadContext(null,true);
        try
        {
            var method=context.LoadFromStream(bytes).GetType("Sample")!.GetMethod("Run")!;
            int Execute(int count,string? text) => ((Task<int>)method.Invoke(null,[count,text])!).GetAwaiter().GetResult();
            return [Execute(0,null),Execute(1,"abc")];
        }
        finally {context.Unload();}
    }
}
