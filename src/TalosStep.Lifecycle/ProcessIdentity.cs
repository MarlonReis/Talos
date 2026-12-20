using System.Diagnostics;

namespace TalosStep.Lifecycle;

/// <summary>
/// Who a process is. The process id alone is not enough, because Windows reuses ids. The moment the system created the process and the
/// Windows session of the attempt that started it are kept with it, so a later signal can be checked against what was really started.
/// </summary>
internal sealed record ProcessIdentity(int ProcessId, DateTimeOffset StartedAtUtc, int SessionId)
{
    public static ProcessIdentity Capture(Process process, int sessionId) =>
        new(process.Id, new DateTimeOffset(process.StartTime.ToUniversalTime()), sessionId);

    /// <summary>True only while the process is still the one that was started. A different process with a reused id does not match.</summary>
    public bool Matches(Process process)
    {
        try
        {
            return process.Id == ProcessId && new DateTimeOffset(process.StartTime.ToUniversalTime()) == StartedAtUtc;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }
}

/// <summary>A process this attempt started, together with the identity that proves it. Only an owned process may be stopped by force.</summary>
internal sealed class OwnedProcess(Process process, ProcessIdentity identity) : IDisposable
{
    public Process Process { get; } = process;
    public ProcessIdentity Identity { get; } = identity;
    public bool IsOwned => Identity.Matches(Process);
    public void Dispose() => Process.Dispose();
}
