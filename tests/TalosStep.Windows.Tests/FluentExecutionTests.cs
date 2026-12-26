using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Core;
using TalosStep.Tests;

namespace TalosStep.Integration;

/// <summary>
/// The fluent API against in-memory adapters. No desktop and no process is involved. These tests prove how settings are layered, that suites
/// stay independent, that a plan has no effect before RunAsync, and that the staged interfaces keep their contract.
/// </summary>
[TestClass]
public sealed class FluentExecutionTests
{
    private sealed class CountingExecutor : IPlanExecutor
    {
        public int Calls { get; private set; }
        public List<Command> Commands { get; } = [];
        public Task<RunResult> ExecuteAsync(AttemptId attempt, IReadOnlyList<Command> commands, CancellationToken token)
        {
            Calls++;
            Commands.AddRange(commands);
            return Task.FromResult(new RunResult(attempt, Outcome.Passed, [], null, null, []));
        }
    }

    private sealed class Blocking : IPlanExecutor
    {
        public TaskCompletionSource Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Calls { get; private set; }
        public async Task<RunResult> ExecuteAsync(AttemptId attempt, IReadOnlyList<Command> commands, CancellationToken token)
        {
            Calls++;
            await Gate.Task;
            return new RunResult(attempt, Outcome.Passed, [], null, null, []);
        }
    }

    private static readonly string[] _environmentKeys =
    [
        "APPLICATION", "MAIN_WINDOW", "READY_CONTROL", "OPEN_TIMEOUT_MS", "STEP_TIMEOUT_MS", "ATTEMPT_TIMEOUT_MS", "POLL_MS",
        "SCREENSHOT_ON_FAILURE", "VIDEO", "EVIDENCE_REQUIRED", "EVIDENCE_DIRECTORY", "FRAMES_PER_SECOND", "QUEUE_CAPACITY", "FINALIZATION_TIMEOUT_MS"
    ];

    /// <summary>Clears every TALOSSTEP_ setting for the duration of a test and puts the old values back afterwards.</summary>
    private sealed class CleanEnvironment : IDisposable
    {
        private readonly Dictionary<string, string?> _old = _environmentKeys.ToDictionary(k => k, k => Environment.GetEnvironmentVariable("TALOSSTEP_" + k));
        public CleanEnvironment()
        {
            foreach (string key in _environmentKeys) Environment.SetEnvironmentVariable("TALOSSTEP_" + key, null);
        }

        public void Dispose()
        {
            foreach (var pair in _old) Environment.SetEnvironmentVariable("TALOSSTEP_" + pair.Key, pair.Value);
        }
    }

    // ---- Precedence: defaults, then talosstep.json, then TALOSSTEP_* variables, then fluent overrides. One row per option. ----

    private sealed record Layer(string Json, string EnvironmentKey, string Environment, Func<SuiteBuilder, SuiteBuilder> Fluent, Func<Settings, object?> Read,
        object? Default, object? FromFile, object? FromEnvironment, object? FromFluent);

    private static readonly string _otherExecutable = Path.Combine(Environment.SystemDirectory, "cmd.exe");

    private static string Text(string value) => JsonSerializer.Serialize(value);

