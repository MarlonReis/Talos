using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Core;

namespace TalosStep.Tests;

/// <summary>The channel to an editor: what a line has, what it never has, and what happens without a reader.</summary>
[TestClass]
[DoNotParallelize]
public sealed class EventPipeTests
{
    private const string Secret = "p4ssw0rd";
    private static readonly AttemptId Attempt = new("run-1", "XML-001", 2);

    private static string NewName() => "talos-" + Guid.NewGuid().ToString("N")[..12];

    private static NamedPipeServerStream Server(string name) =>
        new(name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

    private static RunEvent Event(RunEventKind kind = RunEventKind.AttemptStarted) => new(kind, Attempt, 1, DateTimeOffset.UnixEpoch);

    [TestMethod]
    public async Task Send_ARunWithSecretsInTheArgumentTheSelectorAndTheError_SendsNoneOfThem()
    {
        string name = NewName();
        await using var server = Server(name);
        var lines = ReadAsync(server);
        var feature = Path.Combine(Path.GetTempPath(), Secret, "Login.feature");
        var origin = new StepOrigin("When", "I type " + Secret, feature, 7, 12, 5);
        var session = new InMemorySession((command, _, _) => command.Operation == Operation.Click ? throw new InvalidDataException(Secret) : Probe.Complete);
        var before = Environment.GetEnvironmentVariable(EventSender.Variable);
        Environment.SetEnvironmentVariable(EventSender.Variable, name);
        RunResult result;
        try
        {
            var suite = Talos.Configure().WithSessions(new InMemorySessions(session)).Evidence(e => e.Mask("Password")).Build();
            var plan = suite.BusinessCase("XML-001", 2);
            plan.Act(origin, ui => ui.Fill("#Password", Secret).Fill("#User", Secret));
            plan.Act(origin with { Line = 8 }, ui => ui.Click(Secret));
            result = await plan.TryRunAsync().Finishes();
        }
        finally { Environment.SetEnvironmentVariable(EventSender.Variable, before); }
        Assert.AreEqual(Outcome.Failed, result.Status);

        string[] text = await lines.Finishes();
        Assert.AreEqual(8, text.Length);
        Assert.IsFalse(string.Concat(text).Contains(Secret, StringComparison.OrdinalIgnoreCase));
        JsonElement[] json = [.. text.Select(line => JsonDocument.Parse(line).RootElement)];
        CollectionAssert.AreEqual(
            new[] { "attemptStarted", "stepStarted", "stepFinished", "stepStarted", "stepFinished", "stepStarted", "stepFinished", "attemptFinished" },
            json.Select(line => line.GetProperty("type").GetString()).ToArray());
        Assert.IsTrue(json.All(line => line.GetProperty("version").GetInt32() == 1 && line.GetProperty("attempt").GetProperty("caseId").GetString() == "XML-001"));
        Assert.AreEqual("[redacted]", json[1].GetProperty("selector").GetString(), "The suite protects this control.");
        Assert.AreEqual("#User", json[3].GetProperty("selector").GetString());
        Assert.AreEqual("[redacted]", json[5].GetProperty("selector").GetString());
        Assert.AreEqual(("Login.feature", 7, 12), (json[1].GetProperty("source").GetString(), json[1].GetProperty("line").GetInt32(), json[1].GetProperty("row").GetInt32()));
        Assert.AreEqual("Fill", json[1].GetProperty("operation").GetString());
        Assert.AreEqual(new Settings().StepTimeoutMs, json[1].GetProperty("limitMs").GetDouble());
        Assert.AreEqual("InvalidDataException", json[6].GetProperty("state").GetString());
        Assert.AreEqual("Failed", json[7].GetProperty("state").GetString());
    }

    [TestMethod]
    public void LineOf_ALifecycleEvent_HasTheFileNameAndTheCode()
    {
        var phase = new PhaseEvent("Before", 2, "TimeoutException", 12.5, "seed.exe", 41, 3, "CommandTimeout");
        var line = EventSender.LineOf(Event(RunEventKind.Lifecycle) with { Phase = phase, Dropped = 4 }, []);
        Assert.AreEqual(("lifecycle", "Before", 2, "TimeoutException"), (line.Type, line.Phase, line.Order, line.State));
        Assert.AreEqual((12.5, "seed.exe", 41, 3, "CommandTimeout", 4), (line.DurationMs, line.FileName, line.ProcessId, line.ExitCode, line.Cause, line.Dropped));
        Assert.IsNull(line.Operation);
    }

    [TestMethod]
    public void LineOf_TheLastEvent_HasTheManifestAndTheCodeButNotTheMessage()
    {
        var result = new RunResult(Attempt, Outcome.Failed, [], "/evidence/manifest.json", new InvalidOperationException("CommandFailed (exit code 3)."), []);
        var line = EventSender.LineOf(Event(RunEventKind.AttemptFinished) with { Result = result }, []);
        Assert.AreEqual(("Failed", "/evidence/manifest.json", "CommandFailed"), (line.State, line.Manifest, line.Cause));
        Assert.IsNull(line.Dropped);
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("  ")]
    public void From_WithoutAName_SendsNothing(string? name) => Assert.IsNull(EventSender.From(name, []));

    [TestMethod]
    public void Send_WithoutAReader_GivesUpOnceAndFast()
    {
        var pipe = new EventPipe(NewName());
        var watch = Stopwatch.StartNew();
        Assert.ThrowsExactly<IOException>(() => pipe.Send([1]));
        Assert.IsTrue(watch.Elapsed < TimeSpan.FromSeconds(5));
        watch.Restart();
        for (int i = 0; i < 100; i++) Assert.ThrowsExactly<IOException>(() => pipe.Send([1]));
        Assert.IsTrue(watch.Elapsed < EventPipe.Patience, "A closed channel does not wait again.");
    }

    [TestMethod]
    public async Task Send_AReaderThatStopsReading_ClosesTheChannel()
    {
        string name = NewName();
        await using var server = Server(name);
        // Windows ends a write only when the reader takes the bytes, so this reader takes the first one and then stops.
        var first = Task.Run(async () =>
        {
            await server.WaitForConnectionAsync();
            await server.ReadExactlyAsync(new byte[1]);
        });
        var pipe = new EventPipe(name);
        pipe.Send([1]);
        await first.Finishes();
        var block = new byte[64 * 1024];
        Assert.ThrowsExactly<IOException>(() => { for (int i = 0; i < 1000; i++) pipe.Send(block); });
    }

    [TestMethod]
    public async Task Send_AReaderThatLeavesAfterTheSecondStep_KeepsTheResultOfTheRun()
    {
        string name = NewName();
        var server = Server(name);
        var gone = new TaskCompletionSource();
        var reading = Task.Run(async () =>
        {
            await server.WaitForConnectionAsync();
            using var reader = new StreamReader(server, leaveOpen: true);
            for (int i = 0; i < 5; i++) await reader.ReadLineAsync();
            await server.DisposeAsync();
            gone.SetResult();
        });
        var step = new Command(Operation.Click, "#Next", null, [], new("When", "next"));
        var pause = new Command(Operation.Fixture, "fixture", null, [], new("When", "wait"), _ => gone.Task);
        var session = InMemorySession.Immediate();
        var runner = new PlanRunner(new InMemorySessions(session), new RunLimits(), TimeProvider.System) { Observer = EventSender.From(name, []) };
        var result = await runner.ExecuteAsync(Attempt, [step, step, pause, step, step], CancellationToken.None).Finishes();
        await reading.Finishes();
        Assert.AreEqual(Outcome.Passed, result.Status);
        Assert.AreEqual(5, result.Steps.Count);
        Assert.AreEqual(4, session.Calls(Operation.Click));
    }

    private static async Task<string[]> ReadAsync(NamedPipeServerStream server)
    {
        await server.WaitForConnectionAsync();
        using var reader = new StreamReader(server, Encoding.UTF8, leaveOpen: true);
        var lines = new List<string>();
        while (await reader.ReadLineAsync() is { } line)
        {
            lines.Add(line);
            if (line.Contains("\"attemptFinished\"", StringComparison.Ordinal)) break;
        }
        return [.. lines];
    }
}
