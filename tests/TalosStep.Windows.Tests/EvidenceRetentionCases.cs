using System.IO;
using System.Text;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Core;
using TalosStep.Gherkin;
using TalosStep.Lifecycle;

namespace TalosStep.Integration;

/// <summary>The steps of EvidenceRetention.feature. They run the real demo application, a real recording and a real failing cleanup command.</summary>
public sealed partial class EvidenceRetentionFeatureTests
{
    private sealed class World
    {
        public bool VideoOnFailure { get; set; }
        public string Folder { get; } = Directory.CreateTempSubdirectory("Talos-evidence-").FullName;
        // The private folder name stands for a protected value: it is part of the text typed into the masked field.
        public string Secret { get; } = "Secret-" + Guid.NewGuid().ToString("N");
        public string File => Path.Combine(Folder, Secret, "input.xml");
        public bool Validated { get; set; }
        public RunResult? Result { get; set; }
        public string AttemptFolder => Path.GetDirectoryName(Result!.Manifest)!;
    }

    protected override async Task RunCaseAsync(string file, string id)
    {
        var world = new World();
        try
        {
            var steps = new Bindings<World>()
                .Define("video is retained on failure", (w, _) => w.VideoOnFailure = true)
                .Define("document validation succeeds", (w, _) => w.Validated = true)
                .DefineAsync("an after-exit command fails", async (w, _, token) =>
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(w.File)!);
                    await System.IO.File.WriteAllTextAsync(w.File, "<Demo id=\"1\" />", token);
                    var lifecycle = ApplicationLifecycle.Configure().AfterExit(after => after.Run(Fixture.Helper, "exit", "7")).Build();
                    var suite = Talos.Configure().Application(Fixture.Demo).MainWindow("XML Validator").ReadyWhen("#XmlPath")
                        .WithLifecycle(lifecycle)
                        .Evidence(e =>
                        {
                            e.Directory(Fixture.Evidence).Mask("XmlPath");
                            if (w.VideoOnFailure) e.VideoOnFailure();
                        }).Build();
                    var plan = suite.BusinessCase(id);
                    if (w.Validated)
                    {
                        plan.Act(new("Given", "Select the file"), ui => ui.Fill("#XmlPath", w.File));
                        plan.Act(new("When", "Validate the file"), ui => ui.Click("#Validate"));
                        plan.Check(new("Then", "See the success message"), ui => ui.ShouldDisplay("XML validated"));
                    }
                    w.Result = await plan.TryRunAsync(token);
                })
                .Define("the attempt fails", (w, _) =>
                {
                    Assert.AreEqual(Outcome.Failed, w.Result!.Status);
                    Assert.AreEqual("CommandFailed (exit code 7).", w.Result.Error!.Message);
                    Assert.IsTrue(w.Result.Steps.Count >= 3 && w.Result.Steps.All(s => s.State == "Passed"), "Every on-screen step passed.");
                })
                .Define("the recording is retained", (w, _) =>
                {
                    string video = Path.Combine(w.AttemptFolder, "recording.mp4");
                    var bytes = System.IO.File.ReadAllBytes(video);
                    Assert.IsTrue(bytes.Length > 1000);
                    Assert.AreEqual("ftyp", Encoding.ASCII.GetString(bytes, 4, 4));
                    using var manifest = JsonDocument.Parse(System.IO.File.ReadAllBytes(w.Result!.Manifest!));
                    Assert.AreEqual("Retained", manifest.RootElement.GetProperty("video").GetProperty("state").GetString());
                    Assert.AreEqual("recording.mp4", manifest.RootElement.GetProperty("video").GetProperty("file").GetString());
                    TestContext.AddResultFile(video);
                })
                .Define("no protected value appears in the evidence", (w, _) =>
                {
                    var forbidden = new[] { w.Secret, w.File, Path.GetDirectoryName(w.File)! };
                    foreach (string path in Directory.GetFiles(w.AttemptFolder, "*", SearchOption.AllDirectories))
                    {
                        var content = System.IO.File.ReadAllBytes(path);
                        foreach (string value in forbidden)
                        {
                            Assert.IsFalse(content.AsSpan().IndexOf(Encoding.UTF8.GetBytes(value)) >= 0, "A protected value is in " + Path.GetFileName(path));
                            Assert.IsFalse(content.AsSpan().IndexOf(Encoding.Unicode.GetBytes(value)) >= 0, "A protected value is in " + Path.GetFileName(path));
                        }
                    }
                    var visible = w.Result!.Error!.ToString() + string.Join("|", w.Result.Warnings) + string.Join("|", w.Result.Steps.Select(s => s.Selector));
                    foreach (string value in forbidden) Assert.IsFalse(visible.Contains(value, StringComparison.Ordinal));
                });
            await steps.Bind(Load(file, id)).RunAsync(world, TestContext.CancellationToken);
        }
        finally
        {
            Directory.Delete(world.Folder, true);
        }
    }
}
