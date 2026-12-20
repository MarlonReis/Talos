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
    DateTimeOffset? StartedAtUtc = null, int? SessionId = null);

/// <summary>
/// Runs one application inside its prerequisites: setup commands and dependencies first, the application next, then the commands that follow
/// its confirmed exit and the release of the dependencies. This class only decides the order. Checking files, starting processes, waiting for
/// readiness, stopping processes and keeping errors are done by <see cref="LaunchValidator"/>, <see cref="ProcessLauncher"/>,
/// <see cref="Readiness"/>, <see cref="ProcessTerminator"/> and <see cref="ErrorLedger"/>.
/// </summary>
public sealed class ApplicationLifecycle
{
    private static readonly int _sessionId = CurrentSession();
    private readonly SetupStep[] _beforeLaunch;
    private readonly ProcessCommand[] _afterExit;
    private readonly ProcessCommand? _bash;
    private readonly TimeSpan _attemptTimeout, _commandTimeout, _shutdownTimeout;
    // One run at a time for each application of this plan. A second run would open the same application twice.
    private readonly ConcurrentDictionary<string, byte> _running = new(StringComparer.OrdinalIgnoreCase);

    internal Func<Process,bool> ConfirmExit { get; init; } = process => process.HasExited;
    // Replaceable so shutdown races can be reproduced deterministically in tests.
    internal Action<Process> Terminate { get; init; } = process => process.Kill(entireProcessTree: true);
    internal Func<Process,CancellationToken,Task> WaitForExit { get; init; } = (process, token) => process.WaitForExitAsync(token);

    public static LifecycleBuilder Configure() => new();

    internal ApplicationLifecycle(SetupStep[] beforeLaunch, ProcessCommand[] afterExit, ProcessCommand? bash,
        TimeSpan attemptTimeout, TimeSpan commandTimeout, TimeSpan shutdownTimeout)
    {
        (_beforeLaunch, _afterExit, _bash) = (beforeLaunch, afterExit, bash);
        (_attemptTimeout, _commandTimeout, _shutdownTimeout) = (attemptTimeout, commandTimeout, shutdownTimeout);
    }

    private static int CurrentSession()
    {
        using var self = Process.GetCurrentProcess();
        return self.SessionId;
    }

    public void ValidateLaunch(string applicationPath, params string[] arguments) =>
        LaunchValidator.Validate(ProcessCommand.Create(applicationPath, arguments), _beforeLaunch, _afterExit, _bash);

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

    /// <summary>Wait for the application to exit on its own, or close it after the test callback returns.</summary>
    public Task RunAsync(string applicationPath, string[]? arguments = null,
        Func<int, CancellationToken, Task>? test = null,
        CancellationToken cancellationToken = default, Action<LifecycleEvent>? onEvent = null) =>
        ExecuteAsync(applicationPath,arguments,test,cancellationToken,onEvent,null);

    public async Task<ConsoleResult> RunConsoleAsync(string applicationPath,string[]? arguments=null,
        int expectedExitCode=0,int characterLimit=65536,CancellationToken cancellationToken=default,
        Action<LifecycleEvent>? onEvent=null)
    {
        var capture=new ConsoleCapture(expectedExitCode,characterLimit);
        await ExecuteAsync(applicationPath,arguments,null,cancellationToken,onEvent,capture).ConfigureAwait(false);
        // ExecuteAsync only returns normally after ReadAsync has stored the result.
        return capture.Result!;
    }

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
            ProcessIdentity? identity = null, int? exitCode = null)
        {
            try
            {
                onEvent?.Invoke(new(phase, order, state, Stopwatch.GetElapsedTime(startedAt), identity?.ProcessId, exitCode, id,
                    identity?.StartedAtUtc, identity?.SessionId));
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
                Emit(phase, order, "Passed", timestamp, identity, exitCode);
            }
            catch (Exception ex)
            {
                Emit(phase, order, ex.GetType().Name, timestamp, identity, exitCode);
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
                    Emit("Before", i+1, "Ready", timestamp, dep?.Identity);
                }
                catch (Exception ex)
                {
                    Emit("Before", i+1, ex.GetType().Name, timestamp, dep?.Identity);
                    throw;
                }
            }
            ct.ThrowIfCancellationRequested();
            Readiness.CheckDependencies(dependencies);
            long startedAt = Stopwatch.GetTimestamp();
            app = launcher.StartApplication(target, id, capture);
            Emit("Application", 1, "Started", startedAt, app.Identity);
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
                    Emit("Application", 1, forced ? "ForcedExit" : "Exited", timestamp, app.Identity, app.Process.ExitCode);
                    if (forced) errors.Record(new InvalidOperationException("ApplicationForcedExit"));
                    else if (!errors.HasPrimary && app.Process.ExitCode != (capture?.ExpectedExitCode ?? 0))
                        errors.Record(new InvalidOperationException($"ApplicationFailed (exit code {app.Process.ExitCode})."));
                }
                catch (Exception ex)
                {
                    errors.Record(ex);
                    Emit("Application", 1, "ExitUnconfirmed", timestamp, app.Identity);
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
                    Emit("Cleanup", i+1, forced ? "ForcedExit" : "Exited", timestamp, owned.Identity, owned.Process.ExitCode);
                }
                catch (Exception ex)
                {
                    errors.Record(ex);
                    Emit("Cleanup", i+1, "ExitUnconfirmed", timestamp, owned.Identity);
                }
                finally { owned.Dispose(); }
            }
        }
        var failure = errors.Consolidate();
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
        cancellationToken.ThrowIfCancellationRequested();
    }
}
