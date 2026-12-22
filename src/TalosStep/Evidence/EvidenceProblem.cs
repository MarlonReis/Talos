namespace TalosStep;

/// <summary>
/// Turns any failure while producing evidence into one stable problem. The message is fixed English text with the code <c>EvidenceUnavailable</c>.
/// The original exception stays as the inner cause, and nothing from a window, a file name or an operating system message is copied into the message.
/// </summary>
internal static class EvidenceProblem
{
    /// <summary>The stable code at the start of every evidence message.</summary>
    internal const string Code="EvidenceUnavailable";
    /// <summary>The key of <see cref="Exception.Data"/> that holds the evidence problems of a failure.</summary>
    private const string ProblemsKey="EvidenceProblems";

    /// <summary>The disk is full when a write fails with ERROR_DISK_FULL (112) or ERROR_HANDLE_DISK_FULL (39).</summary>
    /// <param name="cause">The failure to look at.</param>
    /// <returns>True when the failure means that there is no space left.</returns>
    internal static bool IsDiskFull(Exception cause)
    {
        var io=cause as IOException;
        return io!=null && (io.HResult & 0xFFFF) is 112 or 39;
    }

    /// <summary>Turns a failure into an evidence problem. A failure that already is one is returned as it is.</summary>
    /// <param name="cause">The original failure.</param>
    /// <returns>The problem, with its code in <see cref="Exception.Data"/>.</returns>
    internal static InfrastructureException From(Exception cause)
    {
        var known=cause as InfrastructureException;
        var problem=known!=null && known.Message.StartsWith(Code,StringComparison.Ordinal)
            ? known
            : new InfrastructureException(Code+": "+(IsDiskFull(cause) ? "the disk is full." : "the evidence could not be produced."),cause);
        problem.Data["Code"]=Code;
        return problem;
    }

    /// <summary>Adds a problem to a failure that already happened, so the first cause stays the primary one.</summary>
    /// <param name="primary">The failure that came first.</param>
    /// <param name="problem">The evidence problem to add.</param>
    internal static void Attach(Exception primary,InfrastructureException problem)
    {
        var current=primary.Data[ProblemsKey] as Exception[] ?? Array.Empty<Exception>();
        primary.Data[ProblemsKey]=current.Append(problem).ToArray();
    }

    /// <summary>Reads the evidence problems that were added to a failure.</summary>
    /// <param name="primary">The failure that came first.</param>
    /// <returns>The problems, in order, or an empty list.</returns>
    internal static IReadOnlyList<Exception> Attached(Exception primary)=>primary.Data[ProblemsKey] as Exception[] ?? Array.Empty<Exception>();
}
