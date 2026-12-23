![TalosStep](https://raw.githubusercontent.com/MarlonReis/Talos/main/docs/assets/talosstep-logo.png)

# TalosStep.Core

**Every step verified.** The portable execution engine of the TalosStep testing framework: attempt identity, commands, results, time limits and the polling engine. It has no Windows types and no package dependencies.

Most projects do not reference this package directly. Install [TalosStep.Windows](https://www.nuget.org/packages/TalosStep.Windows) to test desktop applications, or [TalosStep](https://www.nuget.org/packages/TalosStep) for the fluent API on any OS. Reference TalosStep.Core when you write your own driver or executor.

## Install

```powershell
dotnet add package TalosStep.Core
```

Targets `net10.0`.

## What is inside

| Type | Role |
|---|---|
| `AttemptId` | Run ID, case ID and attempt number, written `run/case/attempt-NN`. Rejects values that are unsafe as a folder name |
| `Command`, `Operation`, `Scope`, `StepOrigin` | One step of a plan, with its selector, scopes and where it came from |
| `RunLimits` | Open, step and attempt limits and the poll interval. Defaults 30 s, 10 s, 120 s and 150 ms |
| `PlanRunner` (`IPlanExecutor`) | Runs a plan in order within its limits, records the ordered `StepEvent` list and returns a `RunResult` |
| `IRunObserver`, `RunEvent` | Follow the steps while they run. Set `PlanRunner.Observer`. A slow or broken observer never changes the attempt |
| `IUiDriver`, `IUiSession`, `IUiSessionFactory` | The contract a backend implements. The Windows desktop and in-memory test doubles both implement it |
| `PollingEngine`, `IWaitStrategy`, `FixedWait` | Repeats a check until it passes or its time runs out |
| `Outcome` | `Passed`, `Failed`, `TimedOut`, `Cancelled` or `InfrastructureError` |
| `DispatchException`, `InfrastructureException` | An input whose effect is unknown, and a driver that can no longer be used |

## Example

```cs
using TalosStep.Core;

var attempt = new AttemptId("nightly", "XML-001", 1);
Console.WriteLine(attempt);                               // nightly/XML-001/attempt-01

var limits = new RunLimits { Step = TimeSpan.FromSeconds(5) };
IPlanExecutor runner = new PlanRunner(mySessionFactory, limits, TimeProvider.System);
RunResult result = await runner.ExecuteAsync(attempt, commands, CancellationToken.None);
```

`PlanRunner` owns the clock, the deadlines and the final status. The first failure is kept as the cause and later ones become warnings. It receives the driver and the `TimeProvider` from outside, so tests can supply deterministic fakes.

## Rules a driver must keep

- **One input, never two.** A driver returns `Probe.Retry` while the target is not there yet, and `Probe.Complete` once done. After an input has been sent, a failure cannot be told apart from success: return `Probe.DispatchUnknown` and the step stops with `DispatchException`. The input is never repeated.
- **Checks are read-only.** A check may be queried many times and must never change the application.

## Learn more

- [Architecture](https://github.com/MarlonReis/Talos#reference)
- [Design decisions](https://github.com/MarlonReis/Talos/blob/main/docs/architecture.md)
- [Issues](https://github.com/MarlonReis/Talos/issues)
