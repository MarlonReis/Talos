using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.ExceptionServices;

namespace TalosStep.Lifecycle;

/// <summary>One step of an attempt. Events are reported in the order they happen and never carry arguments, paths or other secrets.</summary>
/// <param name="Phase">Before, Application, After or Cleanup.</param>
/// <param name="Order">The position of the step inside its phase, starting at 1.</param>
/// <param name="State">What happened: Passed, Ready, Started, Exited, ForcedExit, ExitUnconfirmed or the name of the failure.</param>
/// <param name="Duration">How long the step took.</param>
/// <param name="ProcessId">The process the step is about, when there is one.</param>
/// <param name="ExitCode">The exit code, once the process has exited.</param>
/// <param name="AttemptToken">The value of TALOSSTEP_ATTEMPT_ID. It is the same for every process of the attempt.</param>
/// <param name="StartedAtUtc">When the system created the process. It is set for events that belong to one process.</param>
/// <param name="SessionId">The Windows session of the attempt. It is set for events that belong to one process.</param>
public sealed record LifecycleEvent(string Phase, int Order, string State, TimeSpan Duration,
    int? ProcessId = null, int? ExitCode = null, string? AttemptToken = null,
    DateTimeOffset? StartedAtUtc = null, int? SessionId = null)
{
    /// <summary>The name of the file that ran, without its folder and its arguments, or null for a wait that starts nothing.</summary>
    public string? FileName { get; init; }
    /// <summary>The fixed code of a known failure, such as <c>CommandTimeout</c>, or null. See <see cref="LifecycleCause"/>.</summary>
    public string? Cause { get; init; }
}

/// <summary>
/// Runs one application inside its prerequisites: setup commands and dependencies first, the application next, then the commands that follow
/// its confirmed exit and the release of the dependencies. This class only decides the order. Checking files, starting processes, waiting for
/// readiness, stopping processes and keeping errors are done by <see cref="LaunchValidator"/>, <see cref="ProcessLauncher"/>,
/// <see cref="Readiness"/>, <see cref="ProcessTerminator"/> and <see cref="ErrorLedger"/>.
/// </summary>
/// <remarks>
/// <para>The order of one attempt:</para>
/// <code language="text">
/// validate --> BeforeLaunch --> application --> exit confirmed --> AfterExit --> cleanup
///    |              |                               |                             ^
///    |              +-- a step fails ---------------|-----------------------------+
///    |                  (no launch, no AfterExit)   +-- not confirmed ------------+
///    +-- a file is missing: nothing starts              (AfterExit is skipped)
/// </code>
/// <para>
/// The first failure is the cause and is thrown. Later failures are in <c>Exception.Data["SecondaryErrors"]</c> as an array of
/// exceptions. Dependencies are closed in the reverse order of their start.
/// </para>
/// <para>
/// An instance never changes after <see cref="LifecycleBuilder.Build"/>. It can run several times, but the same application runs only
/// once at a time.
/// </para>
/// <para>
/// <b>Tip:</b> Keep one instance for a suite and pass it to <c>SuiteBuilder.WithLifecycle</c>. Never put a secret in an argument,
/// because other programs can read the command line.
/// </para>
/// </remarks>
/// <example>
/// Seed data, start a server and clean up after the application closes.
/// <code language="csharp">
/// var lifecycle = ApplicationLifecycle.Configure()
///     .BeforeLaunch(setup => setup
///         .Run(@"C:\QA\Seed.exe", "--reset")
///         .Start(@"C:\QA\Server.exe").WaitForWindow("Test Server", TimeSpan.FromSeconds(30)))
///     .AfterExit(teardown => teardown.Run(@"C:\QA\Export.exe"))
///     .Build();
///
/// await lifecycle.RunAsync(@"C:\QA\Payroll.exe", ["--smoke"],
///     onEvent: e => Console.WriteLine($"{e.Phase} {e.Order} {e.State}"));
/// </code>
/// </example>
public sealed class ApplicationLifecycle
{
    /// <summary>The Windows session of this process. Every process of an attempt starts in it.</summary>
    private static readonly int _sessionId = CurrentSession();
    /// <summary>The steps before the launch, in order.</summary>
    private readonly SetupStep[] _beforeLaunch;
    /// <summary>The commands after a confirmed exit, in order.</summary>
    private readonly ProcessCommand[] _afterExit;
    /// <summary>The interpreter for <c>.sh</c> files, or null when scripts are not allowed.</summary>
    private readonly ProcessCommand? _bash;
    /// <summary>The limits for the setup with the application, for each command and for closing each process.</summary>
    private readonly TimeSpan _attemptTimeout, _commandTimeout, _shutdownTimeout;
    // One run at a time for each application of this plan. A second run would open the same application twice.
    /// <summary>The paths of the applications that this plan is running now.</summary>
    private readonly ConcurrentDictionary<string, byte> _running = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>True when an application that ignores the close request does not fail the attempt.</summary>
    internal bool AcceptsForcedExit { get; init; }
    /// <summary>Tells whether a process has really exited. Tests replace it to reproduce an exit that cannot be confirmed.</summary>
    internal Func<Process,bool> ConfirmExit { get; init; } = process => process.HasExited;
    // Replaceable so shutdown races can be reproduced deterministically in tests.
    /// <summary>Ends a process and its children by force.</summary>
    internal Action<Process> Terminate { get; init; } = process => process.Kill(entireProcessTree: true);
    /// <summary>Waits until a process exits.</summary>
    internal Func<Process,CancellationToken,Task> WaitForExit { get; init; } = (process, token) => process.WaitForExitAsync(token);

