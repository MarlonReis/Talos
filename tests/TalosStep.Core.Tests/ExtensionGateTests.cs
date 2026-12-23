using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Quality;

namespace TalosStep.Tests;

/// <summary>The checks of a folder with its own manifest, its package and its release. The folder of each test is written here.</summary>
[TestClass]
public sealed class ExtensionGateTests
{
    private const string Manifest = """
        <PackageManifest xmlns="http://schemas.microsoft.com/developer/vsx-schema/2011">
          <Metadata><Identity Id="Sample" Version="1.2.3" Publisher="Someone" /><License>LICENSE.txt</License><Icon>icon.png</Icon></Metadata>
          <Installation>
            <InstallationTarget Version="[17.14, )"><ProductArchitecture>amd64</ProductArchitecture></InstallationTarget>
            <InstallationTarget Version="[17.14,)"><ProductArchitecture>arm64</ProductArchitecture></InstallationTarget>
          </Installation>
        </PackageManifest>
        """;

    private readonly string root = Directory.CreateTempSubdirectory("TalosStep-gate-").FullName;

    private string Run => Path.Combine(root, "run");

    [TestInitialize]
    public void Prepare()
    {
        Write("src/Sample.Core/Sample.Core.csproj", "<Project />");
        Write("src/Sample.Core/Code.cs", "class A\n{\n    [ExcludeFromCodeCoverage]\n    void B() { }\n}\n");
        Write("src/Sample.Screen/Sample.Screen.csproj", "<Project />");
        Write("tests/Sample.Tests/Sample.Tests.csproj", "<Project />");
        Write("production.json", """{ "Sample.Core": "production", "Sample.Screen": "measured", "Sample.Tests": "test" }""");
        Write("run/run.started", "");
        File.SetLastWriteTimeUtc(Path.Combine(Run, "run.started"), DateTime.UtcNow.AddMinutes(-1));
        Write("vsix.json", """
            { "identity": "Sample", "publisher": "Someone", "versionRange": "[17.14,)", "architectures": ["amd64", "arm64"], "required": ["extension.vsixmanifest", "icon.png", "LICENSE.txt", "Host/Sample.Host.dll"] }
            """);
        Write("Directory.Build.props", "<Project><PropertyGroup><Version>1.2.3</Version></PropertyGroup></Project>");
        Write("docs/dependencies.json", """{ "packaged": [{ "folder": "", "assemblies": ["TalosStep.Sample"] }, { "folder": "Host", "assemblies": ["Sample.Host"] }] }""");
    }

    [TestCleanup]
    public void Clean() => Directory.Delete(root, true);

    [TestMethod]
    public void Modules_AllCovered_PassesAndPublishesTheOtherNumbers()
    {
        // The second report has the branch that the first one did not take.
        Report("one", ("Sample.Core", "A", 1, 3, "50% (1/2)"), ("Sample.Core", "A", 2, 0, null), ("Sample.Screen", "S", 1, 0, null), ("Sample.Screen", "S", 2, 1, null));
        Report("two", ("Sample.Core", "A", 1, 1, "100% (2/2)"), ("Sample.Core", "A", 2, 1, null));

        Assert.IsTrue(Analyze());

        var modules = Modules();
        Assert.AreEqual((ModuleGate.Passed, 2, 2, 2, 2), (modules[0].Status, modules[0].CoveredLines, modules[0].Lines, modules[0].CoveredBranches, modules[0].Branches));
        CollectionAssert.AreEqual(new[] { "src/Sample.Core/Code.cs:3" }, modules[0].Excluded);
        Assert.AreEqual((ModuleGate.Measured, 1, 2), (modules[1].Status, modules[1].CoveredLines, modules[1].Lines));
        CollectionAssert.AreEqual(new[] { "src/Sample.Screen/Code.cs:1 not executed" }, modules[1].Gaps);
    }

    [TestMethod]
    public void Modules_AnyGap_FailsAndNamesIt()
    {
        Report("one", ("Sample.Core", "A", 1, 3, "50% (1/2)"), ("Sample.Core", "A", 2, 0, null), ("Sample.Core", "A", 3, 1, null), ("Sample.Core", "A.<>c", 3, 0, null));

        Assert.IsFalse(Analyze());

        CollectionAssert.AreEqual(
            new[] { "src/Sample.Core/Code.cs:1 branches 1/2", "src/Sample.Core/Code.cs:2 not executed", "src/Sample.Core/Code.cs:3 not executed inside A.<>c" }, Modules()[0].Gaps);
        Assert.AreEqual(ModuleGate.Pending, Modules()[1].Status);
    }

