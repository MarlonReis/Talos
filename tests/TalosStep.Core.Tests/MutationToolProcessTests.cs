using System.Diagnostics;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace TalosStep.Tests;

/// <summary>Runs the mutation tool itself as a process, so exit codes, refusals and messages are checked as a user would see them.</summary>
[TestClass]
public sealed class MutationToolProcessTests
{
    private static string Root()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder != null && !File.Exists(Path.Combine(folder.FullName, "TalosStep.slnx"))) folder = folder.Parent;
        return folder!.FullName;
    }

    private static string Tool() => Path.Combine(Root(), "tools", "TalosStep.Mutation", "bin", "Release", "net10.0", "TalosStep.Mutation.dll");

    private static (int Exit, string Output) Run(string[] arguments, Dictionary<string, string?>? environment = null)
    {
        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = Root(), RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        start.ArgumentList.Add(Tool());
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        start.Environment.Remove("TALOSSTEP_MUTATION_ACTIVE");
        start.Environment.Remove("TALOSSTEP_ISOLATED_AGENT");
        foreach (var pair in environment ?? []) { if (pair.Value == null) start.Environment.Remove(pair.Key); else start.Environment[pair.Key] = pair.Value; }
        using var process = Process.Start(start)!;
        string output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        Assert.IsTrue(process.WaitForExit(240000), "The tool did not finish.");
        return (process.ExitCode, output);
    }

    private static string Folder() => Path.Combine(Path.GetTempPath(), "talos-mut-" + Guid.NewGuid().ToString("N"));

    [TestMethod]
    public void Demo_RunsTheSurvivorThenKillCycleAndExitsZero()
    {
        string folder = Folder();
        try
        {
            var (exit, output) = Run(["demo", folder]);
            Assert.AreEqual(0, exit, output);
            StringAssert.Contains(output, "-> Survived");
            StringAssert.Contains(output, "-> Killed by RejectsZero");
            StringAssert.Contains(output, "Campaign passes without the test: False. With the test: True.");
            StringAssert.Contains(File.ReadAllText(Path.Combine(folder, "boundary-demo.json")), "\"scope\": \"Synthetic example only\"");
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [TestMethod]
    public void Campaign_ForTheDesktopScopeWithoutTheFlag_RefusesBeforeBuildingAnything()
    {
        string folder = Folder();
        try
        {
            var (exit, output) = Run(["campaign", folder, "1", "--scope", "full"]);
            Assert.AreNotEqual(0, exit);
            StringAssert.Contains(output, "Use an isolated disposable Windows test desktop for mutation testing.");
            Assert.IsFalse(Directory.Exists(Path.Combine(folder, "trials")), "No trial may start.");
            // The refusal comes before any module is read, so nothing was listed or written and no change was reported as dropped.
            Assert.IsFalse(File.Exists(Path.Combine(folder, "mutants.json")), "The inventory must not be built first.");
            Assert.IsFalse(output.Contains("Dropped", StringComparison.Ordinal));
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [TestMethod]
    public void Campaign_InsideAnotherCampaign_Refuses()
    {
        string folder = Folder();
        try
        {
            var (exit, output) = Run(["campaign", folder, "1", "--scope", "portable"], new() { ["TALOSSTEP_MUTATION_ACTIVE"] = "1" });
            Assert.AreNotEqual(0, exit);
            StringAssert.Contains(output, "A mutation campaign cannot start inside a mutation trial.");
            Assert.IsFalse(Directory.Exists(Path.Combine(folder, "trials")));
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [TestMethod]
    public void Campaign_WithAnUnknownScope_Refuses()
    {
        string folder = Folder();
        try
        {
            var (exit, output) = Run(["campaign", folder, "1", "--scope", "everything"]);
            Assert.AreNotEqual(0, exit);
            StringAssert.Contains(output, "Unknown scope. Use portable or full.");
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [TestMethod]
    public void Campaign_ResumedWithNothingSaved_Refuses()
    {
        string folder = Folder();
        try
        {
            var (exit, output) = Run(["campaign", folder, "--scope", "portable", "--resume"]);
            Assert.AreNotEqual(0, exit);
            StringAssert.Contains(output, "There is no saved progress to resume in this folder.");
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [TestMethod]
    public void Campaign_WithTooFewArguments_PrintsTheUsage()
    {
        var (exit, output) = Run(["campaign"]);
        Assert.AreNotEqual(0, exit);
        StringAssert.Contains(output, "inventory|probes|campaign|demo|self-check <output-directory>");
        StringAssert.Contains(output, "--scope portable|full");
    }

    [TestMethod]
    public void Inventory_ForThePortableScope_WritesOnlyPortableModulesWithTheRulesVersion()
    {
        string folder = Folder();
        try
        {
            var (exit, output) = Run(["inventory", folder, "--scope", "portable"]);
            Assert.AreEqual(0, exit, output);
            using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(Path.Combine(folder, "mutants.json")));
            var root = document.RootElement;
            Assert.AreEqual(4, root.GetProperty("catalogVersion").GetInt32());
            var modules = root.GetProperty("mutants").EnumerateArray().Select(m => m.GetProperty("module").GetString()).Distinct().Order().ToArray();
            CollectionAssert.AreEqual(new[] { "TalosStep.Core", "TalosStep.Gherkin", "TalosStep.MSTest" }, modules);
            Assert.IsTrue(root.GetProperty("rules").GetArrayLength() >= 7);
            var first = root.GetProperty("mutants")[0];
            foreach (string field in new[] { "id", "file", "line", "operator", "module", "alteration" })
                Assert.IsTrue(first.TryGetProperty(field, out _), "Missing " + field);
            // Changes that were left out are listed, never silently removed.
            using var left = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(Path.Combine(folder, "not-generated.json")));
            Assert.AreEqual(4, left.RootElement.GetProperty("catalogVersion").GetInt32());
            Assert.AreEqual(System.Text.Json.JsonValueKind.Array, left.RootElement.GetProperty("changes").ValueKind);
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [TestMethod]
    public void Inventory_AgainstAnEarlierCatalogThatIsLarger_RequiresAWrittenReason()
    {
        string folder = Folder();
        string earlier = Path.Combine(Path.GetTempPath(), "talos-earlier-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var inflated = Enumerable.Range(0, 5000).Select(i => new { id = "id" + i, file = "src/TalosStep.Core/X.cs", line = 1, @operator = "FlipBoolean", module = "TalosStep.Core", alteration = "a -> b" });
            File.WriteAllText(earlier, System.Text.Json.JsonSerializer.Serialize(new { catalogVersion = 4, rules = Array.Empty<string>(), mutants = inflated }));
            var (exit, output) = Run(["inventory", folder, "--scope", "portable", "--previous", earlier]);
            Assert.AreNotEqual(0, exit);
            StringAssert.Contains(output, "The catalog shrank from 5000 to ");
            StringAssert.Contains(output, "State the reason in the justification file.");
        }
        finally
        {
            File.Delete(earlier);
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }

    [TestMethod]
    public void Inventory_AgainstAnEarlierCatalogWithAReason_PassesAndReportsTheChange()
    {
        string folder = Folder();
        string earlier = Path.Combine(Path.GetTempPath(), "talos-earlier-" + Guid.NewGuid().ToString("N") + ".json");
        string reason = Path.Combine(Path.GetTempPath(), "talos-reason-" + Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            var inflated = Enumerable.Range(0, 300).Select(i => new { id = "id" + i, file = "src/TalosStep.Core/X.cs", line = 1, @operator = "FlipBoolean", module = "TalosStep.Core", alteration = "a -> b" });
            File.WriteAllText(earlier, System.Text.Json.JsonSerializer.Serialize(new { catalogVersion = 2, rules = Array.Empty<string>(), mutants = inflated }));
            File.WriteAllText(reason, "Test fixture: the earlier catalog is synthetic.");
            var (exit, output) = Run(["inventory", folder, "--scope", "portable", "--previous", earlier, "--justification", reason]);
            Assert.AreEqual(0, exit, output);
            StringAssert.Contains(output, "Catalog: 300 -> ");
            StringAssert.Contains(output, "Same rules: False.");
        }
        finally
        {
            File.Delete(earlier);
            File.Delete(reason);
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }
}
