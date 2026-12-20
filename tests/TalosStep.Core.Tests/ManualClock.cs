using Microsoft.VisualStudio.TestTools.UnitTesting;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace TalosStep.Tests;

/// <summary>A deterministic clock. Time moves only when a test calls <see cref="Advance"/>.</summary>
internal sealed class ManualClock : TimeProvider
{
    private readonly List<ManualTimer> _timers = [];
    private long _now;

    /// <summary>The due time of every timer that was created, in creation order. It shows how long a wait was asked to last.</summary>
    public List<TimeSpan> DueTimes { get; } = [];

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => Volatile.Read(ref _now);
    public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddTicks(GetTimestamp());

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new ManualTimer(this, callback, state);
        DueTimes.Add(dueTime);
        timer.Change(dueTime, period);
        lock (_timers) _timers.Add(timer);
        return timer;
    }

    /// <summary>Moves time forward and fires every timer that becomes due, in due-time order.</summary>
    public void Advance(TimeSpan by)
    {
        long target = GetTimestamp() + by.Ticks;
        while (true)
        {
            ManualTimer? next;
            lock (_timers)
                next = _timers.Where(t => t.Due.HasValue && t.Due.Value <= target).OrderBy(t => t.Due).FirstOrDefault();
            if (next == null) break;
            Volatile.Write(ref _now, Math.Max(GetTimestamp(), next.Due!.Value));
            next.Fire();
        }
        Volatile.Write(ref _now, target);
    }

    /// <summary>Advances time in small steps until the task finishes. Fails if the task never completes.</summary>
    public async Task PumpAsync(Task task, TimeSpan step)
    {
        var guard = Stopwatch.StartNew();
        while (!task.IsCompleted)
        {
            if (guard.Elapsed > TimeSpan.FromSeconds(10)) Assert.Fail("The task did not complete while time advanced.");
            Advance(step);
            await Task.Delay(1);
        }
    }

    private sealed class ManualTimer(ManualClock clock, TimerCallback callback, object? state) : ITimer
    {
        private TimeSpan _period = Timeout.InfiniteTimeSpan;
        public long? Due { get; private set; }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            _period = period;
            Due = dueTime == Timeout.InfiniteTimeSpan ? null : clock.GetTimestamp() + dueTime.Ticks;
            return true;
        }

        public void Fire()
        {
            Due = _period == Timeout.InfiniteTimeSpan || _period == TimeSpan.Zero ? null : clock.GetTimestamp() + _period.Ticks;
            callback(state);
        }

        public void Dispose() => Due = null;
        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>Turns a hang or an unexpected exception into a failed assertion, so a defect is reported by the test that found it and never stalls the run.</summary>
internal static class Expect
{
    // One hang already fails the run. The tests after it wait less, so a defect that hangs many tests is still reported quickly.
    private static TimeSpan _limit = TimeSpan.FromSeconds(5);

    /// <summary>Waits for a task that should finish without any more help. The limit is real time, so it also works when the test owns the clock.</summary>
    public static async Task Finishes(this Task task)
    {
        if (await Task.WhenAny(task, Task.Delay(_limit)).ConfigureAwait(false) != task)
        {
            _limit = TimeSpan.FromMilliseconds(500);
            Assert.Fail("The task did not finish.");
        }
        await task.ConfigureAwait(false);
    }

    /// <inheritdoc cref="Finishes(Task)"/>
    public static async Task<T> Finishes<T>(this Task<T> task)
    {
        await Finishes((Task)task).ConfigureAwait(false);
        return await task.ConfigureAwait(false);
    }

    /// <summary>Returns the result of asynchronous work that must not throw.</summary>
    public static async Task<T> SucceedsAsync<T>(Func<Task<T>> action)
    {
        try { return await action().ConfigureAwait(false); }
        catch (Exception failure) when (failure is not UnitTestAssertException)
        {
            Assert.Fail("No exception was expected, but " + failure.GetType().Name + " was thrown: " + failure.Message);
            throw;
        }
    }

    /// <inheritdoc cref="SucceedsAsync{T}(Func{Task{T}})"/>
    public static Task SucceedsAsync(Func<Task> action) => SucceedsAsync(async () =>
    {
        await action().ConfigureAwait(false);
        return true;
    });

    /// <summary>Returns the result of an action that must not throw.</summary>
    public static T Succeeds<T>(Func<T> action)
    {
        try { return action(); }
        catch (Exception failure) when (failure is not UnitTestAssertException)
        {
            Assert.Fail("No exception was expected, but " + failure.GetType().Name + " was thrown: " + failure.Message);
            throw;
        }
    }
}

/// <summary>
/// The context of a caller that owns one thread, such as a window. The framework must never continue on it, because a caller that blocks while it
/// waits would then wait for ever.
/// </summary>
internal sealed class CallerContext : SynchronizationContext
{
    // The flow of the work carries the context. Every continuation puts it back on the thread it runs on, so a later wait meets it as well.
    // Each time it is a new context that counts for the same caller. A wait that ends on the context it started on continues in place without a post,
    // so one shared instance would hide the very continuation this looks for.
    private static readonly AsyncLocal<CallerContext?> _flow = new(change =>
        SetSynchronizationContext(change.CurrentValue is { } caller ? new CallerContext(caller) : null));
    private readonly CallerContext? _counter;
    private int _posts;

    private CallerContext(CallerContext? counter = null) => _counter = counter;

    public override void Post(SendOrPostCallback callback, object? state)
    {
        Interlocked.Increment(ref (_counter ?? this)._posts);
        ThreadPool.QueueUserWorkItem(_ => callback(state));
    }

    /// <summary>
    /// Starts the work on a caller context, then releases what the work is waiting for and returns how many times it tried to continue on that context.
    /// Everything before the wait under test must finish at once, because the context is only seen by the first wait that is really pending.
    /// </summary>
    public static async Task<int> CountContinuationsAsync(Func<Task> start, Action release)
    {
        var caller = new CallerContext();
        var previous = Current;
        Task work;
        SetSynchronizationContext(caller);
        try { work = start(); }
        finally { SetSynchronizationContext(previous); }
        Assert.IsFalse(work.IsCompleted, "The work must still be waiting, or nothing is proven.");
        release();
        await work.Finishes().ConfigureAwait(false);
        return Volatile.Read(ref caller._posts);
    }

    /// <summary>
    /// Runs the whole work for a caller context that follows it into every continuation and returns how many times the work tried to continue on that
    /// context. Unlike <see cref="CountContinuationsAsync"/> it also sees the waits after the first one. The delegates of the work must not wait on
    /// their own without <c>ConfigureAwait(false)</c>, because those waits would be counted too.
    /// </summary>
    public static async Task<int> CountAllContinuationsAsync(Func<Task> start)
    {
        var caller = new CallerContext();
        var work = Task.Run(() =>
        {
            _flow.Value = caller;
            return start();
        });
        if (await Task.WhenAny(work, Task.Delay(TimeSpan.FromSeconds(60))).ConfigureAwait(false) != work) Assert.Fail("The work did not finish.");
        await work.ConfigureAwait(false);
        return Volatile.Read(ref caller._posts);
    }
}
