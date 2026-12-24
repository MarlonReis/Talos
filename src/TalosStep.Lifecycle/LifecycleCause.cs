namespace TalosStep.Lifecycle;

/// <summary>The fixed codes of the failures that a lifecycle reports. They hold no path, argument or output.</summary>
public static class LifecycleCause
{
    /// <summary>Every code. The message of a failure starts with one of them.</summary>
    private static readonly string[] _codes =
    [
        "CommandFailed", "CommandTimeout", "DependencyExited", "DependencyTimeout", "ApplicationFailed", "ApplicationForcedExit",
        "ProcessExitUnconfirmed", "ApplicationAlreadyRunning", "AttemptTimeout",
    ];

    /// <summary>Finds the code of a failure.</summary>
    /// <param name="error">The failure, or null.</param>
    /// <returns>The code, or null when the failure is not one of the lifecycle. The rest of the message is never returned.</returns>
    /// <example>
    /// Explain a failure without showing its message.
    /// <code language="csharp">
    /// string? code = LifecycleCause.Of(new TimeoutException("CommandTimeout"));   // "CommandTimeout"
    /// </code>
    /// </example>
    public static string? Of(Exception? error) =>
        error == null ? null : _codes.FirstOrDefault(code => error.Message == code || error.Message.StartsWith(code + " ", StringComparison.Ordinal));
}