    private static Dictionary<string, Layer> Layers()
    {
        string evidenceA = Path.Combine(Path.GetTempPath(), "talos-evidence-a");
        string evidenceB = Path.Combine(Path.GetTempPath(), "talos-evidence-b");
        string evidenceC = Path.Combine(Path.GetTempPath(), "talos-evidence-c");
        return new()
        {
            ["application"] = new("\"application\":" + Text(Fixture.Demo), "APPLICATION", Fixture.Helper, b => b.Application(_otherExecutable),
                s => s.Application, null, Fixture.Demo, Fixture.Helper, _otherExecutable),
            ["mainWindow"] = new("\"mainWindow\":\"File window\"", "MAIN_WINDOW", "Environment window", b => b.MainWindow("Fluent window"),
                s => s.MainWindow, null, "File window", "Environment window", "Fluent window"),
            ["readyControl"] = new("\"readyControl\":\"#FileReady\"", "READY_CONTROL", "#EnvironmentReady", b => b.ReadyWhen("#FluentReady"),
                s => s.ReadyControl, null, "#FileReady", "#EnvironmentReady", "#FluentReady"),
            ["openTimeoutMs"] = new("\"openTimeoutMs\":31000", "OPEN_TIMEOUT_MS", "32000", b => b.OpenTimeout(TimeSpan.FromSeconds(33)),
                s => s.OpenTimeoutMs, 30000, 31000, 32000, 33000),
            ["stepTimeoutMs"] = new("\"stepTimeoutMs\":11000", "STEP_TIMEOUT_MS", "12000", b => b.StepTimeout(TimeSpan.FromSeconds(13)),
                s => s.StepTimeoutMs, 10000, 11000, 12000, 13000),
            ["attemptTimeoutMs"] = new("\"attemptTimeoutMs\":121000", "ATTEMPT_TIMEOUT_MS", "122000", b => b.AttemptTimeout(TimeSpan.FromSeconds(123)),
                s => s.AttemptTimeoutMs, 120000, 121000, 122000, 123000),
            ["pollMs"] = new("\"pollMs\":151", "POLL_MS", "152", b => b.PollEvery(TimeSpan.FromMilliseconds(153)),
                s => s.PollMs, 150, 151, 152, 153),
            ["screenshotOnFailure"] = new("\"screenshotOnFailure\":true", "SCREENSHOT_ON_FAILURE", "false", b => b.Evidence(e => e.ScreenshotOnFailure()),
                s => s.ScreenshotOnFailure, false, true, false, true),
            ["video"] = new("\"video\":\"onFailure\"", "VIDEO", "Always", b => b.Evidence(e => e.DisableVideo()),
                s => s.Video, Recording.Off, Recording.OnFailure, Recording.Always, Recording.Off),
            ["evidenceRequired"] = new("\"evidenceRequired\":false", "EVIDENCE_REQUIRED", "true", b => b.Evidence(e => e.Required(false)),
                s => s.EvidenceRequired, true, false, true, false),
            ["evidenceDirectory"] = new("\"evidenceDirectory\":" + Text(evidenceA), "EVIDENCE_DIRECTORY", evidenceB, b => b.Evidence(e => e.Directory(evidenceC)),
                s => s.EvidenceDirectory, Path.GetFullPath("artifacts/evidence"), evidenceA, evidenceB, evidenceC),
            ["framesPerSecond"] = new("\"framesPerSecond\":5", "FRAMES_PER_SECOND", "6", b => b.Evidence(e => e.FramesPerSecond(7)),
                s => s.FramesPerSecond, 4, 5, 6, 7),
            ["queueCapacity"] = new("\"queueCapacity\":9", "QUEUE_CAPACITY", "10", b => b.Evidence(e => e.QueueCapacity(11)),
                s => s.QueueCapacity, 8, 9, 10, 11),
            ["finalizationTimeoutMs"] = new("\"finalizationTimeoutMs\":31000", "FINALIZATION_TIMEOUT_MS", "32000", b => b.Evidence(e => e.FinalizeWithin(TimeSpan.FromSeconds(33))),
                s => s.FinalizationTimeoutMs, 30000, 31000, 32000, 33000)
        };
    }

    public static IEnumerable<string> Options => Layers().Keys;

