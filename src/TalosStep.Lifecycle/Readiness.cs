using System.Diagnostics;

namespace TalosStep.Lifecycle;

/// <summary>
/// Waits for one setup step to be ready. It asks at once, then again until the deadline. It never starts, stops or owns a process.
/// A dependency that exits while it is awaited fails the wait, so a helper that left early can never look ready.
/// </summary>
internal static class Readiness
{
    /// <summary>The pause between two looks.</summary>
    private static readonly TimeSpan _pollInterval = TimeSpan.FromMilliseconds(200);

    /// <summary>True from the exact moment the limit is reached.</summary>
    /// <param name="elapsed">The time that passed.</param>
    /// <param name="limit">The time allowed.</param>
    /// <returns>True when no time is left.</returns>
    internal static bool IsExpired(TimeSpan elapsed, TimeSpan limit) => elapsed >= limit;

    /// <summary>How long to wait before the next look: the poll interval, but never longer than the time that is left.</summary>
    /// <param name="remaining">The time that is left.</param>
    /// <returns>The time to wait.</returns>
    internal static TimeSpan Pause(TimeSpan remaining) => TimeSpan.FromTicks(Math.Min(remaining.Ticks, _pollInterval.Ticks));

    /// <summary>Fails when a dependency that should be running has exited.</summary>
    /// <param name="dependencies">The dependencies started so far.</param>
    /// <exception cref="InvalidOperationException">One of them exited. The message has its process ID and exit code.</exception>
    public static void CheckDependencies(IReadOnlyList<OwnedProcess> dependencies)
    {
        foreach (var dependency in dependencies)
            if (dependency.Process.HasExited)
                throw new InvalidOperationException($"DependencyExited (PID {dependency.Identity.ProcessId}, exit code {dependency.Process.ExitCode}).");
    }

    /// <summary>Looks once for the main window of a process.</summary>
    /// <param name="process">The dependency.</param>
    /// <param name="title">The exact title.</param>
    /// <returns>True when the main window of this process has the title.</returns>
    private static bool IsWindowReady(Process process, string title)
    {
        // Only the window of this process counts. A window with the same title in another process is not looked at.
        // An exited process reports no window. The next dependency check names the exit.
        process.Refresh();
        return process.MainWindowHandle != IntPtr.Zero &&
            string.Equals(process.MainWindowTitle, title, StringComparison.Ordinal);
    }

    /// <summary>Waits until a step is ready, or until its delay has passed.</summary>
    /// <param name="step">The step to wait for.</param>
    /// <param name="process">The dependency of the step, or null.</param>
    /// <param name="dependencies">Every dependency started so far. All of them must stay alive.</param>
    /// <param name="ct">The token of the attempt.</param>
    /// <returns>A task that ends when the step is ready.</returns>
    /// <exception cref="TimeoutException">The step was not ready in time.</exception>
    /// <exception cref="InvalidOperationException">A dependency exited.</exception>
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
