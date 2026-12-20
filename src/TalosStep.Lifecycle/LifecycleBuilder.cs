namespace TalosStep.Lifecycle;

internal sealed record ProcessCommand(string FilePath, string[] Args)
{
    public static ProcessCommand Create(string filePath, string[]? args)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        if (!Path.IsPathFullyQualified(filePath))
            throw new ArgumentException("Provide an absolute path.", nameof(filePath));
        var copy = args?.ToArray() ?? Array.Empty<string>();
        if (copy.Any(a => a is null || a.Contains('\0')))
            throw new ArgumentException("An argument is invalid.", nameof(args));
        return new(Path.GetFullPath(filePath), copy);
    }
    public bool IsScript => FilePath.EndsWith(".sh", StringComparison.OrdinalIgnoreCase);

    public void Validate(bool allowScript)
    {
        if (!(allowScript && IsScript) &&
            !FilePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("The file extension is not supported for this operation.");
        if (!File.Exists(FilePath)) throw new FileNotFoundException("File not found.", FilePath);
    }
}

internal enum StepKind { RunOnce, Pause, FixedDelay, Window, Condition }
internal sealed record SetupStep(StepKind Kind, ProcessCommand? Command, TimeSpan Duration,
    string? Title = null, Func<bool>? Condition = null, Func<CancellationToken,Task<bool>>? AsyncCondition = null);

public sealed class SetupBuilder
{
    internal readonly List<SetupStep> Steps = new();
    internal SetupBuilder() { }

    internal SetupBuilder Add(SetupStep step)
    {
        Steps.Add(step);
        return this;
    }

    public SetupBuilder Run(string filePath, params string[] args) =>
        Add(new(StepKind.RunOnce, ProcessCommand.Create(filePath, args), default));

    public ReadinessBuilder Start(string filePath, params string[] args) =>
        new(this, ProcessCommand.Create(filePath, args));

    public SetupBuilder WaitFor(TimeSpan duration) =>
        Add(new(StepKind.Pause, null, LifecycleBuilder.ValidateTimeout(duration)));

    // Observe an external dependency without taking ownership.
    public SetupBuilder WaitUntil(Func<CancellationToken,Task<bool>> isReady, TimeSpan timeout) =>
        Add(new(StepKind.Condition, null, LifecycleBuilder.ValidateTimeout(timeout),
            AsyncCondition: isReady ?? throw new ArgumentNullException(nameof(isReady))));

    public SetupBuilder WaitUntil(Func<bool> isReady, TimeSpan timeout) =>
        Add(new(StepKind.Condition, null, LifecycleBuilder.ValidateTimeout(timeout),
            Condition: isReady ?? throw new ArgumentNullException(nameof(isReady))));
}

public sealed class ReadinessBuilder
{
    private readonly SetupBuilder _steps;
    private readonly ProcessCommand _command;
    private bool _configured;

    internal ReadinessBuilder(SetupBuilder steps, ProcessCommand command) =>
        (_steps, _command) = (steps, command);

    private SetupBuilder Add(SetupStep step)
    {
        if (_configured) throw new InvalidOperationException("A readiness check has already been configured.");
        _configured = true;
        return _steps.Add(step);
    }

    public SetupBuilder WaitFor(TimeSpan duration) =>
        Add(new(StepKind.FixedDelay, _command, LifecycleBuilder.ValidateTimeout(duration)));

    public SetupBuilder WaitForWindow(string title, TimeSpan timeout)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        if (_command.IsScript) throw new ArgumentException("Start the executable directly to check its main window.");
        return Add(new(StepKind.Window, _command, LifecycleBuilder.ValidateTimeout(timeout), title));
    }

    public SetupBuilder WaitUntil(Func<CancellationToken,Task<bool>> isReady, TimeSpan timeout) =>
        Add(new(StepKind.Condition, _command, LifecycleBuilder.ValidateTimeout(timeout),
            AsyncCondition: isReady ?? throw new ArgumentNullException(nameof(isReady))));

    public SetupBuilder WaitUntil(Func<bool> isReady, TimeSpan timeout) =>
        Add(new(StepKind.Condition, _command, LifecycleBuilder.ValidateTimeout(timeout),
            Condition: isReady ?? throw new ArgumentNullException(nameof(isReady))));
}

public sealed class TeardownBuilder
{
    internal readonly List<ProcessCommand> Steps = new();
    internal TeardownBuilder() { }
    public TeardownBuilder Run(string filePath, params string[] args)
    {
        Steps.Add(ProcessCommand.Create(filePath, args));
        return this;
    }
}

public sealed class LifecycleBuilder
{
    private readonly List<SetupStep> _beforeLaunch = new();
    private readonly List<ProcessCommand> _afterExit = new();
    private ProcessCommand? _bash;
    private TimeSpan _attemptTimeout = TimeSpan.FromSeconds(120);
    private TimeSpan _commandTimeout = TimeSpan.FromSeconds(30);
    private TimeSpan _shutdownTimeout = TimeSpan.FromSeconds(15);

    internal LifecycleBuilder() { }
    internal static TimeSpan ValidateTimeout(TimeSpan value) =>
        value > TimeSpan.Zero && value <= TimeSpan.FromDays(1)
            ? value : throw new ArgumentOutOfRangeException(nameof(value), "The timeout must be positive and cannot exceed 24 hours.");

    public LifecycleBuilder UseBash(string path)
    {
        _bash = ProcessCommand.Create(path, null);
        return this;
    }

    public LifecycleBuilder Timeouts(TimeSpan attemptTimeout, TimeSpan commandTimeout, TimeSpan shutdownTimeout)
    {
        (_attemptTimeout, _commandTimeout, _shutdownTimeout) = (ValidateTimeout(attemptTimeout), ValidateTimeout(commandTimeout), ValidateTimeout(shutdownTimeout));
        return this;
    }

    public LifecycleBuilder BeforeLaunch(Func<SetupBuilder, SetupBuilder> configure)
    {
        var steps = new SetupBuilder();
        if (!ReferenceEquals(configure(steps), steps))
            throw new ArgumentException("Return the supplied setup builder.");
        _beforeLaunch.AddRange(steps.Steps);
        return this;
    }

    public LifecycleBuilder AfterExit(Func<TeardownBuilder, TeardownBuilder> configure)
    {
        var steps = new TeardownBuilder();
        if (!ReferenceEquals(configure(steps), steps))
            throw new ArgumentException("Return the supplied teardown builder.");
        _afterExit.AddRange(steps.Steps);
        return this;
    }

    public ApplicationLifecycle Build() => new(_beforeLaunch.ToArray(), _afterExit.ToArray(),
        _bash, _attemptTimeout, _commandTimeout, _shutdownTimeout);
}
