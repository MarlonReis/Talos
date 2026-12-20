namespace TalosStep.Lifecycle;

/// <summary>
/// Checks every file of a run before any process starts. A run that cannot work fails here, with nothing started and nothing written.
/// </summary>
internal static class LaunchValidator
{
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
