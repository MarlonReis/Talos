namespace TalosStep.Lifecycle;

/// <summary>A file to start and its arguments. Use <see cref="Create"/>, which checks both.</summary>
/// <param name="FilePath">The absolute path of the file.</param>
/// <param name="Args">The arguments. They are passed one by one and never joined into a command line.</param>
internal sealed record ProcessCommand(string FilePath, string[] Args)
{
    /// <summary>Creates a command from values of the caller. It does not look at the disk.</summary>
    /// <param name="filePath">The absolute path of the file.</param>
    /// <param name="args">The arguments, or null. They are copied, so a later change has no effect.</param>
    /// <returns>The command, with a normalized path.</returns>
    /// <exception cref="ArgumentException">The path is blank or relative, or an argument is null or has a null character.</exception>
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

    /// <summary>True for a <c>.sh</c> file, which needs an interpreter.</summary>
    public bool IsScript => FilePath.EndsWith(".sh", StringComparison.OrdinalIgnoreCase);

    /// <summary>Checks the file type and that the file exists.</summary>
    /// <param name="allowScript">True when a <c>.sh</c> file is accepted besides an <c>.exe</c> file.</param>
    /// <exception cref="ArgumentException">The file type is not supported.</exception>
    /// <exception cref="FileNotFoundException">The file does not exist.</exception>
    public void Validate(bool allowScript)
    {
        if (!(allowScript && IsScript) &&
            !FilePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("The file extension is not supported for this operation.");
        if (!File.Exists(FilePath)) throw new FileNotFoundException("File not found.", FilePath);
    }
}

/// <summary>The kinds of setup step.</summary>
internal enum StepKind
{
    /// <summary>Run a command and wait until it exits with code 0.</summary>
    RunOnce,
    /// <summary>Wait for a time without starting anything.</summary>
    Pause,
    /// <summary>Start a dependency and watch it for a time.</summary>
    FixedDelay,
    /// <summary>Start a dependency and wait for its main window.</summary>
    Window,
    /// <summary>Wait until a callback returns true. A dependency may be started first.</summary>
    Condition,
}

/// <summary>One step before the launch.</summary>
/// <param name="Kind">What the step does.</param>
/// <param name="Command">The file to start, or null when the step only waits.</param>
/// <param name="Duration">The delay or the time limit. <see cref="StepKind.RunOnce"/> does not use it.</param>
/// <param name="Title">The exact window title of a <see cref="StepKind.Window"/> step.</param>
/// <param name="Condition">The synchronous check of a <see cref="StepKind.Condition"/> step, or null.</param>
/// <param name="AsyncCondition">The asynchronous check of a <see cref="StepKind.Condition"/> step, or null.</param>
internal sealed record SetupStep(StepKind Kind, ProcessCommand? Command, TimeSpan Duration,
    string? Title = null, Func<bool>? Condition = null, Func<CancellationToken,Task<bool>>? AsyncCondition = null);

/// <summary>Collects the steps that run before the application starts. They run in the order they are written.</summary>
/// <remarks>
/// <para>Which method to choose:</para>
/// <code language="text">
/// Must it end before the application starts?       Run(path, args)
/// Must it stay open while the application runs?    Start(path, args) + one readiness rule
/// Does someone else own it?                        WaitUntil(check, timeout)
/// Is there nothing to check?                       WaitFor(duration)
/// </code>
/// <para>
/// <b>Tip:</b> Prefer <c>WaitUntil</c> to <c>WaitFor</c>. A check ends as soon as the resource is ready, and a fixed pause is always
/// too long or too short.
/// </para>
/// </remarks>
public sealed class SetupBuilder
{
    /// <summary>The steps so far, in order.</summary>
    internal readonly List<SetupStep> Steps = new();
    /// <summary>Creates an empty list of steps. Only <see cref="LifecycleBuilder.BeforeLaunch"/> calls it.</summary>
    internal SetupBuilder() { }

