using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace TalosStep.Tests;

/// <summary>Checks the list of settings against the type that holds them, so that a new setting cannot be forgotten.</summary>
[TestClass]
public sealed class SettingFieldsTests
{
    private static Settings With(SettingField field, object value) => Settings.Read(JsonSerializer.Serialize(new Dictionary<string, object> { [field.Name] = value }), _ => null);

    [TestMethod]
    public void All_ListsEveryPropertyOnceWithItsOwnReader()
    {
        var properties = typeof(Settings).GetProperties().Select(p => JsonNamingPolicy.CamelCase.ConvertName(p.Name)).Order(StringComparer.Ordinal).ToArray();
        CollectionAssert.AreEqual(properties, SettingFields.All.Select(f => f.Name).Order(StringComparer.Ordinal).ToArray());
        var defaults = new Settings();
        foreach (var field in SettingFields.All)
            Assert.AreEqual(typeof(Settings).GetProperties().Single(p => p.Name.Equals(field.Name, StringComparison.OrdinalIgnoreCase)).GetValue(defaults), field.Value(defaults), field.Name);
    }

    [TestMethod]
    public void Variable_OfEverySetting_IsTheOneThatIsRead()
    {
        foreach (var field in SettingFields.All)
        {
            object expected = field.Kind switch { SettingKind.Flag => !(bool)field.Value(new Settings())!, SettingKind.Choice => Recording.Always, SettingKind.Milliseconds or SettingKind.Count => 7, _ => "text" };
            var read = Settings.Read(null, name => name == field.Variable ? expected.ToString() : null);
            Assert.AreEqual(expected, field.Value(read), field.Variable);
        }
    }

    [TestMethod]
    public void Accepts_EveryNumber_HasTheDocumentedEdges()
    {
        var numbers = SettingFields.All.Where(f => f.Kind is SettingKind.Milliseconds or SettingKind.Count).ToArray();
        Assert.AreEqual(7, numbers.Length);
        foreach (var field in numbers)
        {
            Assert.IsTrue(field.Accepts(With(field, field.Minimum)) && field.Accepts(With(field, field.Maximum)), field.Name);
            Assert.IsFalse(field.Accepts(With(field, field.Minimum - 1)) || field.Accepts(With(field, field.Maximum + 1)), field.Name);
        }
        CollectionAssert.AreEqual(new[] { 86400000, 86400000, 86400000, 200, 30, 64, 86400000 }, numbers.Select(f => f.Maximum).ToArray());
    }

    [TestMethod]
    public void Accepts_TextsAndChoices_FollowTheRulesOfBuild()
    {
        string file = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".exe");
        File.WriteAllText(file, "");
        try
        {
            Assert.IsTrue(SettingFields.Application.Accepts(new() { Application = file }));
            foreach (string? path in new[] { null, " ", "relative.exe", Path.ChangeExtension(file, ".dll"), file + ".exe" })
                Assert.IsFalse(SettingFields.Application.Accepts(new() { Application = path }), path);
        }
        finally { File.Delete(file); }
        Assert.IsTrue(SettingFields.MainWindow.Accepts(new() { MainWindow = "Title" }));
        Assert.IsFalse(SettingFields.MainWindow.Accepts(new() { MainWindow = " " }));
        Assert.IsTrue(SettingFields.EvidenceDirectory.Accepts(new()));
        Assert.IsFalse(SettingFields.EvidenceDirectory.Accepts(new() { EvidenceDirectory = "evidence" }));
        Assert.IsTrue(SettingFields.Video.Accepts(new() { Video = Recording.Always }));
        Assert.IsFalse(SettingFields.Video.Accepts(new() { Video = (Recording)9 }));
        Assert.IsTrue(new[] { SettingFields.ReadyControl, SettingFields.ScreenshotOnFailure, SettingFields.EvidenceRequired }.All(f => f.Accepts(new())));
    }

    [TestMethod]
    public void Validate_WithSeveralProblems_KeepsTheMessageOfEarlierVersions()
    {
        var wrong = new Settings { OpenTimeoutMs = 0, StepTimeoutMs = 0, AttemptTimeoutMs = 0, PollMs = 201, QueueCapacity = 65, FinalizationTimeoutMs = -1, FramesPerSecond = 31, EvidenceDirectory = "x" };
        const string limits = "openTimeoutMs, stepTimeoutMs, attemptTimeoutMs, pollMs, queueCapacity, finalizationTimeoutMs, video, evidenceDirectory";
        Assert.AreEqual("Invalid settings: application, mainWindow, " + limits, Assert.ThrowsExactly<ArgumentException>(() => wrong.Validate(false, false)).Message);
        Assert.AreEqual("Invalid settings: mainWindow, " + limits, Assert.ThrowsExactly<ArgumentException>(() => wrong.Validate(true, false)).Message);
        Assert.AreEqual("Invalid settings: " + limits, Assert.ThrowsExactly<ArgumentException>(() => wrong.Validate(false, true)).Message);
        Assert.AreEqual("Invalid settings: application", Assert.ThrowsExactly<ArgumentException>(() => new Settings { Application = "x" }.Validate(false, true)).Message);
        new Settings().Validate(false, true);
    }
}
