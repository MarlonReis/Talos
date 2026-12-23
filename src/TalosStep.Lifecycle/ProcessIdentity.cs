using System.Diagnostics;

namespace TalosStep.Lifecycle;

/// <summary>
/// Who a process is. The process id alone is not enough, because Windows reuses ids. The moment the system created the process and the
/// Windows session of the attempt that started it are kept with it, so a later signal can be checked against what was really started.
/// </summary>
/// <param name="ProcessId">The ID that the system gave to the process.</param>
/// <param name="StartedAtUtc">When the system created the process, in UTC.</param>
/// <param name="SessionId">The Windows session of the attempt.</param>
internal sealed record ProcessIdentity(int ProcessId, DateTimeOffset StartedAtUtc, int SessionId)
{
    /// <summary>Reads the identity of a process that was just started.</summary>
    /// <param name="process">The process.</param>
    /// <param name="sessionId">The Windows session of the attempt.</param>
    /// <returns>The identity.</returns>
    public static ProcessIdentity Capture(Process process, int sessionId) =>
        new(process.Id, new DateTimeOffset(process.StartTime.ToUniversalTime()), sessionId);

    /// <summary>True only while the process is still the one that was started. A different process with a reused id does not match.</summary>
    /// <param name="process">The process to compare.</param>
    /// <returns>True when the ID and the creation time are the same. False when they cannot be read.</returns>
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
/// <param name="process">The process that was started.</param>
/// <param name="identity">Its identity, read right after the start.</param>
internal sealed class OwnedProcess(Process process, ProcessIdentity identity) : IDisposable
{
    /// <summary>The process. It is released with this object.</summary>
    public Process Process { get; } = process;
    /// <summary>The identity read right after the start.</summary>
    public ProcessIdentity Identity { get; } = identity;
    /// <summary>The file of the command. For a script it is the script and not the interpreter.</summary>
    public string? FilePath { get; init; }
    /// <summary>True while the process is still the one that this attempt started.</summary>
    public bool IsOwned => Identity.Matches(Process);
    /// <summary>Releases the handle. It does not end the process.</summary>
    public void Dispose() => Process.Dispose();
}