    /// <summary>Adds a step that was already checked.</summary>
    /// <param name="step">The step to add.</param>
    /// <returns>This builder.</returns>
    internal SetupBuilder Add(SetupStep step)
    {
        Steps.Add(step);
        return this;
    }

    /// <summary>Adds a command that must exit with code 0 before the next step starts.</summary>
    /// <param name="filePath">The absolute path of an <c>.exe</c> file. A <c>.sh</c> file needs <see cref="LifecycleBuilder.UseBash"/>.</param>
    /// <param name="args">The arguments, one for each value. Do not add quotation marks.</param>
    /// <returns>This builder, so calls can be chained.</returns>
    /// <exception cref="ArgumentException">The path is blank or relative, or an argument is null or has a null character.</exception>
    /// <remarks>Each command has its own time limit. Its output is thrown away.</remarks>
    /// <example>
    /// Prepare the database.
    /// <code language="csharp">
    /// var lifecycle = ApplicationLifecycle.Configure()
    ///     .BeforeLaunch(setup => setup.Run(@"C:\QA\Seed.exe", "--file", @"C:\QA\test data.json"))
    ///     .Build();
    /// </code>
    /// </example>
    public SetupBuilder Run(string filePath, params string[] args) =>
        Add(new(StepKind.RunOnce, ProcessCommand.Create(filePath, args), default));

    /// <summary>Starts a dependency that stays open while the application runs. Choose one readiness rule next.</summary>
    /// <param name="filePath">The absolute path of an <c>.exe</c> file. A <c>.sh</c> file needs <see cref="LifecycleBuilder.UseBash"/>.</param>
    /// <param name="args">The arguments, one for each value. Do not add quotation marks.</param>
    /// <returns>A builder that asks how to know that the dependency is ready.</returns>
    /// <exception cref="ArgumentException">The path is blank or relative, or an argument is null or has a null character.</exception>
    /// <remarks>
    /// The step is added only when a readiness rule is chosen. A <c>Start</c> without a rule does nothing. The attempt owns the process
    /// and closes it at the end.
    /// </remarks>
    /// <example>
    /// Start a server and wait until its marker file exists.
    /// <code language="csharp">
    /// var lifecycle = ApplicationLifecycle.Configure()
    ///     .BeforeLaunch(setup => setup
    ///         .Start(@"C:\QA\Server.exe", "--port", "5000")
    ///         .WaitUntil(() => File.Exists(@"C:\QA\server.ready"), TimeSpan.FromSeconds(20)))
    ///     .Build();
    /// </code>
    /// </example>
    public ReadinessBuilder Start(string filePath, params string[] args) =>
        new(this, ProcessCommand.Create(filePath, args));

    /// <summary>Adds a fixed pause.</summary>
    /// <param name="duration">The length of the pause, above zero and at most 24 hours.</param>
    /// <returns>This builder, so calls can be chained.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="duration"/> is out of range.</exception>
    /// <remarks><b>Tip:</b> Use it only when there is nothing to check.</remarks>
    public SetupBuilder WaitFor(TimeSpan duration) =>
        Add(new(StepKind.Pause, null, LifecycleBuilder.ValidateTimeout(duration)));

    // Observe an external dependency without taking ownership.
    /// <summary>Waits for something that this plan did not start, with an asynchronous check.</summary>
    /// <param name="isReady">
    /// Returns true when the resource is ready. It must observe its token. It is called at once and then about every 200 ms.
    /// </param>
    /// <param name="timeout">The time limit, above zero and at most 24 hours.</param>
    /// <returns>This builder, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="isReady"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeout"/> is out of range.</exception>
    /// <remarks>The plan never closes the resource. An exception in the check fails the attempt at once, so return false for "not yet".</remarks>
    /// <example>
    /// Wait for a web service.
    /// <code language="csharp">
    /// using var http = new HttpClient();
    /// var lifecycle = ApplicationLifecycle.Configure()
    ///     .BeforeLaunch(setup => setup.WaitUntil(async token =>
    ///     {
    ///         try { return (await http.GetAsync("http://localhost:5000/health", token)).IsSuccessStatusCode; }
    ///         catch (HttpRequestException) { return false; }
    ///     }, TimeSpan.FromSeconds(30)))
    ///     .Build();
    /// </code>
    /// </example>
    public SetupBuilder WaitUntil(Func<CancellationToken,Task<bool>> isReady, TimeSpan timeout) =>
        Add(new(StepKind.Condition, null, LifecycleBuilder.ValidateTimeout(timeout),
            AsyncCondition: isReady ?? throw new ArgumentNullException(nameof(isReady))));

