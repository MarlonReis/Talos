using System.Diagnostics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Gherkin;

namespace TalosStep.Tests;

/// <summary>Checks how the build connects a feature file with the code file of the same name.</summary>
[TestClass]
public sealed class FeaturePairTests
{
    private const string Feature = "Feature: F\nScenario: S\nGiven x";
    private const string Usings = "using TalosStep;\nusing TalosStep.MSTest;\n";

    /// <summary>A folder with the files of a test project.</summary>
    internal sealed class Project : IDisposable
    {
        public string Root { get; } = Directory.CreateTempSubdirectory("talos-pairs-").FullName;
        public string Suites => Path.Combine(Root, "obj", "Suites.g.cs");
        public string Pairs => Path.Combine(Root, "obj", "Pairs.g.cs");

        public string Write(string name, string text)
        {
            string file = Path.Combine(Root, name.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, text);
            return file;
        }

        /// <summary>Runs the generator as the build does, with every feature and code file of the folder.</summary>
        public (int Exit, string[] Lines) Build(string baseType = FeaturePairs.DefaultBase)
        {
            using var log = new StringWriter();
            string[] All(string pattern) => [.. Directory.GetFiles(Root, pattern, SearchOption.AllDirectories).Where(f => !f.EndsWith(".g.cs", StringComparison.Ordinal)).Order(StringComparer.Ordinal)];
            string request = Write("suites.request", string.Join("\n", [$"output={Suites}", $"pairs={Pairs}", "namespace=Demo", "base=" + baseType,
                .. All("*.feature").Select(f => "feature=" + f), .. All("*.cs").Select(f => "source=" + f), "source=" + Path.Combine(Root, "gone.cs")]));
            int exit = Expect.Succeeds(() => SuiteCommand.Run([request], log));
            return (exit, log.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
        }

        public string[] Sources() => [.. Directory.GetFiles(Root, "*.cs", SearchOption.AllDirectories).Select(File.ReadAllText)];

        public void Dispose() => Directory.Delete(Root, true);
    }

