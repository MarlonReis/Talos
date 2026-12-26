![TalosStep](https://raw.githubusercontent.com/MarlonReis/Talos/main/docs/assets/talosstep-logo.png)

# TalosStep

**Every step verified.** The fluent API of the TalosStep application testing framework: suites, scenarios in business language, settings and evidence.

This package runs on Windows, Linux and macOS. It describes what a test does; a backend does the driving. To test WPF, WinForms or console programs on Windows, install [TalosStep.Windows](https://www.nuget.org/packages/TalosStep.Windows) instead, which brings this package with it.

## Install

```powershell
dotnet add package TalosStep
```

Targets `net10.0`.

## Which package do I need?

| You want to | Install |
|---|---|
| Drive a Windows desktop application | [TalosStep.Windows](https://www.nuget.org/packages/TalosStep.Windows) |
| Run TalosStep plans against your own sessions, on any OS | **TalosStep** |
| Check a console program's exit code and output | **TalosStep** |
| Only prepare, launch and clean up processes | [TalosStep.Lifecycle](https://www.nuget.org/packages/TalosStep.Lifecycle) |
| Create MSTest cases from feature files | [TalosStep.MSTest](https://www.nuget.org/packages/TalosStep.MSTest) |
| Only parse English Gherkin | [TalosStep.Gherkin](https://www.nuget.org/packages/TalosStep.Gherkin) |

## A test plan

Everything before `RunAsync` builds a plan in memory. Building a suite or a plan never opens a window.

```cs
using TalosStep;

var suite = Talos.Configure()
    .Application(appPath)
    .MainWindow("XML Validator")
    .StepTimeout(TimeSpan.FromSeconds(10))
    .Evidence(e => e.ScreenshotOnFailure().VideoOnFailure())
    .Build();

// Business language: the sentences appear in the reports.
await suite.Scenario("XML-001", "Accept a valid XML document")
    .Given("I have a valid XML document", ui => ui.Fill("#XmlPath", xmlPath))
    .When("I validate the file", ui => ui.Click("#Validate"))
    .Then("the document is accepted", ui => ui.ShouldDisplay("Accepted"))
    .RunAsync();

// The same commands without sentences.
await suite.Direct("XML-001")
    .Fill("#XmlPath", xmlPath)
    .Click("#Validate")
    .ShouldDisplay("Accepted")
    .RunAsync();
```

`Build()` validates every setting together and reports all problems at once. A plan runs once; a new attempt needs a new plan.

## Commands

| Kind | Methods |
|---|---|
| Actions (sent once, never repeated) | `Fill`, `Click`, `Select`, `SetChecked`, `Scroll` |
| Checks (repeat until they pass or time out) | `ShouldDisplay`, `ShouldNotDisplay`, `ShouldHaveValue`, `ShouldBeEnabled` |
| Scopes | `Within(panel, ...)`, `InDialog(title, ...)`, `SwitchToWindow(window)` |
| Evidence | `CaptureScreenshot(name)` |
| Execution | `RunAsync(token)` throws on failure, `TryRunAsync(token)` returns `RunResult` |

## Console programs

```cs
var output = await Talos.Console(helperPath).Arguments("flood")
    .ExpectExitCode(7).Limit(256)
    .OutputContains("OOO").ErrorContains("EEE")
    .RunAsync();
```

The limit applies to each stream. `ConsoleResult` reports whether the output was truncated.

## Without a desktop backend

On Linux and macOS, or without TalosStep.Windows, plans run through a session factory or an executor that you supply:

| Builder method | Use |
|---|---|
| `WithSessions(factory)` | Runs plans against your own `IUiSessionFactory`, for example an in-memory application |
| `WithExecutor(executor)` | Replaces the executor, for contract tests |
| `WithTimeProvider(clock)` | Supplies the clock, for deterministic tests |
| `WithWaitStrategy(strategy)` | Changes how checks wait between queries |
| `WithLifecycle(plan)` | Attaches a [TalosStep.Lifecycle](https://www.nuget.org/packages/TalosStep.Lifecycle) plan |

## Settings

Settings come from built-in defaults, then `talosstep.json` (or the file passed to `Talos.Configure(path)`), then `TALOSSTEP_*` environment variables, then fluent calls. Durations are in milliseconds. The defaults are 30 seconds to open the application, 10 seconds per step, 120 seconds per attempt and a poll every 150 ms. A malformed file, an unknown key or an invalid value stops `Build()` with a message that lists every problem. [All settings](https://github.com/MarlonReis/Talos#settings).

## Learn more

- [Full guide](https://github.com/MarlonReis/Talos#overview)
- [Evidence and the failing step](https://github.com/MarlonReis/Talos#evidence)
- [Architecture](https://github.com/MarlonReis/Talos#reference)
- [Exact public API](https://github.com/MarlonReis/Talos/blob/main/docs/fluent-api.txt)
- [Issues](https://github.com/MarlonReis/Talos/issues)