    /// <summary>Starts a new configuration with no steps and the default time limits.</summary>
    /// <returns>An independent builder.</returns>
    public static LifecycleBuilder Configure() => new();

    /// <summary>Creates a plan from values that the builder already checked.</summary>
    /// <param name="beforeLaunch">The steps before the launch, in order.</param>
    /// <param name="afterExit">The commands after a confirmed exit, in order.</param>
    /// <param name="bash">The interpreter for <c>.sh</c> files, or null.</param>
    /// <param name="attemptTimeout">The time for the setup and the application together.</param>
    /// <param name="commandTimeout">The time for each command that must end by itself.</param>
    /// <param name="shutdownTimeout">The time to close each process.</param>
    internal ApplicationLifecycle(SetupStep[] beforeLaunch, ProcessCommand[] afterExit, ProcessCommand? bash,
        TimeSpan attemptTimeout, TimeSpan commandTimeout, TimeSpan shutdownTimeout)
    {
        (_beforeLaunch, _afterExit, _bash) = (beforeLaunch, afterExit, bash);
        (_attemptTimeout, _commandTimeout, _shutdownTimeout) = (attemptTimeout, commandTimeout, shutdownTimeout);
    }

    /// <summary>Reads the Windows session of this process.</summary>
    /// <returns>The session ID.</returns>
    private static int CurrentSession()
    {
        using var self = Process.GetCurrentProcess();
        return self.SessionId;
    }

    /// <summary>Checks every file of the plan without starting anything. <see cref="RunAsync"/> makes the same check first.</summary>
    /// <param name="applicationPath">The absolute path of an existing <c>.exe</c> file.</param>
    /// <param name="arguments">The arguments, one for each value.</param>
    /// <exception cref="ArgumentException">A path is relative, a file type is not supported or an argument is invalid.</exception>
    /// <exception cref="FileNotFoundException">The application, a command or the interpreter does not exist.</exception>
    /// <exception cref="InvalidOperationException">
    /// The plan has a <c>.sh</c> file and no interpreter. See <see cref="LifecycleBuilder.UseBash"/>.
    /// </exception>
    /// <remarks><b>Tip:</b> Call it once at the start of a test run to find a wrong path before the first test.</remarks>
    public void ValidateLaunch(string applicationPath, params string[] arguments) =>
        LaunchValidator.Validate(ProcessCommand.Create(applicationPath, arguments), _beforeLaunch, _afterExit, _bash);

    /// <summary>Runs one command to its end. It must exit with code 0 within the command limit, and it is closed in every case.</summary>
    /// <param name="command">The command to run.</param>
    /// <param name="id">The token of the attempt.</param>
    /// <param name="launcher">Starts the process.</param>
    /// <param name="terminator">Closes the process if it is still running.</param>
    /// <param name="ct">The token of the phase.</param>
    /// <param name="recordSecondaryError">Receives a failure while closing the process.</param>
    /// <param name="reportExit">Receives the identity of the process and its exit code, or null when it has not exited.</param>
    /// <returns>A task that ends when the process was closed.</returns>
    private async Task RunCommandAsync(ProcessCommand command, string id, ProcessLauncher launcher, ProcessTerminator terminator,
        CancellationToken ct, Action<Exception> recordSecondaryError, Action<ProcessIdentity, int?> reportExit)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(_commandTimeout);
        using var owned = launcher.StartHelper(command, id);
        var process = owned.Process;
        try
        {
            try { await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            { throw new TimeoutException("CommandTimeout"); }
            if (process.ExitCode != 0)
                throw new InvalidOperationException($"CommandFailed (exit code {process.ExitCode}).");
        }
        finally
        {
            try { await terminator.StopAsync(owned).ConfigureAwait(false); }
            catch (Exception ex) { recordSecondaryError(ex); }
            reportExit(owned.Identity, process.HasExited ? process.ExitCode : null);
        }
    }

