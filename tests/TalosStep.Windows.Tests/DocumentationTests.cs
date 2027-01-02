using System.IO;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Core;
using TalosStep.Gherkin;
using TalosStep.Lifecycle;

namespace TalosStep.Integration;

[TestClass]
public sealed class DocumentationTests
{
    private static string Readme=>File.ReadAllText(Path.Combine(Fixture.Root,"README.md")).ReplaceLineEndings("\n");
    [TestMethod]
    public void ParseEveryDocumentedFeature()
    {
        var features=Regex.Matches(Readme,@"```gherkin\n([\s\S]*?)```");
        Assert.AreEqual(4,features.Count);
        foreach(Match sample in features)
            Assert.IsTrue(FeatureReader.Parse(sample.Groups[1].Value).Length>0);
    }

    [TestMethod]
    public void CompileReadmeExamplesWithoutExecutingThem()
    {
        var references=((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Concat(new[]{typeof(Talos),typeof(FeatureReader),typeof(AttemptId),typeof(ApplicationLifecycle)}
                .Select(type=>type.Assembly.Location))
            .Distinct(StringComparer.OrdinalIgnoreCase).Select(p=>MetadataReference.CreateFromFile(p)).ToArray();
        var examples=Regex.Matches(Readme,@"```csharp\n([\s\S]*?)```");
        Assert.AreEqual(14,examples.Count);
        int number=0;
        foreach(Match sample in examples)
        {
            string code=sample.Groups[1].Value;
            if(!code.StartsWith("using ",StringComparison.Ordinal))
            {
                string prefix=code.Contains("Console(helper)",StringComparison.Ordinal) ? "string helper = args[0];\n" : "";
                code="using System;\nusing TalosStep;\nusing TalosStep.Lifecycle;\n"+prefix+code;
            }
            var compilation=CSharpCompilation.Create("Readme"+(++number),[CSharpSyntaxTree.ParseText(code)],references,
                new CSharpCompilationOptions(OutputKind.ConsoleApplication));
            using var buffer=new MemoryStream();
            var build=compilation.Emit(buffer);
            Assert.IsTrue(build.Success,string.Join(Environment.NewLine,build.Diagnostics.Select(d=>d.ToString())));
        }
    }

    [TestMethod]
    public void CheckNamedArgumentsAndStagedContracts()
    {
        var types=new[] { typeof(Talos),typeof(SuiteBuilder),typeof(EvidenceBuilder),typeof(Suite),typeof(IExecutable),
            typeof(IUiActions),typeof(IAssertions),typeof(IScenarioStart),typeof(IGiven),typeof(IWhen),typeof(IThen),
            typeof(IActions<>),typeof(IChecks<>),typeof(FeatureSteps),typeof(ConsolePlan),typeof(BusinessPlan),typeof(LifecycleBuilder),
            typeof(ApplicationLifecycle),typeof(ReadinessBuilder),typeof(SetupBuilder),typeof(TeardownBuilder) };
        var actual=types.SelectMany(type=>type.GetMethods(System.Reflection.BindingFlags.DeclaredOnly |
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static)
            .Where(method=>!method.IsSpecialName)
            .Select(method=>type.Name.Split('`')[0]+"."+method.Name+"("+string.Join(",",method.GetParameters().Select(p=>p.Name))+")"))
            .Order(StringComparer.Ordinal).ToArray();
        var expected=File.ReadAllLines(Path.Combine(Fixture.Root,"docs","fluent-api.txt"));
        CollectionAssert.AreEqual(expected,actual);
    }
}
