using System.IO;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Core;
using TalosStep.Lifecycle;
using TalosStep.Tests;

namespace TalosStep.Integration;

[TestClass]
public sealed class SettingsTests
{
    private static readonly string[] Keys =
    [
        "APPLICATION", "MAIN_WINDOW", "READY_CONTROL", "OPEN_TIMEOUT_MS", "STEP_TIMEOUT_MS", "ATTEMPT_TIMEOUT_MS", "POLL_MS",
        "EVIDENCE_DIRECTORY", "VIDEO", "SCREENSHOT_ON_FAILURE", "EVIDENCE_REQUIRED", "QUEUE_CAPACITY", "FINALIZATION_TIMEOUT_MS",
        "FRAMES_PER_SECOND"
    ];

    /// <summary>Clears every TALOSSTEP_ setting for the test and restores the previous values afterward.</summary>
    private sealed class Environment_ : IDisposable
    {
        private readonly Dictionary<string, string?> _saved = Keys.ToDictionary(k => k, k => Environment.GetEnvironmentVariable("TALOSSTEP_" + k));
        public Environment_()
        {
            foreach (var key in Keys) Environment.SetEnvironmentVariable("TALOSSTEP_" + key, null);
        }
        public Environment_ Set(string key, string value)
        {
            Environment.SetEnvironmentVariable("TALOSSTEP_" + key, value);
            return this;
        }
        public void Dispose()
        {
            foreach (var pair in _saved) Environment.SetEnvironmentVariable("TALOSSTEP_" + pair.Key, pair.Value);
        }
    }