    /// <summary>
    /// Runs the whole plan once. The application must exit by itself, unless <paramref name="test"/> is given. In that case it is
    /// closed when the callback returns.
    /// </summary>
    /// <param name="applicationPath">The absolute path of an existing <c>.exe</c> file.</param>
    /// <param name="arguments">The arguments, one for each value, or null.</param>
    /// <param name="test">
    /// Drives the running application. It receives the process ID and a token that it must observe, because the cleanup starts only
    /// after it returns.
    /// </param>
    /// <param name="cancellationToken">Cancels the attempt. The processes that it started are still closed.</param>
    /// <param name="onEvent">
    /// Receives each event as it happens. Keep it fast. An exception in it does not stop the run, but it is reported at the end.
    /// </param>
    /// <returns>A task that ends after the cleanup.</returns>
    /// <exception cref="ArgumentException">A path is relative, a file type is not supported or an argument is invalid.</exception>
    /// <exception cref="FileNotFoundException">The application, a command or the interpreter does not exist.</exception>
    /// <exception cref="InvalidOperationException">
    /// The message has the cause: <c>ApplicationAlreadyRunning</c>, <c>CommandFailed</c>, <c>DependencyExited</c>,
    /// <c>ApplicationFailed</c> or <c>ApplicationForcedExit</c>.
    /// </exception>
    /// <exception cref="TimeoutException">
    /// The message has the limit that ran out: <c>AttemptTimeout</c>, <c>CommandTimeout</c>, <c>DependencyTimeout</c> or
    /// <c>ProcessExitUnconfirmed</c>.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    /// <example>
    /// Run your own check against the open application.
    /// <code language="csharp">
    /// var lifecycle = ApplicationLifecycle.Configure().Build();
    /// await lifecycle.RunAsync(@"C:\QA\Payroll.exe", test: async (processId, token) =>
    /// {
    ///     Console.WriteLine($"Running as {processId}");
    ///     await Task.Delay(TimeSpan.FromSeconds(1), token);
    /// });
    /// </code>
    /// </example>
    public Task RunAsync(string applicationPath, string[]? arguments = null,
        Func<int, CancellationToken, Task>? test = null,
        CancellationToken cancellationToken = default, Action<LifecycleEvent>? onEvent = null) =>
        ExecuteAsync(applicationPath,arguments,test,cancellationToken,onEvent,null);

    /// <summary>Runs a console application inside the plan and returns what it wrote.</summary>
    /// <param name="applicationPath">The absolute path of an existing <c>.exe</c> file.</param>
    /// <param name="arguments">The arguments, one for each value, or null.</param>
    /// <param name="expectedExitCode">The exit code that means success.</param>
    /// <param name="characterLimit">The number of characters kept from each stream, from 1 to 16777216. The rest is read and thrown away.</param>
    /// <param name="cancellationToken">Cancels the attempt. The processes that it started are still closed.</param>
    /// <param name="onEvent">Receives each event as it happens.</param>
    /// <returns>The exit code and the two streams.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="characterLimit"/> is out of range.</exception>
    /// <exception cref="ArgumentException">A path is relative, a file type is not supported or an argument is invalid.</exception>
    /// <exception cref="FileNotFoundException">The application, a command or the interpreter does not exist.</exception>
    /// <exception cref="InvalidOperationException">The application ended with another code, or a step of the plan failed.</exception>
    /// <exception cref="TimeoutException">A time limit ran out.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    /// <remarks><b>Tip:</b> Use <c>Talos.Console</c> to check the output in the same call.</remarks>
    /// <example>
    /// Read the output of a tool.
    /// <code language="csharp">
    /// var result = await ApplicationLifecycle.Configure().Build().RunConsoleAsync(@"C:\QA\Report.exe", ["--summary"]);
    /// Console.WriteLine(result.StandardOutput);
    /// </code>
    /// </example>
    public async Task<ConsoleResult> RunConsoleAsync(string applicationPath,string[]? arguments=null,
        int expectedExitCode=0,int characterLimit=65536,CancellationToken cancellationToken=default,
        Action<LifecycleEvent>? onEvent=null)
    {
        var capture=new ConsoleCapture(expectedExitCode,characterLimit);
        await ExecuteAsync(applicationPath,arguments,null,cancellationToken,onEvent,capture).ConfigureAwait(false);
        // ExecuteAsync only returns normally after ReadAsync has stored the result.
        return capture.Result!;
    }