    /// <summary>Waits for something that this plan did not start, with a synchronous check.</summary>
    /// <param name="isReady">
    /// Returns true when the resource is ready. It must be fast and change nothing, because it is repeated about every 200 ms and
    /// cannot be interrupted.
    /// </param>
    /// <param name="timeout">The time limit, above zero and at most 24 hours.</param>
    /// <returns>This builder, so calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="isReady"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeout"/> is out of range.</exception>
    /// <example>
    /// Wait for a file.
    /// <code language="csharp">
    /// var lifecycle = ApplicationLifecycle.Configure()
    ///     .BeforeLaunch(setup => setup.WaitUntil(() => File.Exists(@"C:\QA\license.dat"), TimeSpan.FromSeconds(10)))
    ///     .Build();
    /// </code>
    /// </example>
    public SetupBuilder WaitUntil(Func<bool> isReady, TimeSpan timeout) =>
        Add(new(StepKind.Condition, null, LifecycleBuilder.ValidateTimeout(timeout),
            Condition: isReady ?? throw new ArgumentNullException(nameof(isReady))));
}

/// <summary>Asks how to know that a dependency started with <see cref="SetupBuilder.Start"/> is ready. Choose exactly one rule.</summary>
/// <remarks>
/// A dependency that exits while it is awaited fails the attempt with <c>DependencyExited</c>. One that is not ready in time fails it
/// with <c>DependencyTimeout</c>.
/// </remarks>
public sealed class ReadinessBuilder
{
    /// <summary>The list that receives the step.</summary>
    private readonly SetupBuilder _steps;
    /// <summary>The dependency to start.</summary>
    private readonly ProcessCommand _command;
    /// <summary>True after a rule was chosen.</summary>
    private bool _configured;

    /// <summary>Creates the question for one dependency.</summary>
    /// <param name="steps">The list that receives the step.</param>
    /// <param name="command">The dependency to start.</param>
    internal ReadinessBuilder(SetupBuilder steps, ProcessCommand command) =>
        (_steps, _command) = (steps, command);

    /// <summary>Adds the dependency with its rule and refuses a second rule.</summary>
    /// <param name="step">The dependency with its rule.</param>
    /// <returns>The builder of the setup, to continue with the next step.</returns>
    /// <exception cref="InvalidOperationException">A rule was already chosen.</exception>
    private SetupBuilder Add(SetupStep step)
    {
        if (_configured) throw new InvalidOperationException("A readiness check has already been configured.");
        _configured = true;
        return _steps.Add(step);
    }

    /// <summary>Treats the dependency as ready when it stayed alive for a time.</summary>
    /// <param name="duration">The time to watch the process, above zero and at most 24 hours.</param>
    /// <returns>The builder of the setup, to continue with the next step.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="duration"/> is out of range.</exception>
    /// <exception cref="InvalidOperationException">A rule was already chosen.</exception>
    /// <remarks><b>Tip:</b> Use it only for a process that gives no sign of being ready.</remarks>
    public SetupBuilder WaitFor(TimeSpan duration) =>
        Add(new(StepKind.FixedDelay, _command, LifecycleBuilder.ValidateTimeout(duration)));