    private static string Write(string json)
    {
        string path = Path.Combine(Path.GetTempPath(), "talos-settings-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, json);
        return path;
    }

    private static Settings Valid => new() { Application = Fixture.Demo, MainWindow = "Window" };

    private static void Accepted(Settings settings, bool attach, bool injected) => Expect.Succeeds(() =>
    {
        settings.Validate(attach, injected);
        return true;
    });

    private static void Invalid(Settings settings, string names, bool attach = false, bool injected = false)
    {
        var failure = Assert.ThrowsExactly<ArgumentException>(() => settings.Validate(attach, injected));
        Assert.AreEqual("Invalid settings: " + names, failure.Message);
    }

    // ---- Reading -----------------------------------------------------------------------------

    [TestMethod]
    public void DefaultsApplyWhenNoFileExists()
    {
        using var env = new Environment_();
        var settings = Settings.Read(Path.Combine(Path.GetTempPath(), "talos-missing-" + Guid.NewGuid().ToString("N") + ".json"));
        Assert.IsNull(settings.Application);
        Assert.AreEqual(30000, settings.OpenTimeoutMs);
        Assert.AreEqual(10000, settings.StepTimeoutMs);
        Assert.AreEqual(120000, settings.AttemptTimeoutMs);
        Assert.AreEqual(150, settings.PollMs);
        Assert.IsFalse(settings.ScreenshotOnFailure);
        Assert.AreEqual(Recording.Off, settings.Video);
        Assert.IsTrue(settings.EvidenceRequired);
        Assert.AreEqual(4, settings.FramesPerSecond);
        Assert.AreEqual(8, settings.QueueCapacity);
        Assert.AreEqual(30000, settings.FinalizationTimeoutMs);
        Assert.IsTrue(Path.IsPathFullyQualified(settings.EvidenceDirectory));
    }

    [TestMethod]
    public void AFileInTheWorkingDirectoryIsUsedWhenNoPathIsGiven()
    {
        using var env = new Environment_();
        string path = Path.GetFullPath("talosstep.json");
        Assert.IsFalse(File.Exists(path), "The test must not overwrite a real configuration file.");
        File.WriteAllText(path, "{\"pollMs\":77}");
        try { Assert.AreEqual(77, Settings.Read(null).PollMs); }
        finally { File.Delete(path); }
        Assert.AreEqual(150, Settings.Read(null).PollMs);
    }

    [TestMethod]
    public void EveryFileFieldIsReadWithCamelCaseNames()
    {
        using var env = new Environment_();
        string path = Write("""
            {"application":"C:\\a.exe","mainWindow":"W","readyControl":"#R","openTimeoutMs":1,"stepTimeoutMs":2,"attemptTimeoutMs":3,
             "pollMs":4,"screenshotOnFailure":true,"video":"OnFailure","evidenceRequired":false,"evidenceDirectory":"C:\\e",
             "framesPerSecond":5,"queueCapacity":6,"finalizationTimeoutMs":7}
            """);
        try
        {
            var s = Settings.Read(path);
            Assert.AreEqual((@"C:\a.exe", "W", "#R"), (s.Application, s.MainWindow, s.ReadyControl));
            Assert.AreEqual((1, 2, 3, 4), (s.OpenTimeoutMs, s.StepTimeoutMs, s.AttemptTimeoutMs, s.PollMs));
            Assert.AreEqual((true, Recording.OnFailure, false, @"C:\e"), (s.ScreenshotOnFailure, s.Video, s.EvidenceRequired, s.EvidenceDirectory));
            Assert.AreEqual((5, 6, 7), (s.FramesPerSecond, s.QueueCapacity, s.FinalizationTimeoutMs));
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    [DataRow("null")]
    public void ANullDocumentIsRejected(string json)
    {
        using var env = new Environment_();
        string path = Write(json);
        try
        {
            var failure = Assert.ThrowsExactly<InvalidDataException>(() => Settings.Read(path));
            Assert.AreEqual("Settings cannot be null.", failure.Message);
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    [DataRow("{\"unknown\":1}")]
    [DataRow("{\"video\":\"Sometimes\"}")]
    [DataRow("{\"video\":1}")]
    [DataRow("{\"pollMs\":\"fast\"}")]
    [DataRow("{broken")]
    public void MalformedFilesAreRejected(string json)
    {
        using var env = new Environment_();
        string path = Write(json);
        try { Assert.ThrowsExactly<JsonException>(() => Settings.Read(path)); }
        finally { File.Delete(path); }
    }

    [TestMethod]
    public void EnvironmentValuesOverrideTheFile()
    {
        using var env = new Environment_().Set("APPLICATION", @"C:\env.exe").Set("MAIN_WINDOW", "Env window").Set("READY_CONTROL", "#Env")
            .Set("OPEN_TIMEOUT_MS", "11").Set("STEP_TIMEOUT_MS", "12").Set("ATTEMPT_TIMEOUT_MS", "13").Set("POLL_MS", "14")
            .Set("EVIDENCE_DIRECTORY", @"C:\env-evidence").Set("VIDEO", "always").Set("SCREENSHOT_ON_FAILURE", "true")
            .Set("EVIDENCE_REQUIRED", "false").Set("QUEUE_CAPACITY", "15").Set("FINALIZATION_TIMEOUT_MS", "16").Set("FRAMES_PER_SECOND", "17");
        string path = Write("{\"application\":\"C:\\\\file.exe\",\"mainWindow\":\"File\",\"readyControl\":\"#File\",\"pollMs\":99,\"video\":\"Off\"}");
        try
        {
            var s = Expect.Succeeds(() => Settings.Read(path));
            Assert.AreEqual((@"C:\env.exe", "Env window", "#Env"), (s.Application, s.MainWindow, s.ReadyControl));
            Assert.AreEqual((11, 12, 13, 14), (s.OpenTimeoutMs, s.StepTimeoutMs, s.AttemptTimeoutMs, s.PollMs));
            Assert.AreEqual((@"C:\env-evidence", Recording.Always, true, false), (s.EvidenceDirectory, s.Video, s.ScreenshotOnFailure, s.EvidenceRequired));
            Assert.AreEqual((15, 16, 17), (s.QueueCapacity, s.FinalizationTimeoutMs, s.FramesPerSecond));
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    public void FileValuesSurviveWhenNothingOverridesThem()
    {
        using var env = new Environment_();
        string path = Write("{\"mainWindow\":\"File\",\"video\":\"OnFailure\",\"screenshotOnFailure\":true,\"evidenceRequired\":false}");
        try
        {
            var s = Settings.Read(path);
            Assert.AreEqual("File", s.MainWindow);
            Assert.AreEqual(Recording.OnFailure, s.Video);
            Assert.IsTrue(s.ScreenshotOnFailure);
            Assert.IsFalse(s.EvidenceRequired);
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    [DataRow("OPEN_TIMEOUT_MS", "ten")]
    [DataRow("STEP_TIMEOUT_MS", "1.5")]
    [DataRow("ATTEMPT_TIMEOUT_MS", "")]
    [DataRow("POLL_MS", "99999999999")]
    [DataRow("QUEUE_CAPACITY", "x")]
    [DataRow("FINALIZATION_TIMEOUT_MS", "1e3")]
    [DataRow("FRAMES_PER_SECOND", "four")]
    [DataRow("SCREENSHOT_ON_FAILURE", "yes")]
    [DataRow("EVIDENCE_REQUIRED", "1")]
    [DataRow("VIDEO", "Sometimes")]
    public void InvalidEnvironmentValuesNameTheKey(string key, string value)
    {
        using var env = new Environment_().Set(key, value);
        var failure = Assert.ThrowsExactly<ArgumentException>(() => Settings.Read(Write("{}")));
        Assert.AreEqual("Invalid environment values: " + key, failure.Message);
    }

    [TestMethod]
    public void EveryInvalidEnvironmentValueIsListed()
    {
        using var env = new Environment_().Set("POLL_MS", "x").Set("VIDEO", "y").Set("EVIDENCE_REQUIRED", "z");
        var failure = Assert.ThrowsExactly<ArgumentException>(() => Settings.Read(Write("{}")));
        Assert.AreEqual("Invalid environment values: VIDEO, POLL_MS, EVIDENCE_REQUIRED", failure.Message);
    }

    [TestMethod]
    public void EnvironmentNumbersUseInvariantFormatAndAllowSigns()
    {
        using var env = new Environment_().Set("POLL_MS", "-5").Set("OPEN_TIMEOUT_MS", "+7");
        var s = Settings.Read(Write("{}"));
        Assert.AreEqual(-5, s.PollMs);
        Assert.AreEqual(7, s.OpenTimeoutMs);
    }

    [TestMethod]
    [DataRow("off", Recording.Off)]
    [DataRow("ONFAILURE", Recording.OnFailure)]
    [DataRow("Always", Recording.Always)]
    public void VideoPolicyIgnoresCase(string text, Recording expected)
    {
        using var env = new Environment_().Set("VIDEO", text);
        Assert.AreEqual(expected, Expect.Succeeds(() => Settings.Read(Write("{\"video\":\"Always\"}"))).Video);
    }

    // ---- Validation --------------------------------------------------------------------------

    [TestMethod]
    public void AValidConfigurationPasses()
    {
        Accepted(Valid, false, false);
        Accepted(Valid, true, false);
        Accepted(Valid, false, true);
        Accepted(Valid with { Application = null }, true, false);
        Accepted(Valid with { Application = null }, false, true);
        Accepted(Valid with { MainWindow = null }, false, true);
    }

    [TestMethod]
    public void TheApplicationMustBeAnExistingAbsoluteExecutable()
    {
        Invalid(Valid with { Application = null }, "application");
        Invalid(Valid with { Application = "" }, "application");
        Invalid(Valid with { Application = "  " }, "application");
        Invalid(Valid with { Application = "PayrollDemo.exe" }, "application");
        Invalid(Valid with { Application = Path.ChangeExtension(Fixture.Demo, ".dll") }, "application");
        Invalid(Valid with { Application = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".exe") }, "application");
        Invalid(Valid with { Application = "PayrollDemo.exe" }, "application", attach: true);
        Invalid(Valid with { Application = "PayrollDemo.exe" }, "application", injected: true);
        Invalid(Valid with { Application = "PayrollDemo.exe" }, "application", attach: true, injected: true);
        Invalid(Valid with { Application = null }, "application", attach: false, injected: false);
        Accepted(Valid with { Application = Fixture.Demo.ToUpperInvariant() }, false, false);
    }

    [TestMethod]
    public void TheMainWindowIsRequiredUnlessAnExecutorIsInjected()
    {
        Invalid(Valid with { MainWindow = null }, "mainWindow");
        Invalid(Valid with { MainWindow = " " }, "mainWindow");
        Invalid(Valid with { MainWindow = "" }, "mainWindow", attach: true);
    }

    [TestMethod]
    public void EveryLimitIsCheckedAtBothEdges()
    {
        const int day = 86400000;
        foreach (var (name, apply) in new (string, Func<Settings, int, Settings>)[]
        {
            ("openTimeoutMs", (s, v) => s with { OpenTimeoutMs = v }),
            ("stepTimeoutMs", (s, v) => s with { StepTimeoutMs = v }),
            ("attemptTimeoutMs", (s, v) => s with { AttemptTimeoutMs = v })
        })
        {
            Accepted(apply(Valid, 1), false, false);
            Accepted(apply(Valid, day), false, false);
            Invalid(apply(Valid, 0), name);
            Invalid(apply(Valid, -1), name);
            Invalid(apply(Valid, day + 1), name);
        }
        Accepted(Valid with { PollMs = 1 }, false, false);
        Accepted(Valid with { PollMs = 200 }, false, false);
        Invalid(Valid with { PollMs = 0 }, "pollMs");
        Invalid(Valid with { PollMs = 201 }, "pollMs");
        Accepted(Valid with { QueueCapacity = 1 }, false, false);
        Accepted(Valid with { QueueCapacity = 64 }, false, false);
        Invalid(Valid with { QueueCapacity = 0 }, "queueCapacity");
        Invalid(Valid with { QueueCapacity = 65 }, "queueCapacity");
        Accepted(Valid with { FinalizationTimeoutMs = 1 }, false, false);
        Accepted(Valid with { FinalizationTimeoutMs = day }, false, false);
        Invalid(Valid with { FinalizationTimeoutMs = 0 }, "finalizationTimeoutMs");
        Invalid(Valid with { FinalizationTimeoutMs = day + 1 }, "finalizationTimeoutMs");
        Accepted(Valid with { FramesPerSecond = 1 }, false, false);
        Accepted(Valid with { FramesPerSecond = 30 }, false, false);
        Invalid(Valid with { FramesPerSecond = 0 }, "video");
        Invalid(Valid with { FramesPerSecond = 31 }, "video");
    }

    [TestMethod]
    public void TheVideoPolicyAndEvidenceDirectoryAreChecked()
    {
        Invalid(Valid with { Video = (Recording)7 }, "video");
        Invalid(Valid with { Video = (Recording)(-1) }, "video");
        Invalid(Valid with { EvidenceDirectory = "relative" }, "evidenceDirectory");
        Accepted(Valid with { Video = Recording.Always }, false, false);
    }

    [TestMethod]
    public void AllProblemsAreReportedTogetherInAStableOrder()
    {
        var broken = new Settings
        {
            Application = "x", MainWindow = "", OpenTimeoutMs = 0, StepTimeoutMs = 0, AttemptTimeoutMs = 0, PollMs = 0,
            QueueCapacity = 0, FinalizationTimeoutMs = 0, FramesPerSecond = 0, EvidenceDirectory = "r"
        };
        Invalid(broken, "application, mainWindow, openTimeoutMs, stepTimeoutMs, attemptTimeoutMs, pollMs, queueCapacity, " +
            "finalizationTimeoutMs, video, evidenceDirectory");
    }

    // ---- Evidence builder -----------------------------------------------------------------------

    [TestMethod]
    public void EvidenceOptionsAreAppliedInOrderAndReturnTheBuilder()
    {
        var builder = new EvidenceBuilder(new Settings());
        Assert.AreSame(builder, builder.ScreenshotOnFailure());
        Assert.IsTrue(builder.Options.ScreenshotOnFailure);
        Assert.IsFalse(builder.ScreenshotOnFailure(false).Options.ScreenshotOnFailure);
        Assert.AreEqual(Recording.OnFailure, builder.VideoOnFailure().Options.Video);
        Assert.AreEqual(Recording.Always, builder.AlwaysRecordVideo().Options.Video);
        Assert.AreEqual(Recording.Off, builder.DisableVideo().Options.Video);
        Assert.AreEqual(@"C:\evidence", builder.Directory(@"C:\evidence").Options.EvidenceDirectory);
        Assert.IsFalse(builder.Required(false).Options.EvidenceRequired);
        Assert.IsTrue(builder.Required(true).Options.EvidenceRequired);
        Assert.AreEqual(12, builder.FramesPerSecond(12).Options.FramesPerSecond);
        Assert.AreEqual(5, builder.QueueCapacity(5).Options.QueueCapacity);
        Assert.AreEqual(2500, builder.FinalizeWithin(TimeSpan.FromMilliseconds(2500)).Options.FinalizationTimeoutMs);
        Assert.ThrowsExactly<OverflowException>(() => builder.FinalizeWithin(TimeSpan.FromDays(30)));
    }

    [TestMethod]
    public void MaskedIdsAreTrimmedDeduplicatedAndValidated()
    {
        var builder = new EvidenceBuilder(new Settings());
        Assert.AreSame(builder, builder.Mask("#XmlPath", "XmlPath", "Other"));
        CollectionAssert.AreEquivalent(new[] { "XmlPath", "Other" }, builder.Protected.ToArray());
        Assert.ThrowsExactly<ArgumentException>(() => builder.Mask(" "));
        Assert.ThrowsExactly<ArgumentNullException>(() => builder.Mask((string)null!));
        Assert.AreEqual(2, builder.Protected.Count);
        Assert.IsTrue(builder.Protected.Contains("xmlpath") == false, "Masks are case-sensitive.");
    }

    // ---- Suite builder ---------------------------------------------------------------------------

    private sealed class Quiet : IPlanExecutor
    {
        public Task<RunResult> ExecuteAsync(AttemptId id, IReadOnlyList<Command> commands, CancellationToken token) =>
            Task.FromResult(new RunResult(id, Outcome.Passed, [], null, null, []));
    }

    [TestMethod]
    public void AMissingConfigurationFileIsReportedBeforeAnythingElse()
    {
        string missing = Path.Combine(Path.GetTempPath(), "talos-none-" + Guid.NewGuid().ToString("N") + ".json");
        var failure = Assert.ThrowsExactly<FileNotFoundException>(() => Talos.Configure(missing));
        Assert.AreEqual("Configuration is missing.", failure.Message);
    }

    [TestMethod]
    public void TimeoutSettersConvertToMillisecondsAndRejectOverflow()
    {
        using var env = new Environment_();
        var suite = Talos.Configure().WithExecutor(new Quiet()).OpenTimeout(TimeSpan.FromSeconds(3)).StepTimeout(TimeSpan.FromMilliseconds(250))
            .AttemptTimeout(TimeSpan.FromMinutes(1)).PollEvery(TimeSpan.FromMilliseconds(20)).ReadyWhen("#Ready").MainWindow("Main").Build();
        Assert.AreEqual((3000, 250, 60000, 20), (suite.Options.OpenTimeoutMs, suite.Options.StepTimeoutMs, suite.Options.AttemptTimeoutMs, suite.Options.PollMs));
        Assert.AreEqual(("#Ready", "Main"), (suite.Options.ReadyControl, suite.Options.MainWindow));
        var builder = Talos.Configure();
        Assert.ThrowsExactly<OverflowException>(() => builder.StepTimeout(TimeSpan.FromDays(100)));
        Assert.ThrowsExactly<OverflowException>(() => builder.OpenTimeout(TimeSpan.FromDays(100)));
        Assert.ThrowsExactly<OverflowException>(() => builder.AttemptTimeout(TimeSpan.FromDays(100)));
        Assert.ThrowsExactly<OverflowException>(() => builder.PollEvery(TimeSpan.FromDays(100)));
    }

    [TestMethod]
    public void BuildingWithoutAnApplicationFailsBeforeAnyProcessStarts()
    {
        using var env = new Environment_();
        var failure = Assert.ThrowsExactly<ArgumentException>(() => Talos.Window("Any").Click("x"));
        Assert.AreEqual("Invalid settings: application", failure.Message);
        Assert.AreEqual("Invalid settings: application", Assert.ThrowsExactly<ArgumentException>(() => Talos.Window("Any")).Message);
    }

    [TestMethod]
    public void AttachingNeedsNoApplicationButCannotOwnALaunchPlan()
    {
        using var env = new Environment_();
        Assert.IsNotNull(Talos.AttachToWindow("Existing window"));
        Assert.IsNotNull(Talos.Configure().AttachToWindow("Existing window"));
        var failure = Assert.ThrowsExactly<ArgumentException>(() => Talos.Configure().WithLifecycle(ApplicationLifecycle.Configure().Build())
            .AttachToWindow("Existing window"));
        Assert.AreEqual("An attached process cannot own a launch plan.", failure.Message);
    }

    [TestMethod]
    public void ACustomLifecycleIsAcceptedForLaunchedApplications()
    {
        using var env = new Environment_();
        var suite = Talos.Application(Fixture.Demo).MainWindow("XML Validator").WithLifecycle(ApplicationLifecycle.Configure().Build())
            .Arguments("--splash").WithTimeProvider(TimeProvider.System).Build();
        Assert.AreEqual(Fixture.Demo, suite.Options.Application);
    }

    [TestMethod]
    public void ScenarioAndCaseIdentifiersAreValidated()
    {
        using var env = new Environment_();
        var suite = Talos.Configure().WithExecutor(new Quiet()).Build();
        Assert.ThrowsExactly<ArgumentException>(() => suite.Scenario("ID-1", " "));
        Assert.ThrowsExactly<ArgumentException>(() => suite.Scenario("bad id", "Title"));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => suite.Direct("ok", 0));
        Assert.ThrowsExactly<ArgumentException>(() => suite.BusinessCase("../escape"));
        Assert.IsNotNull(suite.Scenario("ID-1", "Title", 3));
        Assert.IsNotNull(suite.BusinessCase("ID-2", 2));
    }

    [TestMethod]
    public void CommandsNeedANonBlankSelectorAndPanelAndPreserveTheirText()
    {
        using var env = new Environment_();
        var suite = Talos.Configure().WithExecutor(new Quiet()).Build();
        Assert.ThrowsExactly<ArgumentException>(() => suite.Direct().Click(" "));
        Assert.ThrowsExactly<ArgumentException>(() => suite.Direct().Within(" ", _ => { }));
        Assert.ThrowsExactly<ArgumentException>(() => suite.Direct().InDialog("", _ => { }));
        Assert.ThrowsExactly<ArgumentException>(() => suite.Direct().CaptureScreenshot("bad name"));
        Assert.ThrowsExactly<ArgumentException>(() => suite.Scenario("S-1", "T").Given(" ", _ => { }));
        var given = suite.Scenario("S-2", "T").Given("a", _ => { });
        Assert.ThrowsExactly<ArgumentException>(() => given.When("", _ => { }));
        Assert.ThrowsExactly<ArgumentException>(() => given.When("w", _ => { }).Then(" ", _ => { }));
    }

    [TestMethod]
    public async Task APlanCannotChangeAfterItWasConsumed()
    {
        using var env = new Environment_();
        var suite = Talos.Configure().WithExecutor(new Quiet()).Build();
        var direct = suite.Direct().Click("A");
        await direct.RunAsync();
        Assert.ThrowsExactly<InvalidOperationException>(() => direct.Click("B"));
        var business = suite.BusinessCase("late");
        business.Check(new StepOrigin("Then", "x"), ui => ui.ShouldDisplay("A"));
        await business.TryRunAsync();
        var failure = Assert.ThrowsExactly<InvalidOperationException>(() =>
            business.Act(new StepOrigin("When", "y"), ui => ui.Click("B")));
        Assert.AreEqual("Plan already consumed.", failure.Message);
        Assert.ThrowsExactly<InvalidOperationException>(() => business.Arrange(new StepOrigin("Given", "z"), _ => Task.CompletedTask));
    }

    // ---- Console plan ---------------------------------------------------------------------------

    [TestMethod]
    public async Task AConsolePlanRunsOnce()
    {
        var plan = Talos.Console(Fixture.Helper).Arguments("exit", "0");
        await Expect.SucceedsAsync(() => plan.RunAsync(TestContext.CancellationToken));
        var failure = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => plan.RunAsync(TestContext.CancellationToken));
        Assert.AreEqual("Plan already consumed.", failure.Message);
    }

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task RunAsync_OfAConsolePlan_NeverContinuesOnTheCaller() =>
        Assert.AreEqual(0, await CallerContext.CountAllContinuationsAsync(() => Talos.Console(Fixture.Helper).WithLifecycle(Fixture.Prompt()).Arguments("exit", "0").RunAsync()));

    [TestMethod]
    public void Create_EveryValidCombination_IsAccepted()
    {
        using var env = new Environment_();
        Assert.IsNotNull(Expect.Succeeds(() => Talos.Configure().WithExecutor(new Quiet()).Build()));
        Assert.IsNotNull(Expect.Succeeds(() => Talos.Configure().WithSessions(new InMemorySessions(InMemorySession.Immediate())).Build()));
        Assert.IsNotNull(Expect.Succeeds(() => Talos.Application(Fixture.Demo).MainWindow("Window").Build()));
        Assert.IsNotNull(Expect.Succeeds(() => Talos.Application(Fixture.Demo).WithLifecycle(ApplicationLifecycle.Configure().Build()).Window("Window")));
        Assert.IsNotNull(Expect.Succeeds(() => Talos.Configure().AttachToWindow("Window")));
    }

    [TestMethod]
    public async Task ConsoleExpectationsAreCheckedAgainstEachStream()
    {
        string unmet = "Console assertion failed. Check the stream limit and expected text.";
        var both = await Talos.Console(Fixture.Helper).WithLifecycle(Fixture.Prompt()).Arguments("flood").ExpectExitCode(7).OutputContains("OOO").ErrorContains("EEE")
            .Limit(300).RunAsync(TestContext.CancellationToken);
        Assert.AreEqual(7, both.ExitCode);
        var outputOnly = await Talos.Console(Fixture.Helper).WithLifecycle(Fixture.Prompt()).Arguments("flood").ExpectExitCode(7).OutputContains("OOO").Limit(300)
            .RunAsync(TestContext.CancellationToken);
        Assert.IsTrue(outputOnly.Truncated);
        var errorOnly = await Talos.Console(Fixture.Helper).WithLifecycle(Fixture.Prompt()).Arguments("flood").ExpectExitCode(7).ErrorContains("EEE").Limit(300)
            .RunAsync(TestContext.CancellationToken);
        Assert.IsTrue(errorOnly.Truncated);
        var wrongOutput = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => Talos.Console(Fixture.Helper).WithLifecycle(Fixture.Prompt()).Arguments("flood")
            .ExpectExitCode(7).OutputContains("absent").ErrorContains("EEE").Limit(300).RunAsync(TestContext.CancellationToken));
        Assert.AreEqual(unmet, wrongOutput.Message);
        var wrongError = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => Talos.Console(Fixture.Helper).WithLifecycle(Fixture.Prompt()).Arguments("flood")
            .ExpectExitCode(7).OutputContains("OOO").ErrorContains("absent").Limit(300).RunAsync(TestContext.CancellationToken));
        Assert.AreEqual(unmet, wrongError.Message);
        var errorOnlyWrong = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => Talos.Console(Fixture.Helper).WithLifecycle(Fixture.Prompt()).Arguments("flood")
            .ExpectExitCode(7).ErrorContains("absent").Limit(300).RunAsync(TestContext.CancellationToken));
        Assert.AreEqual(unmet, errorOnlyWrong.Message);
        var outputOnlyWrong = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => Talos.Console(Fixture.Helper).WithLifecycle(Fixture.Prompt()).Arguments("flood")
            .ExpectExitCode(7).OutputContains("absent").Limit(300).RunAsync(TestContext.CancellationToken));
        Assert.AreEqual(unmet, outputOnlyWrong.Message);
        Assert.AreEqual(300, both.StandardOutput.Length);
    }

    [TestMethod]
    public async Task ConsoleTextIsCaseSensitiveAndAConsolePlanCanUseACustomLifecycle()
    {
        var lifecycle = ApplicationLifecycle.Configure().BeforeLaunch(s => s.Run(Fixture.Helper, "exit", "0")).Build();
        var result = await Talos.Console(Fixture.Helper).WithLifecycle(lifecycle).Arguments("errflood").OutputContains("done")
            .Limit(1024).RunAsync(TestContext.CancellationToken);
        Assert.AreEqual(0, result.ExitCode);
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => Talos.Console(Fixture.Helper).WithLifecycle(lifecycle)
            .Arguments("errflood").OutputContains("DONE").RunAsync(TestContext.CancellationToken));
    }
}