    [TestMethod]
    public void Modules_WithoutAMeasurementOfAProductionModule_Fails()
    {
        Report("one", ("Sample.Screen", "S", 1, 1, null));
        Assert.IsFalse(Analyze());
        Assert.AreEqual(ModuleGate.Failed, Modules()[0].Status);
    }

    [TestMethod]
    [DataRow("src/Hidden/Hidden.csproj", "<Project />", "Hidden")]
    [DataRow("production.json", """{ "Sample.Core": "production", "Sample.Screen": "test", "Sample.Tests": "test" }""", "not measured: Sample.Screen")]
    [DataRow("production.json", """{ "Sample.Core": "production", "Sample.Screen": "other", "Sample.Tests": "test" }""", "Unknown kind")]
    [DataRow("production.json", """{ "Sample.Core": "production", "Sample.Screen": "measured", "Sample.Tests": "test", "Gone": "test" }""", "Gone")]
    public void Modules_AManifestThatDoesNotMatch_Throws(string file, string text, string message)
    {
        Report("one", ("Sample.Core", "A", 1, 1, null));
        Write(file, text);
        StringAssert.Contains(Assert.ThrowsExactly<InvalidDataException>(() => Analyze()).Message, message);
    }

    [TestMethod]
    public void Modules_WithoutAReportOfThisRun_Throws()
    {
        Assert.Throws<Exception>(() => Analyze());
        Report("one", ("Sample.Core", "A", 1, 1, null));
        File.SetLastWriteTimeUtc(Path.Combine(Run, "one.cobertura.xml"), DateTime.UtcNow.AddHours(-1));
        Assert.Throws<Exception>(() => Analyze());
        File.Delete(Path.Combine(Run, "run.started"));
        Assert.Throws<Exception>(() => Analyze());
    }

    [TestMethod]
    public void Vsix_TheExpectedPackage_HasNoProblem() => Assert.AreEqual("", string.Join("\n", Check(Package())));

    [TestMethod]
    [DataRow("extension.vsixmanifest", "Sample", "Other", "Unexpected identity: Other instead of Sample.")]
    [DataRow("extension.vsixmanifest", "1.2.3", "1.2.4", "Unexpected version: 1.2.4 instead of 1.2.3.")]
    [DataRow("extension.vsixmanifest", "Someone", "Nobody", "Unexpected publisher: Nobody instead of Someone.")]
    [DataRow("extension.vsixmanifest", "[17.14,)", "[18.0,)", "Unexpected range of Visual Studio versions.")]
    [DataRow("extension.vsixmanifest", "arm64", "x86", "Unexpected architectures: amd64,x86 instead of amd64,arm64.")]
    [DataRow("extension.vsixmanifest", ">icon.png", ">none.png", "The manifest names no Icon file of the package.")]
    [DataRow("Host/Sample.Host.dll", null, null, "Missing file: Host/Sample.Host.dll")]
    [DataRow("Host/Sample.Host.pdb", "", "x", "Debug or local file: Host/Sample.Host.pdb")]
    [DataRow("Host/Extra.dll", "", "x", "Component outside docs/dependencies.json: Host/Extra.dll")]
    [DataRow("Host/pt-BR/Extra.resources.dll", "", "x", "Component outside docs/dependencies.json: Host/pt-BR/Extra.resources.dll")]
    [DataRow("TalosStep.Sample.dll", "", "x/home/me/a.pdb", "Local path /home/ in TalosStep.Sample.dll")]
    [DataRow("settings.json", "", "C:\\Users\\me", "Local path :\\Users\\ in settings.json")]
    [DataRow("../a.txt", "", "x", "Path outside the package: ../a.txt")]
    public void Vsix_AnyDifference_IsNamed(string file, string? before, string? after, string problem)
    {
        var files = Package();
        if (after == null) files.Remove(file);
        else files[file] = before!.Length == 0 ? after : files[file].Replace(before, after, StringComparison.Ordinal);

        Assert.AreEqual(problem, string.Join("\n", Check(files)));
    }