    /// <summary>Treats the dependency as ready when its own main window has an exact title.</summary>
    /// <param name="title">The whole title. Letter case counts.</param>
    /// <param name="timeout">The time limit, above zero and at most 24 hours.</param>
    /// <returns>The builder of the setup, to continue with the next step.</returns>
    /// <exception cref="ArgumentException"><paramref name="title"/> is blank, or the dependency is a script.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeout"/> is out of range.</exception>
    /// <exception cref="InvalidOperationException">A rule was already chosen.</exception>
    /// <remarks>A window of another process with the same title does not count.</remarks>
    /// <example>
    /// Wait for the window of a server.
    /// <code language="csharp">
    /// var lifecycle = ApplicationLifecycle.Configure()
    ///     .BeforeLaunch(setup => setup
    ///         .Start(@"C:\QA\Server.exe")
    ///         .WaitForWindow("Test Server", TimeSpan.FromSeconds(30)))
    ///     .Build();
    /// </code>
    /// </example>
    public SetupBuilder WaitForWindow(string title, TimeSpan timeout)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        if (_command.IsScript) throw new ArgumentException("Start the executable directly to check its main window.");
        return Add(new(StepKind.Window, _command, LifecycleBuilder.ValidateTimeout(timeout), title));
    }

    /// <summary>Treats the dependency as ready when an asynchronous check returns true.</summary>
    /// <param name="isReady">
    /// Returns true when the dependency is ready. It must observe its token. It is called at once and then about every 200 ms.
    /// </param>
    /// <param name="timeout">The time limit, above zero and at most 24 hours.</param>
    /// <returns>The builder of the setup, to continue with the next step.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="isReady"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeout"/> is out of range.</exception>
    /// <exception cref="InvalidOperationException">A rule was already chosen.</exception>
    /// <remarks>An exception in the check fails the attempt at once, so return false for "not yet".</remarks>
    public SetupBuilder WaitUntil(Func<CancellationToken,Task<bool>> isReady, TimeSpan timeout) =>
        Add(new(StepKind.Condition, _command, LifecycleBuilder.ValidateTimeout(timeout),
            AsyncCondition: isReady ?? throw new ArgumentNullException(nameof(isReady))));

    /// <summary>Treats the dependency as ready when a synchronous check returns true.</summary>
    /// <param name="isReady">
    /// Returns true when the dependency is ready. It must be fast and change nothing, because it is repeated about every 200 ms and
    /// cannot be interrupted.
    /// </param>
    /// <param name="timeout">The time limit, above zero and at most 24 hours.</param>
    /// <returns>The builder of the setup, to continue with the next step.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="isReady"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeout"/> is out of range.</exception>
    /// <exception cref="InvalidOperationException">A rule was already chosen.</exception>
    public SetupBuilder WaitUntil(Func<bool> isReady, TimeSpan timeout) =>
        Add(new(StepKind.Condition, _command, LifecycleBuilder.ValidateTimeout(timeout),
            Condition: isReady ?? throw new ArgumentNullException(nameof(isReady))));
}

/// <summary>Collects the commands that run after the application has exited. They run in the order they are written.</summary>
/// <remarks>
/// They run even when the test failed, and a command that fails does not stop the next one. They are skipped when the application never
/// started or its exit could not be confirmed.
/// </remarks>
public sealed class TeardownBuilder
{
    /// <summary>The commands so far, in order.</summary>
    internal readonly List<ProcessCommand> Steps = new();
    /// <summary>Creates an empty list of commands. Only <see cref="LifecycleBuilder.AfterExit"/> calls it.</summary>
    internal TeardownBuilder() { }