    private static readonly Lazy<MetadataReference[]> _references = new(() => [.. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
        .Concat([typeof(Talos).Assembly.Location, typeof(TalosStep.MSTest.FeatureTest).Assembly.Location, typeof(TestClassAttribute).Assembly.Location, typeof(TalosStep.Core.AttemptId).Assembly.Location])
        .Where(File.Exists).DistinctBy(Path.GetFileName).Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))]);

    /// <summary>Compiles as a test project does and fails with the messages of the compiler.</summary>
    internal static System.Reflection.Assembly Compile(params string[] sources)
    {
        var compilation = CSharpCompilation.Create("Pairs" + Guid.NewGuid().ToString("N"), sources.Select(text => CSharpSyntaxTree.ParseText(text)), _references.Value, new(OutputKind.DynamicallyLinkedLibrary));
        using var buffer = new MemoryStream();
        var result = compilation.Emit(buffer);
        Assert.IsTrue(result.Success, string.Join("\n", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Take(5)));
        return System.Reflection.Assembly.Load(buffer.ToArray());
    }

    private static string Code(string name, string? space = "Demo", string parent = "FeatureTest") =>
        Usings + (space == null ? "" : $"namespace {space};\n") + $"public class {name} : {parent}\n{{\n    protected override void Steps(FeatureSteps steps) => steps.Given(\"x\", screen => screen.Click(\"#X\"));\n}}\n";

    private static string[] Tests(System.Reflection.Assembly assembly) => [.. assembly.GetTypes().Where(t => t.IsDefined(typeof(TestClassAttribute), false))
        .SelectMany(t => t.GetMethods().Where(m => m.IsDefined(typeof(TestMethodAttribute), false)).Select(m => t.FullName + "." + m.Name)).Order(StringComparer.Ordinal)];

    [TestMethod]
    public void Build_AFeatureNextToItsCode_IsConnectedByNameInAnyNamespaceAndFolder()
    {
        using var project = new Project();
        project.Write("Features/Sales/Order.feature", Feature);
        project.Write("Features/Sales/Order.cs", Code("Order", "Demo.Sales"));
        project.Write("Features/Stock/Order.feature", Feature);
        project.Write("Features/Stock/Order.cs", Usings + "namespace Demo.Stock\n{\n    // class Order\n    internal sealed class Order : TalosStep.MSTest.FeatureTest { protected override void Steps(FeatureSteps steps) { } }\n}");
        project.Write("gift-card.feature", "Feature: \"Quoted\" \\ text\n@G-1\nScenario: S\nGiven x");
        project.Write("gift-card.cs", Code("gift_card", null));
        project.Write("Own.feature", Feature);
        project.Write("Own.cs", Code("Own", parent: "ShopTest"));
        project.Write("ShopTest.cs", Usings + "namespace Demo;\npublic abstract class ShopTest : FeatureTest { }");
        var (exit, lines) = project.Build();
        Assert.AreEqual(0, exit, string.Join("\n", lines));
        CollectionAssert.AreEqual(new[] { "Demo.OwnFeatureTests.Case_Own_2_0", "Demo.Sales.OrderFeatureTests.Case_Order_2_0", "Demo.Stock.OrderFeatureTests.Case_Order_2_0", "gift_cardFeatureTests.Case_G_1" },
            Tests(Compile(project.Sources())));
    }

    [TestMethod]
    public void Build_AFeatureWithoutCode_NamesTheFileAndTheFolderToCreate()
    {
        using var project = new Project();
        string feature = project.Write("Features/Sales/Order.feature", Feature);
        var (exit, lines) = project.Build();
        Assert.AreEqual(2, exit);
        Assert.AreEqual($"{feature}(1,1): error TALOSSTEP005: This feature has no code. Create the file Order.cs in the folder {Path.GetDirectoryName(feature)} with: public class Order : FeatureTest", lines.Single());
        Assert.IsFalse(File.Exists(project.Pairs));
    }

    [TestMethod]
    public void Build_ACodeFileWithoutTheClass_SaysWhichClassToWrite()
    {
        using var project = new Project();
        project.Write("Order.feature", Feature);
        string code = project.Write("Order.cs", "class Other : FeatureTest { } class Order { }");
        Assert.AreEqual($"{code}(1,1): error TALOSSTEP006: This file is the code of Order.feature, but it does not have its class. Write: public class Order : FeatureTest", project.Build().Lines.Single());
    }

    [TestMethod]
    public void Build_TheSameClassInTwoFolders_AsksForANamespace()
    {
        using var project = new Project();
        foreach (string folder in new[] { "A", "B" })
        {
            project.Write(folder + "/Order.feature", Feature);
            project.Write(folder + "/Order.cs", Code("Order"));
        }
        string first = Path.Combine(project.Root, "A", "Order.cs"), second = Path.Combine(project.Root, "B", "Order.cs");
        Assert.AreEqual($"{second}(1,1): error TALOSSTEP002: The class Order already exists in {first}. Give each folder its own namespace.", project.Build().Lines.Single());
    }

    [TestMethod]
    public void Build_AStepThatNoSentenceUses_WarnsAtItsLineAndStillCreatesTheTests()
    {
        using var project = new Project();
        project.Write("Order.feature", "Feature: F\nScenario: S\nGiven a \"b\" \\ c\nWhen I add 2\nThen see\n| a |\n| 1 |");
        string code = project.Write("Order.cs", Usings + """
            public class Order : FeatureTest
            {
                protected override void Steps(FeatureSteps steps) => steps
                    .Given("a \"b\" \\ c", screen => screen.Click("#A"))
                    .When("I add {int}", (screen, n) => screen.Click("#A"))
                    // .When("I left this here", screen => screen.Click("#A"))
                    .Given("I add {int}", (screen, n) => screen.Click("#A"))
                    .ThenEachRow("see", (screen, row) => screen.ShouldDisplay("A"))
                    .Then("a \"lost\" {string}", (screen, text) => screen.ShouldDisplay(text));
            }
            """);
        var (exit, lines) = project.Build();
        Assert.AreEqual(0, exit);
        CollectionAssert.AreEqual(new[]
        {
            code + "(9,9): warning TALOSSTEP007: No sentence of Order.feature uses this step: Given I add {int}. Remove the step or correct its sentence.",
            code + "(11,9): warning TALOSSTEP007: No sentence of Order.feature uses this step: Then a \"lost\" {string}. Remove the step or correct its sentence."
        }, lines);
        Assert.AreEqual(1, Tests(Compile(project.Sources())).Length);
    }

    [TestMethod]
    public void Build_AnIdWrittenTwice_IsStillAProblemBetweenPairs()
    {
        using var project = new Project();
        foreach (string name in new[] { "A", "B" })
        {
            project.Write(name + ".feature", "Feature: F\n@Z-1\nScenario: S\nGiven x");
            project.Write(name + ".cs", Code(name));
        }
        StringAssert.EndsWith(project.Build().Lines.Single(), "The case ID Z-1 is already used in A.feature(3,1).");
    }

    [TestMethod]
    public void Build_AProjectWithOneBaseClass_DoesNotChangeAndCanAdoptPairsOneByOne()
    {
        using var project = new Project();
        string old = project.Write("Old.feature", Feature);
        // A class with the name of the feature that has nothing to do with it, for example a page of the application.
        project.Write("Old.cs", "class Old : System.IDisposable { public void Dispose() { } }");
        Assert.AreEqual(0, project.Build("Demo.DesktopSuite").Exit);
        Assert.AreEqual(SuiteGenerator.Generate([old], "Demo", "Demo.DesktopSuite"), File.ReadAllText(project.Suites));
        Assert.IsFalse(File.ReadAllText(project.Pairs).Contains("class", StringComparison.Ordinal));
        project.Write("New.feature", Feature);
        project.Write("New.cs", Code("New"));
        Assert.AreEqual(0, project.Build("Demo.DesktopSuite").Exit);
        Assert.AreEqual(SuiteGenerator.Generate([old], "Demo", "Demo.DesktopSuite"), File.ReadAllText(project.Suites));
        StringAssert.Contains(File.ReadAllText(project.Pairs), "class NewFeatureTests");
    }

    [TestMethod]
    public void Build_AProjectThatWritesTheOtherHalfOfTheGeneratedClass_DoesNotChange()
    {
        using var project = new Project();
        string old = project.Write("Old.feature", Feature);
        project.Write("Cases.cs", "using System.Threading.Tasks;\nnamespace Demo;\npublic sealed partial class OldFeatureTests { protected override Task RunCaseAsync(string file, string id) => Task.CompletedTask; }");
        Assert.AreEqual(0, project.Build().Exit);
        Assert.AreEqual(SuiteGenerator.Generate([old], "Demo", FeaturePairs.DefaultBase), File.ReadAllText(project.Suites));
        Assert.AreEqual("Demo.OldFeatureTests.Case_Old_2_0", Tests(Compile(project.Sources())).Single());
    }

    [TestMethod]
    public void Build_AThousandPairs_CompilesAndFindsEveryScenarioWithTheSameSettings()
    {
        using var project = new Project();
        for (int i = 0; i < 1000; i++)
        {
            string folder = $"Features/Area{i % 20}/";
            project.Write($"{folder}Case{i}.feature", $"Feature: F{i}\nBackground:\nGiven x\n@ONE-{i}\nScenario: One\nGiven x\nScenario Outline: Many\nGiven x\nExamples:\n| caseId | v |\n| A{i} | 1 |\n| B{i} | 2 |");
            project.Write($"{folder}Case{i}.cs", Code($"Case{i}", $"Demo.Area{i % 20}"));
        }
        project.Write("Setup.cs", Usings + "public class Setup : TalosSetup { protected override void Configure(SuiteBuilder suite) => suite.Application(\"Shop.exe\"); }");
        var watch = Stopwatch.StartNew();
        var (exit, lines) = project.Build();
        var generated = watch.Elapsed;
        Assert.AreEqual(0, exit, string.Join("\n", lines.Take(5)));
        var tests = Tests(Compile(project.Sources()));
        Console.WriteLine($"1000 pairs: generated in {generated.TotalSeconds:F2} s, generated and compiled in {watch.Elapsed.TotalSeconds:F2} s.");
        Assert.AreEqual(3000, tests.Length);
    }
}
