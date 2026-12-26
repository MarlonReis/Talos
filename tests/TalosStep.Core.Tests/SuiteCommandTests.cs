using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Gherkin;

namespace TalosStep.Tests;

/// <summary>Checks the command that the build runs: its request file, its output and the form of every problem.</summary>
[TestClass]
public sealed class SuiteCommandTests
{
    private sealed class Folder : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("talos-command-").FullName;
        public string Output => System.IO.Path.Combine(Path, "obj", "Suites.g.cs");

        public string Write(string name, string text)
        {
            string file = System.IO.Path.Combine(Path, name);
            File.WriteAllText(file, text);
            return file;
        }

        public (int Exit, string[] Lines) Run(IEnumerable<string> features, string suiteNamespace = "Demo", string baseType = "global::TalosStep.MSTest.FeatureSuite", string? output = null) =>
            Request([$"output={output ?? Output}", "namespace=" + suiteNamespace, "base=" + baseType, .. features.Select(f => "feature=" + f)]);

        public (int Exit, string[] Lines) Request(params string[] lines)
        {
            using var log = new StringWriter();
            string request = Write("suites.request", string.Join("\n", lines));
            // The build shows only what the command reports, so an exception is never an answer.
            int exit = Expect.Succeeds(() => SuiteCommand.Run([request], log));
            return (exit, log.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
        }

        public void Dispose() => Directory.Delete(Path, true);
    }

    [TestMethod]
    public void Run_WithValidFeatures_WritesTheSameTextAsTheGeneratorAndReportsNothing()
    {
        using var folder = new Folder();
        string[] files = [folder.Write("B b.feature", "Feature: B\n@B-1\nScenario: S\nGiven x"), folder.Write("A;=a.feature", "Feature: A\n@A-1\nScenario: S\nGiven x")];
        var (exit, lines) = folder.Run(files);
        Assert.AreEqual(0, exit);
        Assert.AreEqual(0, lines.Length);
        Assert.AreEqual(SuiteGenerator.Generate(files, "Demo", "global::TalosStep.MSTest.FeatureSuite"), File.ReadAllText(folder.Output));
    }

    [TestMethod]
    public void Run_WithProblemsInSeveralFiles_ReportsAllOfThemWithTheFullPathAndWritesNothing()
    {
        using var folder = new Folder();
        string table = folder.Write("Broken(1,2): a.feature", "Feature: F\nScenario: S\nGiven x\n| a | b |\n| c |");
        string empty = folder.Write("Empty.feature", "");
        string good = folder.Write("Good.feature", "Feature: G\n@G-1\nScenario: S\nGiven x");
        var (exit, lines) = folder.Run([good, table, empty]);
        Assert.AreEqual(2, exit);
        Assert.AreEqual(2, lines.Length);
        Assert.AreEqual(table + "(5,1): error TALOSSTEP001: Inconsistent step table.", lines[0]);
        StringAssert.StartsWith(lines[1], empty + "(1,1): error TALOSSTEP001: ");
        Assert.IsFalse(File.Exists(folder.Output));
    }

    [TestMethod]
    public void Run_WithBytesThatAreNotUtf8OrAMissingFile_NamesTheFile()
    {
        using var folder = new Folder();
        string bytes = Path.Combine(folder.Path, "Bytes.feature");
        File.WriteAllBytes(bytes, [0x46, 0xFF, 0xFE]);
        string missing = Path.Combine(folder.Path, "Missing.feature");
        var (exit, lines) = folder.Run([bytes, missing]);
        Assert.AreEqual(2, exit);
        CollectionAssert.AreEqual(new[]
        {
            bytes + "(1,1): error TALOSSTEP001: The file is not valid UTF-8.",
            missing + "(1,1): error TALOSSTEP001: The file cannot be read."
        }, lines);
    }

    [TestMethod]
    public void Run_WithACaseIdUsedTwice_PointsToTheSecondUseAndNamesTheFirst()
    {
        using var folder = new Folder();
        string first = folder.Write("A.feature", "Feature: A\n\n@Z-1\nScenario: S\nGiven x");
        string second = folder.Write("B.feature", "Feature: B\nScenario Outline: S\nGiven <a>\nExamples:\n| caseId | a |\n| z-1 | 1 |");
        var (exit, lines) = folder.Run([second, first]);
        Assert.AreEqual(2, exit);
        Assert.AreEqual(second + "(6,1): error TALOSSTEP002: The case ID z-1 is already used in A.feature(4,1).", lines.Single());
    }

    [TestMethod]
    public void Run_WithTwoFilesThatShareAClassNameOrWithNoCase_ReportsTheReasonWithoutAPosition()
    {
        using var folder = new Folder();
        string a = folder.Write("a-b.feature", "Feature: A\n@A-1\nScenario: S\nGiven x"), b = folder.Write("a_b.feature", "Feature: B\n@B-1\nScenario: S\nGiven x");
        Assert.AreEqual("TalosStep.Generator : error TALOSSTEP002: Two feature files produce the class a_bFeatureTests.", folder.Run([a, b]).Lines.Single());
        Assert.AreEqual("TalosStep.Generator : error TALOSSTEP002: No scenarios found.", folder.Run([]).Lines.Single());
    }

    [TestMethod]
    [DataRow("My App", "Base", "'My App' is not a namespace. Set TalosStepSuiteNamespace.")]
    [DataRow("global::Demo", "Base", "'global::Demo' is not a namespace. Set TalosStepSuiteNamespace.")]
    [DataRow("Demo", "Base; class X", "'Base; class X' is not a class name. Set TalosStepSuiteBaseType.")]
    [DataRow("Demo", "", "'' is not a class name. Set TalosStepSuiteBaseType.")]
    public void Run_WithANameThatIsNotCSharp_RefusesItSoThatNoCodeCanBeInjected(string suiteNamespace, string baseType, string expected)
    {
        using var folder = new Folder();
        string file = folder.Write("A.feature", "Feature: A\n@A-1\nScenario: S\nGiven x");
        var (exit, lines) = folder.Run([file], suiteNamespace, baseType);
        Assert.AreEqual(2, exit);
        Assert.AreEqual("TalosStep.Generator : error TALOSSTEP003: " + expected, lines.Single());
        Assert.IsFalse(File.Exists(folder.Output));
    }

    [TestMethod]
    public void Run_WithAnIncompleteRequest_NamesWhatIsMissing()
    {
        using var folder = new Folder();
        var (exit, lines) = folder.Request("a line without a value");
        Assert.AreEqual(2, exit);
        Assert.AreEqual(3, lines.Length);
        Assert.AreEqual("TalosStep.Generator : error TALOSSTEP003: The output file is missing.", lines[0]);
    }

    [TestMethod]
    public void Run_WithoutOneExistingRequestFile_ExplainsWhatItExpects()
    {
        foreach (string[] args in new string[][] { [], ["a", "b"], [Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))] })
        {
            using var log = new StringWriter();
            Assert.AreEqual(2, Expect.Succeeds(() => SuiteCommand.Run(args, log)));
            Assert.AreEqual("TalosStep.Generator : error TALOSSTEP003: Expected the path of a request file.", log.ToString().TrimEnd());
        }
    }
}