    /// <summary>Adds a command that must exit with code 0.</summary>
    /// <param name="filePath">The absolute path of an <c>.exe</c> file. A <c>.sh</c> file needs <see cref="LifecycleBuilder.UseBash"/>.</param>
    /// <param name="args">The arguments, one for each value. Do not add quotation marks.</param>
    /// <returns>This builder, so calls can be chained.</returns>
    /// <exception cref="ArgumentException">The path is blank or relative, or an argument is null or has a null character.</exception>
    /// <remarks><b>Tip:</b> Make cleanup commands safe to repeat. They may find work that an earlier attempt left behind.</remarks>
    /// <example>
    /// Export the log and then delete the test data.
    /// <code language="csharp">
    /// var lifecycle = ApplicationLifecycle.Configure()
    ///     .AfterExit(teardown => teardown
    ///         .Run(@"C:\QA\Export.exe")
    ///         .Run(@"C:\QA\Clean.exe", "--all"))
    ///     .Build();
    /// </code>
    /// </example>
    public TeardownBuilder Run(string filePath, params string[] args)
    {
        Steps.Add(ProcessCommand.Create(filePath, args));
        return this;
    }
}

/// <summary>Describes what happens around the application. Nothing is checked on disk and nothing starts until the plan runs.</summary>
/// <remarks>
/// <b>Tip:</b> Start with <see cref="ApplicationLifecycle.Configure"/> and finish with <see cref="Build"/>. A later change of the
/// builder does not affect a plan that was already built.
/// </remarks>
public sealed class LifecycleBuilder
{
    /// <summary>The steps before the launch, in order.</summary>
    private readonly List<SetupStep> _beforeLaunch = new();
    /// <summary>The commands after the exit, in order.</summary>
    private readonly List<ProcessCommand> _afterExit = new();
    /// <summary>The interpreter for scripts, or null.</summary>
    private ProcessCommand? _bash;
    /// <summary>The time for the setup and the application together.</summary>
    private TimeSpan _attemptTimeout = TimeSpan.FromSeconds(120);
    /// <summary>The time for each command that must end by itself.</summary>
    private TimeSpan _commandTimeout = TimeSpan.FromSeconds(30);
    /// <summary>The time to close each process.</summary>
    private TimeSpan _shutdownTimeout = TimeSpan.FromSeconds(15);
    /// <summary>True when ending the application by force does not fail the attempt.</summary>
    private bool _acceptsForcedExit;

    /// <summary>Creates a builder with no steps and the default limits.</summary>
    internal LifecycleBuilder() { }

    /// <summary>Checks a time limit and returns it unchanged.</summary>
    /// <param name="value">The time to check.</param>
    /// <returns>The same time.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The time is not above zero or is longer than 24 hours.</exception>
    internal static TimeSpan ValidateTimeout(TimeSpan value) =>
        value > TimeSpan.Zero && value <= TimeSpan.FromDays(1)
            ? value : throw new ArgumentOutOfRangeException(nameof(value), "The timeout must be positive and cannot exceed 24 hours.");

    /// <summary>Allows <c>.sh</c> files in the setup and the teardown, run by an interpreter that you authorized.</summary>
    /// <param name="path">The absolute path of the interpreter, an <c>.exe</c> file. No interpreter is included.</param>
    /// <returns>This builder, so calls can be chained.</returns>
    /// <exception cref="ArgumentException">The path is blank or relative.</exception>
    /// <remarks>The interpreter runs without its profile files. The application itself can never be a script.</remarks>
    public LifecycleBuilder UseBash(string path)
    {
        _bash = ProcessCommand.Create(path, null);
        return this;
    }

    /// <summary>Replaces the three time limits. Each one is above zero and at most 24 hours.</summary>
    /// <param name="attemptTimeout">The time for the setup and the application together. The default is 120 seconds.</param>
    /// <param name="commandTimeout">The time for each <c>Run</c> command. The default is 30 seconds.</param>
    /// <param name="shutdownTimeout">
    /// The time to close each process. The default is 15 seconds. Half of it is given to a polite close request.
    /// </param>
    /// <returns>This builder, so calls can be chained.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A limit is out of range.</exception>
    /// <remarks>
    /// <para>The commands after the exit and the cleanup do not use the attempt limit, so they still run when it ran out.</para>
    /// <para><b>Tip:</b> Name the arguments. Three times in a row are easy to swap.</para>
    /// </remarks>
    /// <example>
    /// Allow a slow setup.
    /// <code language="csharp">
    /// var builder = ApplicationLifecycle.Configure().Timeouts(
    ///     attemptTimeout: TimeSpan.FromMinutes(5),
    ///     commandTimeout: TimeSpan.FromMinutes(1),
    ///     shutdownTimeout: TimeSpan.FromSeconds(15));
    /// </code>
    /// </example>
    public LifecycleBuilder Timeouts(TimeSpan attemptTimeout, TimeSpan commandTimeout, TimeSpan shutdownTimeout)
    {
        (_attemptTimeout, _commandTimeout, _shutdownTimeout) = (ValidateTimeout(attemptTimeout), ValidateTimeout(commandTimeout), ValidateTimeout(shutdownTimeout));
        return this;
    }

