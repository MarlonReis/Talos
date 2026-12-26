using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Core;
using TalosStep.MSTest;

namespace TalosStep.Tests;

/// <summary>Checks the package that connects feature files and evidence to MSTest.</summary>
[TestClass]
public sealed class MsTestAdapterTests
{
    private sealed class RecordingContext : TestContext
    {
        public List<string> Attached { get; } = [];
        public override IDictionary<string, object?> Properties { get; } = new Dictionary<string, object?>();
        public override void AddResultFile(string fileName) => Attached.Add(fileName);
        public override void DisplayMessage(MessageLevel messageLevel, string message) { }
        public override void Write(string? message) { }
        public override void Write(string format, params object?[] args) { }
        public override void WriteLine(string? message) { }
        public override void WriteLine(string format, params object?[] args) { }
    }

    private sealed class ProbeSuite : FeatureSuite
    {
        public (string File, string Id)? Seen { get; private set; }

        protected override Task RunCaseAsync(string file, string id)
        {
            Seen = (Load(file, id).Origin.File, Load(file, id).Id);
            return Task.CompletedTask;
        }

        public Task Run(string file, string id) => RunCaseAsync(file, id);
    }

    private static RunResult ResultOf(string? manifest) => new(new AttemptId("run", "case", 1), Outcome.Passed, [], manifest, null, []);

    [TestMethod]
    public async Task Load_ACaseOfAFeatureNextToTheAssembly_IsFoundByFileAndId()
    {
        var context = new RecordingContext();
        var suite = new ProbeSuite { TestContext = context };
        await Expect.SucceedsAsync(() => suite.Run("XmlValidation.feature", "XML-003"));
        Assert.AreEqual(("XmlValidation.feature", "XML-003"), suite.Seen);
        Assert.AreSame(context, suite.TestContext);
    }

    [TestMethod]
    public void Load_AMissingFileOrAnUnknownId_Fails()
    {
        Assert.ThrowsExactly<FileNotFoundException>(() => { new ProbeSuite().Run("Absent.feature", "XML-003"); });
        Assert.ThrowsExactly<InvalidOperationException>(() => { new ProbeSuite().Run("XmlValidation.feature", "XML-999"); });
    }

    [TestMethod]
    public void Attach_ListedFiles_AttachesOnlyTheOnesThatExistAreInTheFolderAndHaveTheRightContent()
    {
        string folder = Directory.CreateTempSubdirectory("Talos-attach-").FullName;
        string outside = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json");
        try
        {
            byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
            byte[] video = [0, 0, 0, 24, .. "ftypisom"u8, 0];
            File.WriteAllText(outside, "{}");
            var files = new Dictionary<string, byte[]>
            {
                ["good.png"] = [.. png, 1], ["short.png"] = png, ["other.png"] = [.. new byte[9]], ["real.mp4"] = video, ["short.mp4"] = video[..12],
                ["fake.mp4"] = new byte[20], ["steps.jsonl"] = "{}\n[1]\n"u8.ToArray(), ["broken.jsonl"] = "{}\n{"u8.ToArray(), ["notes.txt"] = "x"u8.ToArray()
            };
            foreach (var (name, bytes) in files) File.WriteAllBytes(Path.Combine(folder, name), bytes);
            string manifest = Path.Combine(folder, "manifest.json");
            string[] listed = [.. files.Keys, "missing.png", "good.png", "manifest.json", "../" + Path.GetFileName(outside)];
            File.WriteAllText(manifest, System.Text.Json.JsonSerializer.Serialize(new { files = listed.Cast<object>().Append(5) }));
            var context = new RecordingContext();
            var attached = Expect.Succeeds(() => MsTestEvidence.Attach(context, ResultOf(manifest)));
            CollectionAssert.AreEqual(new[] { "manifest.json", "good.png", "real.mp4", "steps.jsonl" }, attached.Select(Path.GetFileName).ToArray());
            CollectionAssert.AreEqual(attached.ToArray(), context.Attached);
        }
        finally
        {
            Directory.Delete(folder, true);
            File.Delete(outside);
        }
    }

    [TestMethod]
    [DataRow(null, 0)]
    [DataRow("{", 0)]
    [DataRow("{}", 1)]
    [DataRow("{\"files\":5}", 1)]
    public void ValidFiles_AManifestThatIsMissingBrokenOrWithoutAList_NeverFails(string? content, int expected)
    {
        string folder = Directory.CreateTempSubdirectory("Talos-attach-").FullName;
        try
        {
            string manifest = Path.Combine(folder, "manifest.json");
            Assert.AreEqual(0, Expect.Succeeds(() => MsTestEvidence.ValidFiles(ResultOf(null))).Count);
            if (content != null) File.WriteAllText(manifest, content);
            Assert.AreEqual(expected, Expect.Succeeds(() => MsTestEvidence.ValidFiles(ResultOf(manifest))).Count);
        }
        finally { Directory.Delete(folder, true); }
    }

    [TestMethod]
    public void Packages_OnlyTheMsTestOne_ReferencesTheTestFramework()
    {
        Assert.IsTrue(References(typeof(FeatureSuite).Assembly).Any(IsTestFramework));
        foreach (var assembly in new[] { typeof(AttemptId).Assembly, typeof(TalosStep.Gherkin.FeatureReader).Assembly, typeof(Talos).Assembly })
            Assert.IsFalse(References(assembly).Any(IsTestFramework), assembly.GetName().Name);
    }

    private static IEnumerable<string> References(Assembly assembly) => assembly.GetReferencedAssemblies().Select(name => name.Name!);
    private static bool IsTestFramework(string name) => name.StartsWith("MSTest", StringComparison.Ordinal) || name.StartsWith("Microsoft.VisualStudio.TestPlatform", StringComparison.Ordinal);
}
