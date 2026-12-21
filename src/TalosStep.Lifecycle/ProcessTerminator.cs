namespace TalosStep.Lifecycle;

/// <summary>
/// Closes a process politely and, only if it ignores the request, ends it by force. It acts on an owned process only, and it checks the
/// identity of the process first, so a reused process id can never be hit. How a process is ended and awaited can be replaced to
/// reproduce shutdown races deterministically.
/// </summary>
/// <param name="shutdownTimeout">The time to close one process. Half of it is given to the polite request.</param>
/// <param name="terminate">Ends a process by force.</param>
/// <param name="waitForExit">Waits until a process exits.</param>
/// <remarks>
/// <para>How a process is closed:</para>
/// <code language="text">
/// already exited? --> done
/// identity changed? --> ProcessIdentityMismatch
/// ask the main window to close --> exits in half of the limit --> done
///                              \-> still running --> end by force --> wait for the rest
///                                                                 \-> ProcessExitUnconfirmed
/// </code>
/// </remarks>
internal sealed class ProcessTerminator(TimeSpan shutdownTimeout, Action<System.Diagnostics.Process> terminate,
    Func<System.Diagnostics.Process, CancellationToken, Task> waitForExit)
{
    /// <summary>Returns true if the process had to be ended by force. Throws if it was not provably owned or its exit could not be confirmed.</summary>
    /// <param name="owned">The process to close.</param>
    /// <returns>True when it was ended by force. False when it exited by itself or after the polite request.</returns>
    /// <exception cref="InvalidOperationException">The process is no longer the one that was started.</exception>
    /// <exception cref="TimeoutException">The exit could not be confirmed in time.</exception>
    public async Task<bool> StopAsync(OwnedProcess owned)
    {
        var p = owned.Process;
        if (p.HasExited) return false;
        if (!owned.IsOwned) throw new InvalidOperationException("ProcessIdentityMismatch");
        using var total = new CancellationTokenSource(shutdownTimeout);
        try
        {
            p.Refresh();
            if (p.CloseMainWindow())
            {
                using var graceful = CancellationTokenSource.CreateLinkedTokenSource(total.Token);
                graceful.CancelAfter(shutdownTimeout / 2);
                try { await waitForExit(p, graceful.Token).ConfigureAwait(false); }
                // The only token passed is cancelled by the grace period or by the total shutdown limit.
                catch (OperationCanceledException) { }
            }
            if (p.HasExited) return false;
            terminate(p);
            await waitForExit(p, total.Token).ConfigureAwait(false);
            return true;
        }
        catch (InvalidOperationException) when (p.HasExited) { return false; }
        catch (OperationCanceledException) when (total.IsCancellationRequested)
        {
            if (!p.HasExited) throw new TimeoutException("ProcessExitUnconfirmed");
            return true;
        }
    }
}
