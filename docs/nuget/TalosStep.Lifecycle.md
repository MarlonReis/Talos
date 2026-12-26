![TalosStep](https://raw.githubusercontent.com/MarlonReis/Talos/main/docs/assets/talosstep-logo.png)

# TalosStep.Lifecycle

**Every step verified.** Prepare the environment before an application starts, wait until its dependencies are ready, and clean up after it exits, in a guaranteed order.

Part of the [TalosStep](https://www.nuget.org/packages/TalosStep.Windows) testing framework, and usable on its own. It has no package dependencies.

## Install

```powershell
dotnet add package TalosStep.Lifecycle
```

Targets `net10.0`.

## The order is guaranteed

1. **Before launch:** setup commands, in order. Any failure means the application never starts.
2. **Application:** started once. Your test runs against it.
3. **After exit:** once the exit is confirmed, the after-exit commands run, even if the test failed.
4. **Cleanup:** everything the attempt started is closed, in reverse order.

## Example

```cs
using TalosStep.Lifecycle;

var lifecycle = ApplicationLifecycle.Configure()
    .BeforeLaunch(setup => setup
        .Run(setupPath, "--seed")                                  // must exit with code 0
        .Start(serverPath)                                         // stays running; this attempt owns it
        .WaitForWindow("Test Server", TimeSpan.FromSeconds(30)))   // ready when its main window shows
    .AfterExit(teardown => teardown.Run(exportPath).Run(cleanupPath))
    .Timeouts(attemptTimeout: TimeSpan.FromMinutes(2),
              commandTimeout: TimeSpan.FromSeconds(30),
              shutdownTimeout: TimeSpan.FromSeconds(15))
    .Build();                                                      // checks nothing, starts nothing

await lifecycle.RunAsync(appPath, ["--smoke"],
    onEvent: e => Console.WriteLine($"{e.Phase} {e.Order} {e.State} {e.ProcessId}"));
```

Files are checked and processes start only when `RunAsync` runs. Use absolute paths, pass each argument separately and never put secrets in arguments. With [TalosStep](https://www.nuget.org/packages/TalosStep), `Talos.Configure().WithLifecycle(lifecycle)` attaches the same plan to a desktop suite.

## Readiness rules

| Rule | Ready when |
|---|---|
| `.WaitFor(TimeSpan.FromSeconds(5))` | The process stayed alive for that time |
| `.WaitForWindow("Test Server", timeout)` | That same process shows a main window with exactly that title. Needs Windows |
| `.WaitUntil(() => File.Exists(marker), timeout)` | Your check returns true. It can also be async |

## Builder methods

| Method | Behavior |
|---|---|
| `ApplicationLifecycle.Configure()` | Starts an independent configuration |
| `BeforeLaunch(setup => ...)` | Registers ordered prerequisites |
| `Run(filePath, params args)` | Runs a command that must exit with code 0 |
| `Start(filePath, params args)` | Launches an owned dependency, followed by one readiness rule |
| `AfterExit(teardown => ...)` | Registers ordered post-exit commands |
| `Timeouts(attemptTimeout, commandTimeout, shutdownTimeout)` | Defaults 120, 30 and 15 seconds |
| `AllowForcedExit()` | An application that ignores the close request does not fail the attempt |
| `UseBash(path)` | Allows `.sh` commands with an interpreter you authorized. None is bundled |
| `Build()` | Freezes the plan without starting a process |
| `RunAsync(applicationPath, arguments, test, cancellationToken, onEvent)` | Runs once per call. Without a `test` callback the target must exit on its own |

`ApplicationLifecycle.RunConsoleAsync` runs a console program with bounded output capture.

## Ownership and failures

- Every started process is recorded by ID, creation time and session. A process is closed by force only if its ID and creation time still match, so a reused ID is never hit. Processes of other people and attached applications are never closed.
- Events have the file name of a command in `FileName` and a fixed code such as `CommandTimeout` in `Cause`. They never have its arguments or its folder.
- Every child gets `TALOSSTEP_ATTEMPT_ID`, the same token as `AttemptToken` in the events.
- The first failure stays the cause; later errors are in `Exception.Data["SecondaryErrors"]`.

| Situation | Result |
|---|---|
| A setup command exits with 7 | `CommandFailed (exit code 7)`. The application never starts |
| A setup command passes its time limit | `CommandTimeout` |
| A dependency exits before it is ready | `DependencyExited (PID n, exit code c)` |
| A dependency never becomes ready | `DependencyTimeout` |
| The application exits with an unexpected code | `ApplicationFailed (exit code c)`. After-exit commands still run |
| The application ignores the close request | `ApplicationForcedExit`, unless `AllowForcedExit()` was called |
| The exit cannot be confirmed | `ProcessExitUnconfirmed`. After-exit commands are skipped |

## Learn more

- [Lifecycle guide](https://github.com/MarlonReis/Talos#lifecycle)
- [Use case: prepare a service before opening the application](https://github.com/MarlonReis/Talos#cases)
- [Issues](https://github.com/MarlonReis/Talos/issues)
