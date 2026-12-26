![TalosStep](https://raw.githubusercontent.com/MarlonReis/Talos/main/docs/assets/talosstep-logo.png)

# TalosStep.Windows

**Every step verified.** End-to-end tests for WPF, WinForms and console applications on Windows, written as a fluent C# plan or as English Gherkin.

A test opens your program, acts on it the way a user would through Windows UI Automation, waits for the expected result and keeps masked screenshots and video when something goes wrong. This package is the Windows desktop backend. It brings in the whole framework, so it is the only package a desktop test project needs.

## Install

```powershell
dotnet add package TalosStep.Windows
```

The test project must target Windows and enable WPF:

```xml
<PropertyGroup>
  <TargetFramework>net10.0-windows10.0.19041.0</TargetFramework>
  <UseWPF>true</UseWPF>
</PropertyGroup>
```

**Requirements:** Windows 10 build 19041 or later, the .NET 10 SDK and an unlocked interactive desktop session at the same privilege level as the application. MP4 evidence needs the Windows media components with an H.264 encoder.

## Your first test

```cs
using TalosStep;

string app = args[0];                                     // absolute path to the application
string xml = Path.Combine(Path.GetTempPath(), "valid.xml");
File.WriteAllText(xml, "<Demo id=\"1\" />");

await Talos.Application(app).Window("XML Validator")     // start the program and find its window
    .Fill("#XmlPath", xml)                               // type into the control with AutomationId XmlPath
    .Click("#Validate")                                  // press the Validate button once
    .ShouldDisplay("Accepted")                           // wait until "Accepted" is on screen
    .RunAsync();                                         // only now does anything happen
```

Three rules cover most of the behavior:

- **Selectors.** `#XmlPath` is the AutomationId `XmlPath`. Any other text is the exact, case-sensitive accessible name, such as `Validate`.
- **Actions run once.** `Fill`, `Click`, `Select`, `SetChecked` and `Scroll` are sent a single time and are never repeated, even when the screen is slow.
- **Checks wait.** `ShouldDisplay`, `ShouldNotDisplay`, `ShouldHaveValue` and `ShouldBeEnabled` repeat until they pass or their time runs out, so a test never needs `Thread.Sleep`.

## A suite of tests

Build a suite once with the shared settings and create each test from it. A scenario can be written in business language; the sentences appear in the reports.

```cs
var suite = Talos.Configure()
    .Application(appPath)
    .MainWindow("XML Validator")
    .StepTimeout(TimeSpan.FromSeconds(10))
    .Evidence(e => e.ScreenshotOnFailure().VideoOnFailure())
    .Build();                                            // validates every setting, starts nothing

await suite.Scenario("XML-001", "Accept a valid XML document")
    .Given("I have a valid XML document", ui => ui.Fill("#XmlPath", xmlPath))
    .When("I validate the file", ui => ui.Click("#Validate"))
    .Then("the document is accepted", ui => ui.ShouldDisplay("Accepted"))
    .And("I see a success message", ui => ui.ShouldDisplay("XML validated"))
    .RunAsync();
```

`RunAsync` throws when the test fails, which is what a test framework expects. `TryRunAsync` returns a `RunResult` with the status (`Passed`, `Failed`, `TimedOut`, `Cancelled` or `InfrastructureError`), the ordered step events, the report location and any warnings.

## Harder screens

| Situation | Use |
|---|---|
| Two controls with the same name | `Within("Address", panel => panel.Click("Save"))` |
| A dialog opened by the window | `InDialog("Confirmation", dialog => dialog.Click("Yes"))` |
| A window that replaces the first one, for example after a login | `Click("#Enter").SwitchToWindow("#MainForm")` |
| A program that is already running | `Talos.AttachToWindow("Registration")`. It is never closed by the test |
| A splash screen before the real window | `ReadyWhen("#XmlPath")` |
| Command-line arguments | `Arguments("--registration")` |

An unscoped command that matches two controls fails at once with `AmbiguousElement` and sends nothing: TalosStep never guesses which control you meant.

## Evidence

```cs
.Evidence(e => e
    .ScreenshotOnFailure()
    .VideoOnFailure()
    .Mask("XmlPath"))                                    // blacked out in memory before any file is written
```

Each attempt gets its own folder, `artifacts/evidence/{runId}/{caseId}/attempt-NN/`, with `failure.png`, `recording.mp4`, one line per step in `steps.jsonl` and a `manifest.json`. Only the test window is captured, never the whole desktop. The first line of `steps.jsonl` whose `state` is not `Passed` is the failing step, with its position in the video.

## Settings without code

Settings come from built-in defaults, then `talosstep.json` in the working directory, then `TALOSSTEP_*` environment variables, then fluent calls in code. Each later source overrides only the options it names.

```json
{
  "mainWindow": "XML Validator",
  "readyControl": "#XmlPath",
  "stepTimeoutMs": 12000,
  "screenshotOnFailure": true,
  "video": "OnFailure"
}
```

## Prepare and clean the environment

`WithLifecycle` attaches an `ApplicationLifecycle` plan to a suite: setup commands and dependencies before launch, commands after the application exits, and cleanup of everything the attempt started. See the [TalosStep.Lifecycle](https://www.nuget.org/packages/TalosStep.Lifecycle) package.

## Packages

| Package | Target | Use it for |
|---|---|---|
| **TalosStep.Windows** | `net10.0-windows10.0.19041.0` | Desktop tests on Windows. Brings in everything below |
| [TalosStep](https://www.nuget.org/packages/TalosStep) | `net10.0` | The fluent API, settings and evidence, with your own sessions on any OS |
| [TalosStep.Lifecycle](https://www.nuget.org/packages/TalosStep.Lifecycle) | `net10.0` | Setup, readiness, launch and cleanup of processes |
| [TalosStep.MSTest](https://www.nuget.org/packages/TalosStep.MSTest) | `net10.0` | MSTest cases from feature files, and evidence in the test results |
| [TalosStep.Gherkin](https://www.nuget.org/packages/TalosStep.Gherkin) | `net10.0` | Reading English feature files and binding steps |
| [TalosStep.Core](https://www.nuget.org/packages/TalosStep.Core) | `net10.0` | The portable execution engine |

## Learn more

- [Full guide](https://github.com/MarlonReis/Talos#overview), from the first test to CI with quality gates
- [Patterns behind each command](https://github.com/MarlonReis/Talos#uia-actions)
- [Eight complete use cases](https://github.com/MarlonReis/Talos#cases)
- [Troubleshooting](https://github.com/MarlonReis/Talos#troubleshooting)
- [Exact public API](https://github.com/MarlonReis/Talos/blob/main/docs/fluent-api.txt)
- [Issues](https://github.com/MarlonReis/Talos/issues)

UI tests drive the real desktop: run them in a dedicated session and use synthetic data only.
