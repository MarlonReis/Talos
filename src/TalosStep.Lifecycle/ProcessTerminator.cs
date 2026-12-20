namespace TalosStep.Lifecycle;

/// <summary>
/// Closes a process politely and, only if it ignores the request, ends it by force. It acts on an owned process only, and it checks the
/// identity of the process first, so a reused process id can never be hit. How a process is ended and awaited can be replaced to
/// reproduce shutdown races deterministically.
/// </summary>
internal sealed class ProcessTerminator(TimeSpan shutdownTimeout, Action<System.Diagnostics.Process> terminate,
    Func<System.Diagnostics.Process, CancellationToken, Task> waitForExit)
{
    /// <summary>Returns true if the process had to be ended by force. Throws if it was not provably owned or its exit could not be confirmed.</summary>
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
