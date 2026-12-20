using System.Text.Json.Nodes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Mutation;

namespace TalosStep.Tests;

[TestClass]
public sealed class MutationDashboardReportTests
{
    private const string Source = "class A\n{\n    bool B(int n) => n > 0;\r\n}\n";

    private static string Result(string id, string file, int line, string outcome, string? killer) =>
        $$"""{"mutantId":"{{id}}","sourceFile":"{{file}}","line":{{line}},"operatorName":"ReplaceOperator","outcome":"{{outcome}}","killingTest":{{(killer == null ? "null" : "\"" + killer + "\"")}},"durationMs":12,"alteration":"> -> >="}""";

    private static string Summary(bool partial, params string[] results) =>
        $$"""{"partial":{{(partial ? "true" : "false")}},"results":[{{string.Join(",", results)}}]}""";

    private static JsonObject Build(string summary) => DashboardReport.Build(summary, _ => Source);

    [TestMethod]
    [DataRow("Killed", "Killed")]
    [DataRow("Survived", "Survived")]
    [DataRow("EquivalentSuspected", "Survived")]
    [DataRow("NoCoverage", "NoCoverage")]
    [DataRow("Timeout", "Timeout")]
    [DataRow("Invalid", "CompileError")]
    [DataRow("InfrastructureError", "RuntimeError")]
    public void Status_EveryOutcome_HasOneStateOfTheSchema(string outcome, string status) =>
        Assert.AreEqual(status, DashboardReport.Status(outcome));

    [TestMethod]
    public void Status_AnUnknownOutcome_IsRejected() =>
        Assert.ThrowsExactly<InvalidDataException>(() => DashboardReport.Status("Pending"));

    [TestMethod]
    public void Build_ACompleteCampaign_GroupsMutantsByFileAndKeepsEveryFact()
    {
        var report = Build(Summary(false, Result("m1", "src/A.cs", 3, "Killed", "T.One"), Result("m2", "src/A.cs", 3, "EquivalentSuspected", null),
            Result("m3", "src/B.cs", 1, "Survived", null)));
        Assert.AreEqual("2", report["schemaVersion"]!.GetValue<string>());
        var files = report["files"]!.AsObject();
        CollectionAssert.AreEqual(new[] { "src/A.cs", "src/B.cs" }, files.Select(f => f.Key).ToArray());
        var file = files["src/A.cs"]!;
        Assert.AreEqual("cs", file["language"]!.GetValue<string>());
        Assert.AreEqual(Source, file["source"]!.GetValue<string>());
        var mutants = file["mutants"]!.AsArray();
        Assert.AreEqual(2, mutants.Count);
        var killed = mutants[0]!;
        Assert.AreEqual("m1", killed["id"]!.GetValue<string>());
        Assert.AreEqual("ReplaceOperator", killed["mutatorName"]!.GetValue<string>());
        Assert.AreEqual("Killed", killed["status"]!.GetValue<string>());
        Assert.AreEqual("T.One", killed["killedBy"]![0]!.GetValue<string>());
        Assert.AreEqual(12, killed["duration"]!.GetValue<long>());
        Assert.AreEqual(3, killed["location"]!["start"]!["line"]!.GetValue<int>());
        Assert.AreEqual(1, killed["location"]!["start"]!["column"]!.GetValue<int>());
        Assert.AreEqual(28, killed["location"]!["end"]!["column"]!.GetValue<int>(), "The line ends after its last character, without the carriage return.");
        var equivalent = mutants[1]!;
        Assert.AreEqual("Survived", equivalent["status"]!.GetValue<string>());
        Assert.AreEqual("EquivalentSuspected", equivalent["statusReason"]!.GetValue<string>());
        Assert.AreEqual("> -> >= (suspected equivalent)", equivalent["description"]!.GetValue<string>());
        Assert.IsNull(equivalent["killedBy"], "Only a killed mutant names a test.");
    }

    [TestMethod]
    public void Build_APartialCampaign_IsRejected() =>
        Assert.ThrowsExactly<InvalidDataException>(() => Build(Summary(true, Result("m1", "src/A.cs", 1, "Killed", "T"))));

    [TestMethod]
    [DataRow(0)]
    [DataRow(6)]
    public void Build_ALineOutsideTheFile_IsRejected(int line) =>
        Assert.ThrowsExactly<InvalidDataException>(() => Build(Summary(false, Result("m1", "src/A.cs", line, "Killed", "T"))));

    [TestMethod]
    public void Run_WritesTheReportFromTheSummaryAndTheRepositoryFiles()
    {
        string folder = Directory.CreateTempSubdirectory("talos-dashboard-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(folder, "src"));
            File.WriteAllText(Path.Combine(folder, "src/A.cs"), Source);
            string summary = Path.Combine(folder, "summary.json");
            File.WriteAllText(summary, Summary(false, Result("m1", "src/A.cs", 1, "Killed", "T")));
            string output = Path.Combine(folder, "report.json");
            Assert.AreEqual(0, DashboardReport.Run(output, summary, folder));
            var report = JsonNode.Parse(File.ReadAllText(output))!;
            Assert.AreEqual("Killed", report["files"]!["src/A.cs"]!["mutants"]![0]!["status"]!.GetValue<string>());
        }
        finally { Directory.Delete(folder, true); }
    }
}
