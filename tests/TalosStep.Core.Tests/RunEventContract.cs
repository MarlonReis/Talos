using System.Collections.Concurrent;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Core;

namespace TalosStep.Tests;

/// <summary>Keeps the events and tells when the last one arrived.</summary>
internal sealed class RecordingObserver : IRunObserver
{
    private readonly TaskCompletionSource _finished = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public ConcurrentQueue<RunEvent> Events { get; } = new();

    public Task Finished => _finished.Task;

    public void Observe(RunEvent value)
    {
        Events.Enqueue(value);
        if (value.Kind == RunEventKind.AttemptFinished) _finished.TrySetResult();
    }
}

/// <summary>What every executor promises to an observer. The portable runner and the Windows executor use the same checks.</summary>
internal static class RunEventContract
{
    /// <summary>Checks the events of one attempt against its result.</summary>
    public static void Verify(IReadOnlyList<RunEvent> events, RunResult result)
    {
        Assert.IsTrue(events.All(e => e.Attempt == result.Attempt));
        CollectionAssert.AreEqual(Enumerable.Range(1, events.Count).Select(n => (long)n).ToArray(), events.Select(e => e.Sequence).ToArray());
        Assert.AreEqual(RunEventKind.AttemptStarted, events[0].Kind);
        Assert.AreEqual(RunEventKind.AttemptFinished, events[^1].Kind);
        Assert.AreSame(result, events[^1].Result);
        Assert.IsTrue(events.All(e => e.Dropped == 0));

        var steps = events.Where(e => e.Step != null).ToArray();
        Assert.AreEqual(2 * result.Steps.Count, steps.Length);
        for (int i = 0; i < result.Steps.Count; i++)
        {
            RunEvent start = steps[2 * i], end = steps[2 * i + 1];
            Assert.AreEqual(RunEventKind.StepStarted, start.Kind);
            Assert.AreEqual(result.Steps[i] with { DurationMs = 0, State = "Started" }, start.Step);
            Assert.AreEqual(RunEventKind.StepFinished, end.Kind);
            Assert.AreEqual(result.Steps[i], end.Step);
            Assert.IsNull(end.Limit);
        }
        Assert.IsTrue(events.All(e => (e.Phase != null) == (e.Kind == RunEventKind.Lifecycle)));
    }
}