    /// <summary>Acceptance @IDE-010: a rehearsal shows the reasons and ends well. The publishing mode is blocked by the same reasons.</summary>
    [TestMethod]
    public void Release_APendingCheck_BlocksOnlyThePublishingMode()
    {
        string source = ReleaseGate.SourceId([Path.Combine(root, "src")]);
        string checks = Write("docs/checks.json", JsonSerializer.Serialize(new[]
        {
            new ReleaseCheck("install-2022", "Install in 2022", "Passed", source, "17.14.9", "2026-12-23"), new ReleaseCheck("install-2026", "Install in 2026", "Pending", null, null, null),
        }));

        var (rehearsal, shown) = Tool("release", "rehearsal", checks, "--source", source);
        var (publish, _) = Tool("release", "publish", checks, "--source", source);

        Assert.AreEqual((0, 1), (rehearsal, publish));
        StringAssert.Contains(shown, "install-2026 is Pending");
        Assert.IsFalse(shown.Contains("install-2022", StringComparison.Ordinal));
        File.WriteAllText(checks, File.ReadAllText(checks).Replace("\"Pending\",\"Source\":null,\"Version\":null,\"Date\":null", $"\"Passed\",\"Source\":\"{source}\",\"Version\":\"18.1\",\"Date\":\"2026-12-23\"", StringComparison.Ordinal));
        Assert.AreEqual(0, Tool("release", "publish", checks, "--source", source).Exit);
    }

    [TestMethod]
    public void Release_ACheckOfOtherSourcesOrWithoutAVersion_DoesNotCount()
    {
        string checks = Write("docs/checks.json", """
            [{ "id": "a", "title": "A", "status": "Passed", "source": "OLD", "version": "1", "date": "d" }, { "id": "b", "title": "B", "status": "Passed", "source": "NEW" }, { "id": "b", "title": "B", "status": "Failed" }]
            """);
        CollectionAssert.AreEqual(
            new[] { "Repeated check: b", "a was made with other sources: A", "b has no version or date: B", "b is Failed: B" }, ReleaseGate.Blockers(checks, "NEW").ToArray());
        Assert.HasCount(1, ReleaseGate.Blockers(Write("docs/none.json", "[]"), "NEW"));
    }

    [TestMethod]
    public void SourceId_ChangesOnlyWithTheSources()
    {
        string[] folders = [Path.Combine(root, "src")];
        string first = ReleaseGate.SourceId(folders);
        Write("src/Sample.Core/obj/x.json", "x");
        Write("src/Sample.Core/Code.cs", File.ReadAllText(Path.Combine(root, "src/Sample.Core/Code.cs")).Replace("\n", "\r\n", StringComparison.Ordinal));
        Assert.AreEqual(first, ReleaseGate.SourceId(folders));
        Write("src/Sample.Core/Code.cs", "class C { }");
        Assert.AreNotEqual(first, ReleaseGate.SourceId(folders));
    }

    private bool Analyze() => ModuleGate.Analyze(root, Path.Combine(root, "production.json"), Run);

    private ModuleCoverage[] Modules()
    {
        using var report = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Run, "module-coverage.json")));
        return report.RootElement.GetProperty("modules").Deserialize<ModuleCoverage[]>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
    }

    private void Report(string name, params (string Module, string Class, int Line, int Hits, string? Branches)[] lines) =>
        Write($"run/{name}.cobertura.xml", "<coverage><packages>" + string.Concat(lines.Select(line =>
            $"<package name=\"{line.Module}\"><classes><class name=\"{line.Class.Replace("<", "&lt;", StringComparison.Ordinal)}\" filename=\"{Path.Combine(root, "src", line.Module, "Code.cs")}\"><lines>"
            + $"<line number=\"{line.Line}\" hits=\"{line.Hits}\" {(line.Branches == null ? "" : $"condition-coverage=\"{line.Branches}\"")} /></lines></class></classes></package>")) + "</packages></coverage>");

    private static Dictionary<string, string> Package() => new(StringComparer.Ordinal)
    {
        ["extension.vsixmanifest"] = Manifest, ["icon.png"] = "x", ["LICENSE.txt"] = "x", ["Host/Sample.Host.dll"] = "built in /Users/other", ["TalosStep.Sample.dll"] = "x", ["%5BContent_Types%5D.xml"] = "<Types />",
    };

    private IReadOnlyList<string> Check(Dictionary<string, string> files)
    {
        string path = Path.Combine(root, "sample.vsix");
        using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
            foreach (var (name, text) in files)
            {
                using var writer = new StreamWriter(archive.CreateEntry(name).Open());
                writer.Write(text);
            }
        return VsixAudit.Check(path, root);
    }

    private string Write(string name, string text)
    {
        string path = Path.Combine(root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private static (int Exit, string Output) Tool(params string[] arguments)
    {
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, UseShellExecute = false };
        start.ArgumentList.Add(typeof(ReleaseGate).Assembly.Location);
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output);
    }
}
