namespace TalosStep.Lifecycle;

/// <summary>
/// Checks every file of a run before any process starts. A run that cannot work fails here, with nothing started and nothing written.
/// </summary>
internal static class LaunchValidator
{
    /// <summary>Checks the application, every command and the interpreter that a script needs.</summary>
    /// <param name="target">The application.</param>
    /// <param name="beforeLaunch">The setup steps. Steps without a command are skipped.</param>
    /// <param name="afterExit">The commands after the exit.</param>
    /// <param name="interpreter">The interpreter for scripts, or null.</param>
    /// <exception cref="ArgumentException">A file type is not supported.</exception>
    /// <exception cref="FileNotFoundException">A file does not exist.</exception>
    /// <exception cref="InvalidOperationException">There is a script and no interpreter.</exception>
    public static void Validate(ProcessCommand target, IEnumerable<SetupStep> beforeLaunch, IEnumerable<ProcessCommand> afterExit, ProcessCommand? interpreter)
    {
        // The application must be an executable. Setup and cleanup may also be scripts, if the consumer named an interpreter.
        target.Validate(false);
        var commands = beforeLaunch.Select(step => step.Command).OfType<ProcessCommand>().Concat(afterExit);
        foreach (var command in commands)
        {
            command.Validate(true);
            if (!command.IsScript) continue;
            // The strict profile has no interpreter. A script then fails here, before anything has an effect.
            if (interpreter == null) throw new InvalidOperationException("Call UseBash with an authorized interpreter before running .sh files.");
            interpreter.Validate(false);
        }
    }
}
