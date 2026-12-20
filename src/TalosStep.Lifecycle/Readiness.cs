using System.Diagnostics;

namespace TalosStep.Lifecycle;

/// <summary>
/// Waits for one setup step to be ready. It asks at once, then again until the deadline. It never starts, stops or owns a process.
/// A dependency that exits while it is awaited fails the wait, so a helper that left early can never look ready.
/// </summary>
internal static class Readiness
{
    private static readonly TimeSpan _pollInterval = TimeSpan.FromMilliseconds(200);

    /// <summary>True from the exact moment the limit is reached.</summary>
    internal static bool IsExpired(TimeSpan elapsed, TimeSpan limit) => elapsed >= limit;

    /// <summary>How long to wait before the next look: the poll interval, but never longer than the time that is left.</summary>
    internal static TimeSpan Pause(TimeSpan remaining) => TimeSpan.FromTicks(Math.Min(remaining.Ticks, _pollInterval.Ticks));

    public static void CheckDependencies(IReadOnlyList<OwnedProcess> dependencies)
    {
        foreach (var dependency in dependencies)
            if (dependency.Process.HasExited)
                throw new InvalidOperationException($"DependencyExited (PID {dependency.Identity.ProcessId}, exit code {dependency.Process.ExitCode}).");
    }

    private static bool IsWindowReady(Process process, string title)
    {
        // Only the window of this process counts. A window with the same title in another process is not looked at.
        // An exited process reports no window. The next dependency check names the exit.
        process.Refresh();
        return process.MainWindowHandle != IntPtr.Zero &&
            string.Equals(process.MainWindowTitle, title, StringComparison.Ordinal);
    }

    public static async Task WaitAsync(SetupStep step, Process? process, IReadOnlyList<OwnedProcess> dependencies, CancellationToken ct)
    {
        var startedAt = Stopwatch.GetTimestamp();
        bool isDelay = step.Kind is StepKind.FixedDelay or StepKind.Pause;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            CheckDependencies(dependencies);
            var elapsed = Stopwatch.GetElapsedTime(startedAt);
            if (IsExpired(elapsed, step.Duration))
            {
                if (isDelay) return;
                throw new TimeoutException("DependencyTimeout");
            }
            var remaining = step.Duration - elapsed;
            // Poll only the condition. Keep the predicate fast and free of side effects.
            if (!isDelay)
            {
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
                deadline.CancelAfter(remaining);
                bool isReady;
                try
                {
                    isReady = step.AsyncCondition is { } check
                        ? await check(deadline.Token).WaitAsync(deadline.Token).ConfigureAwait(false)
                        : step.Kind == StepKind.Window
                    ? IsWindowReady(process!, step.Title!)
                    : step.Condition!();
                }
                catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
                {
                    throw new TimeoutException("DependencyTimeout", ex);
                }
                ct.ThrowIfCancellationRequested();
                if (IsExpired(Stopwatch.GetElapsedTime(startedAt), step.Duration))
                    throw new TimeoutException("DependencyTimeout");
                if (isReady) return;
            }
            await Task.Delay(Pause(remaining), ct).ConfigureAwait(false);
        }
    }
}