    /// <summary>Lets an attempt pass when the application ignores the close request and is ended by force.</summary>
    /// <returns>This builder, so calls can be chained.</returns>
    /// <remarks>
    /// <para>
    /// Without it, such an attempt fails with <c>ApplicationForcedExit</c>. The event still says <c>ForcedExit</c>. A failure of the test, or an
    /// exit that cannot be confirmed, still fails the attempt.
    /// </para>
    /// <para><b>Tip:</b> Use it for an application that asks a question before it closes. First try a longer <c>shutdownTimeout</c> in
    /// <see cref="Timeouts"/>.</para>
    /// </remarks>
    /// <example>
    /// Test an application that asks before it closes.
    /// <code language="csharp">
    /// var lifecycle = ApplicationLifecycle.Configure().AllowForcedExit().Build();
    /// </code>
    /// </example>
    public LifecycleBuilder AllowForcedExit()
    {
        _acceptsForcedExit = true;
        return this;
    }

    /// <summary>Adds steps that run before the application starts. If one of them fails, the application never starts.</summary>
    /// <param name="configure">Adds the steps and returns the builder that it received. It runs at once.</param>
    /// <returns>This builder, so calls can be chained. A second call adds more steps after the first ones.</returns>
    /// <exception cref="ArgumentException"><paramref name="configure"/> returned another builder.</exception>
    /// <example>
    /// Run a command and then wait.
    /// <code language="csharp">
    /// var builder = ApplicationLifecycle.Configure()
    ///     .BeforeLaunch(setup => setup
    ///         .Run(@"C:\QA\Seed.exe")
    ///         .WaitFor(TimeSpan.FromSeconds(1)));
    /// </code>
    /// </example>
    public LifecycleBuilder BeforeLaunch(Func<SetupBuilder, SetupBuilder> configure)
    {
        var steps = new SetupBuilder();
        if (!ReferenceEquals(configure(steps), steps))
            throw new ArgumentException("Return the supplied setup builder.");
        _beforeLaunch.AddRange(steps.Steps);
        return this;
    }

    /// <summary>Adds commands that run after the exit of the application is confirmed, even when the test failed.</summary>
    /// <param name="configure">Adds the commands and returns the builder that it received. It runs at once.</param>
    /// <returns>This builder, so calls can be chained. A second call adds more commands after the first ones.</returns>
    /// <exception cref="ArgumentException"><paramref name="configure"/> returned another builder.</exception>
    public LifecycleBuilder AfterExit(Func<TeardownBuilder, TeardownBuilder> configure)
    {
        var steps = new TeardownBuilder();
        if (!ReferenceEquals(configure(steps), steps))
            throw new ArgumentException("Return the supplied teardown builder.");
        _afterExit.AddRange(steps.Steps);
        return this;
    }

    /// <summary>Creates the plan. It starts nothing and reads no file.</summary>
    /// <returns>A plan that never changes and can run several times.</returns>
    public ApplicationLifecycle Build() => new(_beforeLaunch.ToArray(), _afterExit.ToArray(),
        _bash, _attemptTimeout, _commandTimeout, _shutdownTimeout) { AcceptsForcedExit = _acceptsForcedExit };
}