    [TestMethod]
    [DynamicData(nameof(Options))]
    public void Build_ForEachOption_AppliesDefaultsThenTheFileThenTheEnvironmentThenFluentOverrides(string option)
    {
        var layer = Layers()[option];
        using var clean = new CleanEnvironment();
        string empty = Path.GetTempFileName();
        string file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(empty, "{}");
            File.WriteAllText(file, "{" + layer.Json + "}");
            Settings Read(string path, bool environment, bool fluent)
            {
                Environment.SetEnvironmentVariable("TALOSSTEP_" + layer.EnvironmentKey, environment ? layer.Environment : null);
                var builder = Talos.Configure(path).WithExecutor(new CountingExecutor());
                return (fluent ? layer.Fluent(builder) : builder).Build().Options;
            }
            Assert.AreEqual(layer.Default, layer.Read(Read(empty, false, false)), option + ": defaults");
            Assert.AreEqual(layer.FromFile, layer.Read(Read(file, false, false)), option + ": file over defaults");
            Assert.AreEqual(layer.FromEnvironment, layer.Read(Read(file, true, false)), option + ": environment over file");
            Assert.AreEqual(layer.FromFluent, layer.Read(Read(file, true, true)), option + ": fluent over environment");
            Assert.AreEqual(layer.FromFluent, layer.Read(Read(empty, false, true)), option + ": fluent over defaults");
        }
        finally
        {
            File.Delete(empty);
            File.Delete(file);
        }
    }

    [TestMethod]
    public void Build_AFluentOverrideOfOneOption_LeavesEveryOtherOptionAsTheLowerLayersSetThem()
    {
        using var clean = new CleanEnvironment();
        string file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, "{\"stepTimeoutMs\":9000,\"openTimeoutMs\":8000}");
            Environment.SetEnvironmentVariable("TALOSSTEP_POLL_MS", "120");
            var options = Talos.Configure(file).WithExecutor(new CountingExecutor()).AttemptTimeout(TimeSpan.FromSeconds(60)).Build().Options;
            Assert.AreEqual((8000, 9000, 60000, 120), (options.OpenTimeoutMs, options.StepTimeoutMs, options.AttemptTimeoutMs, options.PollMs));
        }
        finally { File.Delete(file); }
    }

    // ---- Isolation between suites ----

    [TestMethod]
    public void Build_AfterTheBuilderChanges_LeavesTheEarlierSuiteUnchanged()
    {
        using var clean = new CleanEnvironment();
        var builder = Talos.Configure().WithExecutor(new CountingExecutor()).StepTimeout(TimeSpan.FromSeconds(3));
        var first = builder.Build();
        var second = builder.StepTimeout(TimeSpan.FromSeconds(4)).Evidence(e => e.VideoOnFailure().ScreenshotOnFailure()).Build();
        Assert.AreEqual(3000, first.Options.StepTimeoutMs);
        Assert.AreEqual(Recording.Off, first.Options.Video);
        Assert.IsFalse(first.Options.ScreenshotOnFailure);
        Assert.AreEqual(4000, second.Options.StepTimeoutMs);
        Assert.AreNotSame(first.Options, second.Options);
    }

    [TestMethod]
    public async Task Run_TwoSuitesWithDifferentStepLimits_TimeOutAtTheirOwnLimitsAndNeverShareASession()
    {
        using var clean = new CleanEnvironment();
        var slowClock = new ManualClock();
        var fastClock = new ManualClock();
        var slowSession = new InMemorySession((_, _, _) => Probe.Retry);
        var fastSession = new InMemorySession((_, _, _) => Probe.Retry);
        var slow = Talos.Configure().StepTimeout(TimeSpan.FromSeconds(2)).PollEvery(TimeSpan.FromMilliseconds(100)).WithTimeProvider(slowClock)
            .WithSessions(new InMemorySessions(slowSession)).Build();
        var fast = Talos.Configure().StepTimeout(TimeSpan.FromMilliseconds(300)).PollEvery(TimeSpan.FromMilliseconds(100)).WithTimeProvider(fastClock)
            .WithSessions(new InMemorySessions(fastSession)).Build();
        var slowRun = slow.Direct().ShouldDisplay("Never").TryRunAsync().Finishes();
        var fastRun = fast.Direct().ShouldDisplay("Never").TryRunAsync().Finishes();
        fastClock.Advance(TimeSpan.FromMilliseconds(300));
        slowClock.Advance(TimeSpan.FromMilliseconds(300));
        var fastResult = await fastRun;
        Assert.AreEqual(Outcome.TimedOut, fastResult.Status);
        Assert.IsFalse(slowRun.IsCompleted, "The suite with the longer limit must still be waiting.");
        slowClock.Advance(TimeSpan.FromMilliseconds(1700));
        var slowResult = await slowRun;
        Assert.AreEqual(Outcome.TimedOut, slowResult.Status);
        Assert.AreEqual(300, fastResult.Steps.Single().DurationMs);
        Assert.AreEqual(2000, slowResult.Steps.Single().DurationMs);
        Assert.AreEqual(3, fastSession.Calls(Operation.Display));
        Assert.AreEqual(20, slowSession.Calls(Operation.Display));
    }

    [TestMethod]
    public async Task Scenario_FromOneReusedSuite_RunsEachPlanOnceWithItsOwnRunIdentity()
    {
        using var clean = new CleanEnvironment();
        var recording = new CountingExecutor();
        var suite = Talos.Configure().WithExecutor(recording).Build();
        var results = new List<RunResult>();
        for (int i = 0; i < 3; i++)
            results.Add(await suite.Scenario("S-" + i, "Title").Given("a", x => x.Click("A")).When("b", x => x.Click("B")).Then("c", x => x.ShouldDisplay("C")).RunAsync());
        Assert.AreEqual(3, recording.Calls);
        Assert.AreEqual(3, results.Select(r => r.Attempt.RunId).Distinct().Count());
        CollectionAssert.AreEqual(new[] { "S-0", "S-1", "S-2" }, results.Select(r => r.Attempt.CaseId).ToArray());
    }

    // ---- Single use, concurrency and empty plans ----

    [TestMethod]
    public async Task RunAsync_TheSameChainStartedTwiceAtOnce_RejectsTheSecondAndRunsTheFirstOnce()
    {
        using var clean = new CleanEnvironment();
        var blocking = new Blocking();
        var plan = Talos.Configure().WithExecutor(blocking).Build().Direct().Click("#Validate");
        var first = plan.RunAsync();
        var second = plan.RunAsync();
        // A second run that was wrongly accepted would wait for the gate. Waiting a short time tells the two cases apart without hanging the test.
        Assert.IsTrue(await Task.WhenAny(second, Task.Delay(TimeSpan.FromSeconds(5))) == second, "The second run was accepted and is waiting for the executor.");
        var rejected = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => second);
        Assert.AreEqual("The plan is empty or already consumed.", rejected.Message);
        blocking.Gate.SetResult();
        Assert.AreEqual(Outcome.Passed, (await first).Status);
        Assert.AreEqual(1, blocking.Calls);
    }

    [TestMethod]
    public async Task RunAsync_AScenarioWhoseStepsAddNothing_IsRejectedAndNeverReachesTheExecutor()
    {
        using var clean = new CleanEnvironment();
        var recording = new CountingExecutor();
        var plan = Talos.Configure().WithExecutor(recording).Build().Scenario("S-1", "Empty")
            .Given("nothing", _ => { }).When("nothing", _ => { }).Then("nothing", _ => { });
        var rejected = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => plan.RunAsync());
        Assert.AreEqual("The plan is empty or already consumed.", rejected.Message);
        Assert.AreEqual(0, recording.Calls);
    }

    [TestMethod]
    public async Task RunAsync_AfterTheChainWasUsed_AddingAStepThroughACapturedBuilderIsRejected()
    {
        using var clean = new CleanEnvironment();
        IUiActions captured = null!;
        var recording = new CountingExecutor();
        var plan = Talos.Configure().WithExecutor(recording).Build().Scenario("S-1", "Captured")
            .Given("a", ui => { captured = ui; ui.Click("A"); }).When("b", ui => ui.Click("B")).Then("c", c => c.ShouldDisplay("C"));
        await plan.RunAsync();
        var rejected = Assert.ThrowsExactly<InvalidOperationException>(() => captured.Click("Late"));
        Assert.AreEqual("Plan already consumed.", rejected.Message);
        Assert.AreEqual(3, recording.Commands.Count);
    }

    // ---- The direct form and the BDD form build the same commands ----

    [TestMethod]
    public async Task Build_TheSameCaseInTheDirectAndTheBddForm_ProducesTheSameInternalCommands()
    {
        using var clean = new CleanEnvironment();
        var direct = new CountingExecutor();
        var bdd = new CountingExecutor();
        await Talos.Configure().WithExecutor(direct).Build().Direct("XML-001")
            .Fill("#XmlPath", "a.xml").Click("#Validate").ShouldDisplay("Accepted").ShouldDisplay("XML validated").RunAsync();
        await Talos.Configure().WithExecutor(bdd).Build().Scenario("XML-001", "Accept a valid XML document")
            .Given("I have a valid XML document", ui => ui.Fill("#XmlPath", "a.xml"))
            .When("I validate the file", ui => ui.Click("#Validate"))
            .Then("the document is accepted", ui => ui.ShouldDisplay("Accepted"))
            .And("I see a success message", ui => ui.ShouldDisplay("XML validated"))
            .RunAsync();
        Func<Command, (Operation, string, string?, int)> shape = c => (c.Operation, c.Selector, c.Argument, c.Scopes.Count);
        CollectionAssert.AreEqual(direct.Commands.Select(shape).ToArray(), bdd.Commands.Select(shape).ToArray());
        CollectionAssert.AreEqual(new[] { "Given", "When", "Then", "Then" }, bdd.Commands.Select(c => c.Origin.Keyword).ToArray());
        Assert.IsTrue(direct.Commands.All(c => c.Origin.Keyword == "Direct"));
    }

    // ---- No effect before RunAsync ----

    [TestMethod]
    public void Build_AndEveryChainStepBeforeRunAsync_StartsNoProcessAndWritesNothing()
    {
        using var clean = new CleanEnvironment();
        string name = Path.GetFileNameWithoutExtension(Fixture.Demo);
        var before = Process.GetProcessesByName(name).Select(p => p.Id).ToHashSet();
        string evidence = Path.Combine(Path.GetTempPath(), "talos-no-effect-" + Guid.NewGuid().ToString("N"));
        int fixtures = 0;
        var suite = Talos.Application(Fixture.Demo).MainWindow("Payroll").Evidence(e => e.Directory(evidence).AlwaysRecordVideo().ScreenshotOnFailure()).Build();
        _ = suite.Scenario("S-1", "No effect").Given("a", ui => ui.Fill("#XmlPath", "a.xml")).When("b", ui => ui.Click("#Validate"))
            .Then("c", c => c.ShouldDisplay("Accepted"));
        _ = suite.Direct().Fill("#XmlPath", "a.xml").Click("#Validate");
        var business = suite.BusinessCase("B-1");
        business.Arrange(new StepOrigin("Given", "a prepared file"), _ =>
        {
            fixtures++;
            return Task.CompletedTask;
        });
        business.Act(new StepOrigin("When", "I validate"), ui => ui.Click("#Validate"));
        _ = Talos.AttachToWindow("Registration").Click("Save");
        Assert.AreEqual(0, fixtures, "A fixture ran before RunAsync.");
        Assert.IsFalse(Directory.Exists(evidence), "The evidence folder was created before RunAsync.");
        CollectionAssert.AreEquivalent(before.ToArray(), Process.GetProcessesByName(name).Select(p => p.Id).ToArray());
    }

    // ---- The portable runner through the fluent API ----

    [TestMethod]
    public async Task RunAsync_WithSessions_UsesTheLimitsAndTheClockOfTheBuilder()
    {
        using var clean = new CleanEnvironment();
        var clock = new ManualClock();
        var session = new InMemorySession((_, _, _) => Probe.Retry);
        var suite = Talos.Configure().StepTimeout(TimeSpan.FromMilliseconds(300)).PollEvery(TimeSpan.FromMilliseconds(100)).WithTimeProvider(clock)
            .WithSessions(new InMemorySessions(session)).Build();
        var strict = suite.Direct().ShouldDisplay("Never").RunAsync().Finishes();
        clock.Advance(TimeSpan.FromMilliseconds(300));
        await Assert.ThrowsExactlyAsync<TimeoutException>(() => strict);
        var soft = suite.Direct().ShouldDisplay("Never").TryRunAsync().Finishes();
        clock.Advance(TimeSpan.FromMilliseconds(300));
        var result = await soft;
        Assert.AreEqual(Outcome.TimedOut, result.Status);
        Assert.AreEqual("TimeoutException", result.Steps.Single().State);
    }

    [TestMethod]
    public async Task RunAsync_WithACancelledToken_PropagatesCancellationAndTryRunAsyncReportsIt()
    {
        using var clean = new CleanEnvironment();
        var session = InMemorySession.Immediate();
        var suite = Talos.Configure().WithSessions(new InMemorySessions(session)).Build();
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();
        await Assert.ThrowsExactlyAsync<OperationCanceledException>(() => suite.Direct().Click("A").RunAsync(cancel.Token));
        var result = await Expect.SucceedsAsync(() => suite.Direct().Click("A").TryRunAsync(cancel.Token));
        Assert.AreEqual(Outcome.Cancelled, result.Status);
        Assert.AreEqual(0, session.Seen.Count);
    }

    [TestMethod]
    public async Task RunAsync_WithAWaitStrategy_UsesItForThePauseBetweenQueries()
    {
        using var clean = new CleanEnvironment();
        var clock = new ManualClock();
        var session = InMemorySession.Delayed(Operation.Display, 1);
        var suite = Talos.Configure().PollEvery(TimeSpan.FromMilliseconds(100)).WithTimeProvider(clock).WithWaitStrategy(new TenMilliseconds())
            .WithSessions(new InMemorySessions(session)).Build();
        var run = suite.Direct().ShouldDisplay("Accepted").RunAsync().Finishes();
        clock.Advance(TimeSpan.FromSeconds(1));
        await run;
        CollectionAssert.Contains(clock.DueTimes, TimeSpan.FromMilliseconds(10));
        CollectionAssert.DoesNotContain(clock.DueTimes, TimeSpan.FromMilliseconds(100));
    }

    [TestMethod]
    public void Build_WithAnExecutorAndSessionsAtTheSameTime_IsRefused()
    {
        using var clean = new CleanEnvironment();
        var builder = Talos.Configure().WithExecutor(new CountingExecutor()).WithSessions(new InMemorySessions(InMemorySession.Immediate()));
        var failure = Assert.ThrowsExactly<InvalidOperationException>(() => builder.Build());
        Assert.AreEqual("Choose either an executor or sessions, not both.", failure.Message);
    }

    [TestMethod]
    public void Build_WithSessionsAndAnInvalidLimit_ReportsEveryProblemBeforeAnythingRuns()
    {
        using var clean = new CleanEnvironment();
        var sessions = new InMemorySessions(InMemorySession.Immediate());
        var failure = Assert.ThrowsExactly<ArgumentException>(() => Talos.Configure().WithSessions(sessions)
            .StepTimeout(TimeSpan.Zero).PollEvery(TimeSpan.FromMilliseconds(201)).Build());
        StringAssert.Contains(failure.Message, "stepTimeoutMs, pollMs");
        Assert.AreEqual(0, sessions.Opened);
    }

    private sealed class TenMilliseconds : IWaitStrategy
    {
        public TimeSpan Next(int check, TimeSpan interval) => TimeSpan.FromMilliseconds(10);
    }

    // ---- Contracts of the staged interfaces ----

    private static string Friendly(Type type)
    {
        if (type == typeof(string)) return "string";
        if (type == typeof(bool)) return "bool";
        if (type == typeof(int)) return "int";
        if (!type.IsGenericType) return type.Name;
        return type.Name.Split('`')[0] + "<" + string.Join(", ", type.GetGenericArguments().Select(Friendly)) + ">";
    }

    private static string[] Members(Type contract) => new[] { contract }.Concat(contract.GetInterfaces())
        .SelectMany(type => type.GetMethods())
        .Select(method => method.Name + "(" + string.Join(", ", method.GetParameters().Select(p =>
            Friendly(p.ParameterType) + " " + p.Name + (p.HasDefaultValue ? " = " + (p.DefaultValue ?? "default") : ""))) + ") : " + Friendly(method.ReturnType))
        .Order(StringComparer.Ordinal).ToArray();

    [TestMethod]
    public void Contracts_OfTheStagedInterfaces_ExposeExactlyTheDocumentedSignatures()
    {
        CollectionAssert.AreEqual(new[] { "Given(string text, Action<IUiActions> step) : IGiven" }, Members(typeof(IScenarioStart)));
        CollectionAssert.AreEqual(new[]
        {
            "And(string text, Action<IUiActions> step) : IGiven", "But(string text, Action<IUiActions> step) : IGiven",
            "When(string text, Action<IUiActions> step) : IWhen"
        }, Members(typeof(IGiven)));
        CollectionAssert.AreEqual(new[]
        {
            "And(string text, Action<IUiActions> step) : IWhen", "But(string text, Action<IUiActions> step) : IWhen",
            "Then(string text, Action<IAssertions> step) : IThen"
        }, Members(typeof(IWhen)));
        CollectionAssert.AreEqual(new[]
        {
            "And(string text, Action<IAssertions> step) : IThen", "But(string text, Action<IAssertions> step) : IThen",
            "RunAsync(CancellationToken cancellationToken = default) : Task<RunResult>",
            "TryRunAsync(CancellationToken cancellationToken = default) : Task<RunResult>"
        }, Members(typeof(IThen)));
        CollectionAssert.AreEqual(new[]
        {
            "ShouldBeEnabled(string selector) : IAssertions", "ShouldDisplay(string selector) : IAssertions",
            "ShouldHaveValue(string selector, string expected) : IAssertions", "ShouldNotDisplay(string selector) : IAssertions"
        }, Members(typeof(IAssertions)));
    }

    [TestMethod]
    public void Contracts_OfTheActionsAndTheDirectForm_KeepTheSameNamesAndOnlyTheDirectFormExecutes()
    {
        CollectionAssert.AreEqual(new[]
        {
            "CaptureScreenshot(string name) : IUiActions", "Click(string selector) : IUiActions", "Fill(string selector, string text) : IUiActions",
            "InDialog(string title, Action<IUiActions> action) : IUiActions", "Scroll(string selector, int verticalPercent) : IUiActions",
            "Select(string selector, string item) : IUiActions", "SetChecked(string selector, bool value = True) : IUiActions",
            "SwitchToWindow(string window) : IUiActions",
            "Within(string panel, Action<IUiActions> action) : IUiActions"
        }, Members(typeof(IUiActions)));
        var direct = Members(typeof(IDirect));
        Assert.IsTrue(direct.Contains("Click(string selector) : IDirect") && direct.Contains("ShouldDisplay(string selector) : IDirect"));
        Assert.IsTrue(direct.Contains("RunAsync(CancellationToken cancellationToken = default) : Task<RunResult>"));
        Assert.IsFalse(Members(typeof(IUiActions)).Any(m => m.StartsWith("Should", StringComparison.Ordinal) || m.StartsWith("RunAsync", StringComparison.Ordinal)));
        Assert.IsFalse(Members(typeof(IAssertions)).Any(m => m.StartsWith("Click", StringComparison.Ordinal) || m.StartsWith("Fill", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void Contracts_EveryMemberOfTheStagedInterfaces_IsInTheProjectInventoryWithItsParameterNames()
    {
        var inventory = File.ReadAllLines(Path.Combine(Fixture.Root, "docs", "fluent-api.txt")).ToHashSet(StringComparer.Ordinal);
        var contracts = new[] { typeof(IScenarioStart), typeof(IGiven), typeof(IWhen), typeof(IThen), typeof(IAssertions), typeof(IUiActions), typeof(IDirect) };
        foreach (var contract in contracts)
        {
            foreach (var type in new[] { contract }.Concat(contract.GetInterfaces()))
            {
                foreach (var method in type.GetMethods())
                {
                    string owner = type.Name.Split('`')[0];
                    string line = owner + "." + method.Name + "(" + string.Join(",", method.GetParameters().Select(p => p.Name)) + ")";
                    Assert.IsTrue(inventory.Contains(line), contract.Name + " exposes " + line + ", which the inventory does not list.");
                }
            }
        }
    }

    // ---- Chains that must not compile ----

    private static readonly MetadataReference[] _references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
        .Append(typeof(Talos).Assembly.Location).Append(typeof(AttemptId).Assembly.Location).Distinct()
        .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToArray();

    private static Diagnostic[] Errors(string statements)
    {
        string code = "using System; using System.Threading.Tasks; using TalosStep; using TalosStep.Core; class Consumer { void Example(IScenarioStart start, IGiven setup, IWhen when, " +
            "IThen done, IAssertions check, IDirect direct) { " + statements + " } }";
        return CSharpCompilation.Create("Contract", [CSharpSyntaxTree.ParseText(code)], _references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
            .GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
    }

    [TestMethod]
    public void Compile_TheValidFluentChains_HaveNoDiagnostics()
    {
        Assert.AreEqual(0, Errors(
            "IThen chain = start.Given(\"a\", ui => ui.Fill(\"#A\", \"x\")).And(\"b\", ui => ui.Click(\"B\")).But(\"c\", ui => ui.Select(\"L\", \"i\"))" +
            ".When(\"d\", ui => ui.Click(\"D\")).And(\"e\", ui => ui.SetChecked(\"C\")).But(\"f\", ui => ui.Scroll(\"P\", 10))" +
            ".Then(\"g\", c => c.ShouldDisplay(\"G\")).And(\"h\", c => c.ShouldHaveValue(\"V\", \"1\")).But(\"i\", c => c.ShouldNotDisplay(\"X\"));" +
            "Task<RunResult> run = chain.RunAsync(); Task<RunResult> soft = chain.TryRunAsync();" +
            "Task<RunResult> shortForm = direct.Fill(\"#A\", \"x\").Click(\"B\").ShouldDisplay(\"Z\").RunAsync();" +
            "IThen named = start.Given(text: \"a\", step: ui => ui.Click(\"A\")).When(text: \"b\", step: ui => ui.Click(\"B\")).Then(text: \"c\", step: c => c.ShouldHaveValue(selector: \"V\", expected: \"1\"));").Length);
    }

    [TestMethod]
    [DataRow("check.Click(\"Save\");", "IAssertions", "Click")]
    [DataRow("check.Fill(\"#A\", \"x\");", "IAssertions", "Fill")]
    [DataRow("check.SetChecked(\"A\");", "IAssertions", "SetChecked")]
    [DataRow("_ = check.RunAsync();", "IAssertions", "RunAsync")]
    [DataRow("done.And(\"a click after Then\", ui => ui.Click(\"Save\"));", "IAssertions", "Click")]
    [DataRow("done.But(\"a field after Then\", ui => ui.Fill(\"#A\", \"x\"));", "IAssertions", "Fill")]
    [DataRow("_ = start.RunAsync();", "IScenarioStart", "RunAsync")]
    [DataRow("start.When(\"b\", ui => ui.Click(\"B\"));", "IScenarioStart", "When")]
    [DataRow("start.Then(\"c\", c => c.ShouldDisplay(\"C\"));", "IScenarioStart", "Then")]
    [DataRow("_ = setup.RunAsync();", "IGiven", "RunAsync")]
    [DataRow("_ = setup.TryRunAsync();", "IGiven", "TryRunAsync")]
    [DataRow("setup.Then(\"c\", c => c.ShouldDisplay(\"C\"));", "IGiven", "Then")]
    [DataRow("_ = when.RunAsync();", "IWhen", "RunAsync")]
    [DataRow("when.Given(\"a\", ui => ui.Click(\"A\"));", "IWhen", "Given")]
    [DataRow("done.When(\"b\", ui => ui.Click(\"B\"));", "IThen", "When")]
    [DataRow("done.Given(\"a\", ui => ui.Click(\"A\"));", "IThen", "Given")]
    public void Compile_AnInvalidChain_FailsWithTheMissingMemberOfThatStage(string statement, string type, string member)
    {
        var errors = Errors(statement);
        Assert.IsTrue(errors.Length > 0, "The invalid chain compiled: " + statement);
        Assert.IsTrue(errors.All(e => e.Id == "CS1061"), string.Join(" | ", errors.Select(e => e.Id)));
        Assert.IsTrue(errors.Any(e => e.GetMessage(CultureInfo.InvariantCulture).Contains($"'{type}' does not contain a definition for '{member}'", StringComparison.Ordinal)),
            string.Join(" | ", errors.Select(e => e.GetMessage(CultureInfo.InvariantCulture))));
    }

    [TestMethod]
    public void Compile_ACallWithAWrongParameterName_FailsOnTheNamedArgument()
    {
        var errors = Errors("check.ShouldDisplay(name: \"A\");");
        Assert.IsTrue(errors.Any(e => e.Id == "CS1739" && e.GetMessage(CultureInfo.InvariantCulture).Contains("'name'", StringComparison.Ordinal)),
            string.Join(" | ", errors.Select(e => e.Id)));
    }
}