    /// <summary>Checks the files, refuses a second run of the same application and runs the attempt.</summary>
    /// <param name="applicationPath">The path of the application.</param>
    /// <param name="arguments">Its arguments, or null.</param>
    /// <param name="test">The callback of the caller, or null.</param>
    /// <param name="cancellationToken">The token of the caller.</param>
    /// <param name="onEvent">The event handler of the caller, or null.</param>
    /// <param name="capture">Reads the output of a console application, or null.</param>
    /// <returns>A task that ends after the cleanup.</returns>
    private async Task ExecuteAsync(string applicationPath,string[]? arguments,
        Func<int,CancellationToken,Task>? test,CancellationToken cancellationToken,Action<LifecycleEvent>? onEvent,ConsoleCapture? capture)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var target = ProcessCommand.Create(applicationPath, arguments);
        LaunchValidator.Validate(target, _beforeLaunch, _afterExit, _bash);
        if (!_running.TryAdd(target.FilePath, default))
            throw new InvalidOperationException("ApplicationAlreadyRunning");
        try
        {
            await RunAttemptAsync(target, test, cancellationToken, onEvent, capture).ConfigureAwait(false);
        }
        finally
        {
            _running.TryRemove(target.FilePath, out _);
        }
    }

    /// <summary>Runs every phase in order, keeps the errors and throws the first one after the cleanup.</summary>
    /// <param name="target">The application.</param>
    /// <param name="test">The callback of the caller, or null.</param>
    /// <param name="cancellationToken">The token of the caller.</param>
    /// <param name="onEvent">The event handler of the caller, or null.</param>
    /// <param name="capture">Reads the output of a console application, or null.</param>
    /// <returns>A task that ends after the cleanup.</returns>
    private async Task RunAttemptAsync(ProcessCommand target, Func<int,CancellationToken,Task>? test,
        CancellationToken cancellationToken, Action<LifecycleEvent>? onEvent, ConsoleCapture? capture)
    {
        var id = Guid.NewGuid().ToString("N");
        var launcher = new ProcessLauncher(_bash, _sessionId);
        var terminator = new ProcessTerminator(_shutdownTimeout, Terminate, WaitForExit);
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        attempt.CancelAfter(_attemptTimeout);
        var ct = attempt.Token;
        var dependencies = new List<OwnedProcess>();
        var errors = new ErrorLedger();
        OwnedProcess? app = null;

        void Emit(string phase, int order, string state, long startedAt,
            ProcessIdentity? identity = null, int? exitCode = null, string? file = null, Exception? failure = null)
        {
            try
            {
                onEvent?.Invoke(new(phase, order, state, Stopwatch.GetElapsedTime(startedAt), identity?.ProcessId, exitCode, id,
                    identity?.StartedAtUtc, identity?.SessionId) { FileName = Path.GetFileName(file), Cause = LifecycleCause.Of(failure) });
            }
            catch (Exception ex) { errors.AddSecondary(ex); }
        }

        async Task RunAndReportAsync(ProcessCommand c, string phase, int order, CancellationToken token)
        {
            long timestamp = Stopwatch.GetTimestamp();
            ProcessIdentity? identity = null;
            int? exitCode = null;
            try
            {
                await RunCommandAsync(c, id, launcher, terminator, token, errors.AddSecondary, (p, e) => (identity, exitCode) = (p, e))
                    .ConfigureAwait(false);
                Emit(phase, order, "Passed", timestamp, identity, exitCode, c.FilePath);
            }
            catch (Exception ex)
            {
                Emit(phase, order, ex.GetType().Name, timestamp, identity, exitCode, c.FilePath, ex);
                throw;
            }
        }

        try
        {
            for (int i = 0; i < _beforeLaunch.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                Readiness.CheckDependencies(dependencies);
                var e = _beforeLaunch[i];
                if (e.Kind == StepKind.RunOnce)
                {
                    await RunAndReportAsync(e.Command!, "Before", i+1, ct).ConfigureAwait(false);
                    continue;
                }
                long timestamp = Stopwatch.GetTimestamp();
                OwnedProcess? dep = null;
                try
                {
                    if (e.Command is not null)
                    {
                        dep = launcher.StartHelper(e.Command, id);
                        dependencies.Add(dep);
                    }
                    await Readiness.WaitAsync(e, dep?.Process, dependencies, ct).ConfigureAwait(false);
                    Emit("Before", i+1, "Ready", timestamp, dep?.Identity, file: e.Command?.FilePath);
                }
                catch (Exception ex)
                {
                    Emit("Before", i+1, ex.GetType().Name, timestamp, dep?.Identity, file: e.Command?.FilePath, failure: ex);
                    throw;
                }
            }
            ct.ThrowIfCancellationRequested();
            Readiness.CheckDependencies(dependencies);
            long startedAt = Stopwatch.GetTimestamp();
            app = launcher.StartApplication(target, id, capture);
            Emit("Application", 1, "Started", startedAt, app.Identity, file: target.FilePath);
            if (capture != null)
                await capture.ReadAsync(app.Process,ct).ConfigureAwait(false);
            else if (test is null)
                await app.Process.WaitForExitAsync(ct).ConfigureAwait(false);
            else
                await test(app.Identity.ProcessId, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (app.Process.HasExited && app.Process.ExitCode != (capture?.ExpectedExitCode ?? 0))
                throw new InvalidOperationException($"ApplicationFailed (exit code {app.Process.ExitCode}).");
        }
        catch (OperationCanceledException ex) when (attempt.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        { errors.Record(new TimeoutException("AttemptTimeout", ex)); }
        catch (Exception ex) { errors.Record(ex); }
        finally
        {
            if (app != null)
            {
                var timestamp = Stopwatch.GetTimestamp();
                bool exitConfirmed = false;
                try
                {
                    bool forced = await terminator.StopAsync(app).ConfigureAwait(false);
                    exitConfirmed = ConfirmExit(app.Process);
                    if (!exitConfirmed) throw new TimeoutException("ProcessExitUnconfirmed");
                    Emit("Application", 1, forced ? "ForcedExit" : "Exited", timestamp, app.Identity, app.Process.ExitCode, target.FilePath);
                    if (forced)
                    {
                        if (!AcceptsForcedExit) errors.Record(new InvalidOperationException("ApplicationForcedExit"));
                    }
                    else if (!errors.HasPrimary && app.Process.ExitCode != (capture?.ExpectedExitCode ?? 0))
                        errors.Record(new InvalidOperationException($"ApplicationFailed (exit code {app.Process.ExitCode})."));
                }
                catch (Exception ex)
                {
                    errors.Record(ex);
                    Emit("Application", 1, "ExitUnconfirmed", timestamp, app.Identity, file: target.FilePath, failure: ex);
                }
                app.Dispose();
                // After-exit commands run only once the exit is confirmed. They are skipped when the target never started
                // or its exit could not be confirmed, and the cause is already in the ledger. Each has its own time limit.
                if (exitConfirmed)
                {
                    for (int i = 0; i < _afterExit.Length; i++)
                    {
                        try { await RunAndReportAsync(_afterExit[i], "After", i+1, CancellationToken.None).ConfigureAwait(false); }
                        catch (Exception ex) { errors.Record(ex); }
                    }
                }
            }

            // Only helpers this attempt started are released, in the reverse order. Processes of other owners are never touched.
            for (int i = dependencies.Count - 1; i >= 0; i--)
            {
                var owned = dependencies[i];
                long timestamp = Stopwatch.GetTimestamp();
                try
                {
                    bool forced = await terminator.StopAsync(owned).ConfigureAwait(false);
                    Emit("Cleanup", i+1, forced ? "ForcedExit" : "Exited", timestamp, owned.Identity, owned.Process.ExitCode, owned.FilePath);
                }
                catch (Exception ex)
                {
                    errors.Record(ex);
                    Emit("Cleanup", i+1, "ExitUnconfirmed", timestamp, owned.Identity, file: owned.FilePath, failure: ex);
                }
                finally { owned.Dispose(); }
            }
        }
        var failure = errors.Consolidate();
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
        cancellationToken.ThrowIfCancellationRequested();
    }
}
