<img src="docs/assets/talosstep-logo.png" alt="TalosStep" width="320">

# TalosStep

[![CI](https://img.shields.io/github/actions/workflow/status/MarlonReis/Talos/portable.yml?branch=main&label=CI&logo=github)](https://github.com/MarlonReis/Talos/actions/workflows/portable.yml)
[![Release](https://img.shields.io/endpoint?url=https%3A%2F%2Fraw.githubusercontent.com%2FMarlonReis%2FTalos%2Fbadges%2Frelease.json)](https://github.com/MarlonReis/Talos/releases)
[![NuGet](https://img.shields.io/nuget/vpre/TalosStep?label=nuget&logo=nuget)](https://www.nuget.org/packages/TalosStep)
[![Coverage](https://img.shields.io/endpoint?url=https%3A%2F%2Fraw.githubusercontent.com%2FMarlonReis%2FTalos%2Fbadges%2Fcoverage.json)](https://github.com/MarlonReis/Talos/actions/workflows/coverage.yml)
[![Mutation score of Core and Gherkin](https://img.shields.io/endpoint?url=https%3A%2F%2Fraw.githubusercontent.com%2FMarlonReis%2FTalos%2Fbadges%2Fmutation.json)](https://github.com/MarlonReis/Talos/actions/workflows/mutation.yml)
[![Stryker dashboard](https://img.shields.io/endpoint?style=flat&url=https%3A%2F%2Fbadge-api.stryker-mutator.io%2Fgithub.com%2FMarlonReis%2FTalos%2Fmain)](https://dashboard.stryker-mutator.io/reports/github.com/MarlonReis/Talos/main)
[![Vulnerabilities](https://github.com/MarlonReis/Talos/actions/workflows/vulnerabilities.yml/badge.svg?branch=main)](https://github.com/MarlonReis/Talos/actions/workflows/vulnerabilities.yml)
[![CodeQL](https://github.com/MarlonReis/Talos/actions/workflows/codeql.yml/badge.svg?branch=main)](https://github.com/MarlonReis/Talos/actions/workflows/codeql.yml)
[![OpenSSF Scorecard](https://img.shields.io/ossf-scorecard/github.com/MarlonReis/Talos?label=openssf%20scorecard)](https://scorecard.dev/viewer/?uri=github.com/MarlonReis/Talos)
[![.NET 10](https://img.shields.io/badge/.NET-10-512BD4)](https://dotnet.microsoft.com/download/dotnet/10.0)
[![Portable library on Windows, Linux and macOS; desktop automation on Windows 10 build 19041 or later](https://img.shields.io/badge/platform-Windows%20%7C%20Linux%20%7C%20macOS-0078D4)](#verify-modes)

**Every step verified.**

TalosStep is a C# framework for end-to-end tests of Windows applications. A test opens a WPF, WinForms or console program, acts on it like a user, checks the result and keeps masked screenshots and video when something goes wrong. When you need more, the same test can prepare the environment before the application starts and clean it up afterward, read its steps from an English Gherkin file and run under quality gates in CI.

> **Status: 0.3.0, source preview.** The repository builds 16 projects. Six are libraries and one is a project template, and you can pack all seven locally. Every project builds on Windows, Linux and macOS; the desktop backend drives applications only on Windows. NuGet.org has the libraries and the template. The last measured revision passed 641 portable and 466 Windows tests with complete line, method, block and branch coverage on one Windows host. This checkout adds mutation tests, so the [test inventory](docs/test-inventory.json) now expects 756 portable and 524 Windows results. The portable suite passed on macOS. The release workflow runs both suites on Windows before it publishes a version. See the [validation record](docs/validation.md) and the [acceptance matrix](docs/acceptance.md).

<a id="overview"></a>

## How to read this guide

The guide is a ladder. Each level adds one idea to the previous one, so you can stop as soon as your tests do what you need and come back later for the rest.

| Level | You will learn to | Time |
|---|---|---|
| [1. Install and run the sample](#start) | Build the repository and watch a test drive a real window | 10 min |
| [2. Your first test](#first) | Write a test of a few lines against the sample application | 10 min |
| [3. Organize tests in a suite](#api) | Share settings between tests and write steps in a business language | 15 min |
| [4. Configure without code](#settings) | Move settings to a JSON file and to environment variables | 10 min |
| [5. Handle harder screens](#uia) | Scope repeated controls, confirm dialogs and attach to a running program | 15 min |
| [6. Keep evidence](#evidence) | Save masked screenshots and video, and find the failing step | 15 min |
| [7. Prepare and clean the environment](#lifecycle) | Run setup tools, wait for services and clean up after the application exits | 20 min |
| [8. Write tests in Gherkin](#bdd) | Turn English feature files into MSTest cases | 20 min |
| [9. Run in CI with quality gates](#ci) | Filter tests, run them in a pipeline and measure coverage and mutation | 30 min |

After the levels come [eight complete use cases](#cases), a [troubleshooting table](#troubleshooting), the [reference](#reference) and [maintenance notes](#maintenance).

### What happens when a test runs

```mermaid
flowchart TD
  G["English feature file"] --> M["Generated MSTest cases"]
  M --> B["Step bindings"]
  B --> P["Fluent test plan"]
  C["C# caller"] --> P
  P --> L["Application lifecycle"]
  L --> U["Windows UI Automation"]
  L --> X["Console streams"]
  U --> E["Masked evidence"]
  U --> R["Test result"]
  X --> R
  E --> R
  R --> T["TRX and CI artifacts"]
```

You only need the middle of this picture to start: a C# caller, a test plan and Windows UI Automation. The other boxes appear one level at a time.

<a id="start"></a>

## Level 1. Install and run the sample

**You need** Windows 10 build 19041 or later, the .NET 10 SDK, an unlocked desktop session and internet access to NuGet.org for the first restore. Use test data only.

**1. Build and test everything.** Open PowerShell in the folder that contains `TalosStep.slnx` and run:

```powershell
.\Verify.cmd
```

The first time, it creates the package lock files, restores, audits the packages, builds and runs the standard tests. It never installs the SDK and never publishes anything. Windows open and close by themselves while it runs: do not use the keyboard or mouse until it ends. A successful run ends with exit code 0, and the results are in a new folder under `artifacts/`.

**2. Watch a test drive the sample application.** The build produced `PayrollDemo.exe`, a small WPF window called `XML Validator`. The consumer example validates one good and one bad document in it:

```powershell
$demo = (Resolve-Path '.\examples\TalosStep.PayrollDemo\bin\Release\net10.0-windows10.0.19041.0\PayrollDemo.exe').Path
dotnet run --project examples/TalosStep.Consumer -c Release --no-build -- $demo
```

It prints one line per attempt with its status and the location of its report. That is all you need to see TalosStep at work. Next, you will write that kind of test yourself.

<details>
<summary>More about the installation</summary>

#### Full requirements

| Need | Details |
|---|---|
| Operating system | Windows 10 build 19041 or later to drive applications. Linux and macOS build every project and run, measure and mutate the portable part with `./verify.sh` |
| SDK | .NET 10 SDK. `global.json` asks for 10.0.100 with feature roll-forward and the Microsoft Testing Platform runner |
| Workloads | Windows Desktop targeting pack (WPF and WinForms) and the Windows SDK projections |
| Desktop | An unlocked interactive session at the same privilege level as the application, with one UI job per session. A headless service cannot run the UI checks |
| Media | Windows media components with an H.264 encoder and decoder, for MP4 evidence |
| Network | NuGet.org for the first restore. The test projects use `MSTest.Sdk/4.5.3` |

#### The same steps without Verify.cmd

```powershell
dotnet --list-sdks
dotnet run --project tools/TalosStep.Build -c Release -- bootstrap
if ($LASTEXITCODE -ne 0) { throw 'Review restore, build and package audit logs.' }
dotnet run --project tools/TalosStep.Build -c Release -- test Smoke
if ($LASTEXITCODE -ne 0) { throw 'The smoke test failed.' }
$project = '.\tests\TalosStep.Lifecycle.Checks\TalosStep.Lifecycle.Checks.csproj'
dotnet run --project $project --configuration Release --no-build
if ($LASTEXITCODE -ne 0) { throw 'Lifecycle checks failed.' }
```

Review the generated lock files (versions, hashes, publisher and package IDs) and commit them before you enable CI. After that, every restore is locked:

```powershell
dotnet --list-sdks
dotnet restore TalosStep.slnx --locked-mode
dotnet build TalosStep.slnx -c Release --no-restore
dotnet run --project tools/TalosStep.Build -c Release -- audit
```

`--locked-mode` fails when a lock file does not match the resolved graph. `audit` accepts only Microsoft packages that are listed in `docs/dependencies.json`, come from the single NuGet.org feed in `NuGet.Config` and match their lock hash and signature. A name that merely starts with `Microsoft.` is not enough. Never bypass the audit.

The lifecycle checks open and close a temporary window, print lines such as `OK  fixed delay and cleanup` and exit with 0. The optional Bash check is skipped by default.

<a id="verify-modes"></a>

#### Verify.cmd modes

On Linux and macOS, `./verify.sh` takes the same modes. `test` and `quality` build every project, the Windows ones against the official targeting packs, run the portable suite and hold `TalosStep.Core` and `TalosStep.Gherkin` to the coverage gate. The report records that the desktop suite was not run. `pack`, `all` and `release` need Windows and stop with a message.

| Command | What it runs |
|---|---|
| `.\Verify.cmd` | `test`: restore, audit, build, the portable and Windows suites and the lifecycle checks |
| `.\Verify.cmd quality` | `test` plus coverage measurement |
| `.\Verify.cmd pack` | Local packages and a clean consumer built against them |
| `.\Verify.cmd all` | Everything, including a full mutation campaign. Isolated hosts only, see [Level 9](#verify-all) |
| `.\Verify.cmd release` | `all` plus the release gates for a reviewed revision |

#### The sample application

| Start `PayrollDemo.exe` with | Window | Used by |
|---|---|---|
| no argument | `XML Validator` with `#XmlPath`, `#Validate`, a status (`Accepted` or `Rejected`), a message (`XML validated`, `Invalid XML` or `File not found`) and a `Clicks: n` counter | Levels 2 to 6, UC03, UC04, UC07 |
| `--registration` | `Registration` with two panels, `Address` and `Contact`, each with its own `Save` button and an owned `Confirmation` dialog | Level 5, UC05 |
| `--controls` | Text boxes (one read-only), a list, a normal and a three-state check box, a disabled button and a scrollable area | Control pattern tests |
| `--splash` | A `Starting` window for 750 ms before the real window | Readiness tests |

</details>

<a id="first"></a>

## Level 2. Your first test

**1. Create a test program** next to the repository and reference the framework:

```powershell
dotnet new console -o .\samples\MyTests --framework net10.0
dotnet add .\samples\MyTests\MyTests.csproj reference .\src\TalosStep.Windows\TalosStep.Windows.csproj
```

**2. Make it a Windows project.** In `samples/MyTests/MyTests.csproj`, set the target framework and enable WPF:

```xml
<TargetFramework>net10.0-windows10.0.19041.0</TargetFramework>
<UseWPF>true</UseWPF>
```

**3. Write the test** in `samples/MyTests/Program.cs`:

```cs
using TalosStep;

string app = args[0];                                    // absolute path to PayrollDemo.exe
string xml = Path.Combine(Path.GetTempPath(), "valid.xml");
File.WriteAllText(xml, "<Demo id=\"1\" />");

await Talos.Application(app).Window("XML Validator")      // start the program and find its window
    .Fill("#XmlPath", xml)                                // type into the control with AutomationId XmlPath
    .Click("#Validate")                                   // press the Validate button once
    .ShouldDisplay("Accepted")                            // wait until "Accepted" is on screen
    .RunAsync();                                          // only now does anything happen
```

**4. Run it** with the path of the sample application:

```powershell
$demo = (Resolve-Path '.\examples\TalosStep.PayrollDemo\bin\Release\net10.0-windows10.0.19041.0\PayrollDemo.exe').Path
dotnet run --project .\samples\MyTests -c Release -- $demo
```

The window opens, the path is typed, the button is pressed and the window closes. Change `"Accepted"` to `"Rejected"` and run again: after the step time (10 seconds) the test fails with a timeout. That is the whole idea of TalosStep.

Three rules are worth knowing from the start:

- **Selectors.** `#XmlPath` means the AutomationId `XmlPath`. Without `#`, the text is the exact accessible name, for example `Validate`. Names are case-sensitive.
- **Actions run once.** `Fill` and `Click` are sent a single time and never repeated, even when the screen is slow.
- **Checks wait.** `ShouldDisplay` and the other `Should...` checks repeat until they pass or their time runs out, so you never need a `Thread.Sleep`.

<a id="api"></a>

## Level 3. Organize tests in a suite

When you have more than one test, build a **suite** once with the shared settings and create each test from it. A suite can also describe a test in business language with `Given`, `When` and `Then`. The example writes the same case in three ways:

```csharp
using System;
using TalosStep;

string appPath = args[0];
string xmlPath = args[1];

// Build the suite. Nothing is launched. Invalid settings are reported together.
var suite = Talos.Configure()
    .Application(appPath)
    .MainWindow("XML Validator")
    .StepTimeout(TimeSpan.FromSeconds(10))
    .Evidence(e => e.ScreenshotOnFailure().VideoOnFailure())
    .Build();

// BDD form. Scenario, Given, When, Then, And and But only add steps to an in-memory plan.
// RunAsync is the only call that starts the application.
await suite.Scenario("XML-001", "Accept a valid XML document")
    .Given("I have a valid XML document", ui => ui.Fill("#XmlPath", xmlPath))
    .When("I validate the file", ui => ui.Click("#Validate"))
    .Then("the document is accepted", ui => ui.ShouldDisplay("Accepted"))
    .And("I see a success message", ui => ui.ShouldDisplay("XML validated"))
    .RunAsync();

// Direct form. It builds the same commands in the same order.
await suite.Direct("XML-001")
    .Fill("#XmlPath", xmlPath)
    .Click("#Validate")
    .ShouldDisplay("Accepted")
    .ShouldDisplay("XML validated")
    .RunAsync();

// Shortcut. The window title is set and Build runs for you.
await Talos.Application(appPath).Window("XML Validator")
    .Fill("#XmlPath", xmlPath)
    .Click("#Validate")
    .ShouldDisplay("Accepted")
    .RunAsync();
```

- **BDD form** (`Scenario` with `Given`, `When`, `Then`, `And`, `But`): the sentences appear in the reports, which helps people who do not read code.
- **Direct form** (`Direct`): the same commands without sentences.
- **Shortcut** (`Talos.Application(...).Window(...)`): the form from Level 2, for one-off tests.

Choose one form per test. Everything before `RunAsync` only builds a plan in memory, so building a suite or a plan never opens a window. A plan runs once: running it again is refused, and a new attempt needs a new plan.

**Action and check commands.**

| Command | Does |
|---|---|
| `Fill(selector, text)` | Types the text into a text control |
| `Click(selector)` | Presses a button |
| `Select(selector, item)` | Selects an item of a list or combo box |
| `SetChecked(selector, true or false)` | Puts a check box in that state. Repeating it changes nothing |
| `Scroll(selector, percent)` | Scrolls to a position from 0 to 100 |
| `ShouldDisplay(text)` / `ShouldNotDisplay(text)` | Waits until the text is shown / is not shown |
| `ShouldHaveValue(selector, value)` | Waits until the control holds that value |
| `ShouldBeEnabled(selector)` | Waits until the control is enabled |
| `CaptureScreenshot(name)` | Saves a picture of the window at that point (Level 6) |

**Results.** `RunAsync` throws when the test fails, which is what a test framework expects. If you prefer to inspect the outcome, `TryRunAsync` returns a `RunResult` with the status (`Passed`, `Failed`, `TimedOut`, `Cancelled` or `InfrastructureError`), the ordered step events, the report location, the original error and any warnings.

<details>
<summary>Time limits, failures and cancellation in detail</summary>

The defaults are 30 seconds to open the application, 10 seconds per step and 120 seconds per attempt. Checks repeat every 150 ms. A step gets the smaller of its limit and the time left in the attempt. A step that would finish exactly at its limit counts as timed out.

`RunAsync` throws the first cause, so a test fails for the original reason. A later error, for example while closing the application, is kept in `RunResult.Warnings`. Cancelling the token ends the attempt as `Cancelled` and throws `OperationCanceledException`. Reaching a time limit ends it as `TimedOut` and throws `TimeoutException`. An empty plan, a second `RunAsync` and a call while the first is still running throw `InvalidOperationException`. The executor never repeats a scenario automatically.

| Operation | Effect |
|---|---|
| `Talos.Configure()`, `Application`, `MainWindow`, `ReadyWhen`, `StepTimeout`, `OpenTimeout`, `AttemptTimeout`, `PollEvery`, `Evidence` | Change the builder only. Suites already built do not change |
| `Build()` | Validates every setting together and returns an independent suite. Starts nothing, writes nothing |
| `Scenario`, `Given`, `When`, `Then`, `And`, `But`, `Direct` and every command | Add to a plan in memory |
| `RunAsync(token)`, `TryRunAsync(token)` | Start the application, drive it and write evidence |

</details>

<a id="settings"></a>

## Level 4. Configure without code

Settings can come from four places. A later one overrides only the options it names:

1. Built-in defaults.
2. `talosstep.json` in the working directory, or the file passed to `Talos.Configure(path)`.
3. `TALOSSTEP_*` environment variables.
4. Fluent calls in code, such as `.StepTimeout(...)`.

Start by copying `talosstep.example.json` as `talosstep.json` into the folder you run the tests from:

```json
{
  "mainWindow": "XML Validator",
  "readyControl": "#XmlPath",
  "stepTimeoutMs": 12000,
  "openTimeoutMs": 30000,
  "attemptTimeoutMs": 120000,
  "pollMs": 150,
  "screenshotOnFailure": true,
  "video": "OnFailure",
  "evidenceRequired": true,
  "framesPerSecond": 4,
  "queueCapacity": 8,
  "finalizationTimeoutMs": 30000
}
```

With this file, `Talos.Configure().Application(app).Build()` already knows the window title, the ready control and the evidence policy. To change one value on a single machine or CI job without touching the file, use a variable:

```powershell
$env:TALOSSTEP_STEP_TIMEOUT_MS = '7000'     # overrides 12000 from the file
# ... run the tests ...
Remove-Item Env:TALOSSTEP_STEP_TIMEOUT_MS
```

A `.StepTimeout(TimeSpan.FromSeconds(5))` in code would still win, giving 5000 ms. Durations are in milliseconds. A malformed file, an unknown key or an invalid value stops `Build()` with a message that lists every problem.

<details>
<summary>All settings</summary>

| JSON field | Environment variable (`TALOSSTEP_` + ...) | Fluent option and default |
|---|---|---|
| `application` | APPLICATION | `Application(path)`. An existing absolute .exe path |
| `mainWindow` | MAIN_WINDOW | `MainWindow(title)` or `Window(title)`. Required for desktop tests |
| `readyControl` | READY_CONTROL | `ReadyWhen(selector)`. None by default |
| `openTimeoutMs` | OPEN_TIMEOUT_MS | `OpenTimeout(time)`. 30000 |
| `stepTimeoutMs` | STEP_TIMEOUT_MS | `StepTimeout(time)`. 10000 |
| `attemptTimeoutMs` | ATTEMPT_TIMEOUT_MS | `AttemptTimeout(time)`. 120000 |
| `pollMs` | POLL_MS | `PollEvery(time)`. 150, range 1 through 200 |
| `screenshotOnFailure` | SCREENSHOT_ON_FAILURE | `ScreenshotOnFailure()`. Off by default |
| `video` | VIDEO | `DisableVideo()` by default, `VideoOnFailure()` or `AlwaysRecordVideo()`. Values `Off`, `OnFailure`, `Always` |
| `evidenceDirectory` | EVIDENCE_DIRECTORY | `Directory(path)`. Absolute path. Default under `artifacts/evidence` |
| `evidenceRequired` | EVIDENCE_REQUIRED | `Required(true)` by default |
| `framesPerSecond` | FRAMES_PER_SECOND | `FramesPerSecond(4)`. Range 1 through 30 |
| `queueCapacity` | QUEUE_CAPACITY | `QueueCapacity(8)`. Range 1 through 64 |
| `finalizationTimeoutMs` | FINALIZATION_TIMEOUT_MS | `FinalizeWithin(time)`. 30000 |

Every timeout must be positive and at most 24 hours. An explicit path given to `Talos.Configure(path)` must exist.

</details>

<a id="uia"></a>

## Level 5. Handle harder screens

Real applications have repeated buttons, confirmation dialogs and windows that are already open. These tools cover them:

| Situation | Use |
|---|---|
| Two controls with the same name | `Within("Address", panel => panel.Click("Save"))` searches only inside that panel |
| A dialog opened by the window | `InDialog("Confirmation", dialog => dialog.Click("Yes"))` |
| A window that replaces the first one, for example after a login | `Click("#Enter").SwitchToWindow("#MainForm")` |
| A program that is already running | `Talos.AttachToWindow("Registration")`. It is never closed by the test |
| A splash screen before the real window | `ReadyWhen("#XmlPath")`: the window counts only once that control exists |
| Extra command-line arguments | `Arguments("--registration")`, one argument per value |

```csharp
using System;
using TalosStep;

string appPath = args[0];
string xmlPath = args[1];

// A control by AutomationId. A selector that starts with # is an AutomationId. Any other selector is the exact accessible name.
await Talos.Application(appPath).Window("XML Validator")
    .Fill("#XmlPath", xmlPath)
    .Click("Validate")
    .ShouldDisplay("XML validated")
    .RunAsync();

// Two buttons with the same name. An unscoped Click("Save") is refused and clicks nothing.
// The panel scope picks one of them. The dialog scope reaches the confirmation window that the click opens.
await Talos.AttachToWindow("Registration")
    .Within("Address", panel => panel.Click("Save"))
    .InDialog("Confirmation", dialog => dialog.Click("Yes"))
    .ShouldDisplay("Address saves: 1")
    .RunAsync();
```

Without the scope, `Click("Save")` would fail at once and click nothing, with this message:

```text
AmbiguousElement: provide a unique ID or scope.
```

That is on purpose: TalosStep never guesses which control you meant.

<details>
<summary>How windows and controls are found</summary>

#### Window entry points

| Entry point | Behavior |
|---|---|
| `Talos.Application(path).Window(title)` | Launches and owns a new process, and closes it at the end |
| `Talos.Window(title)` | Same, with the executable from configuration |
| `Talos.Application(path).AttachToWindow(title)` | Attaches to an existing window of that executable, in the test session, with that exact title |
| `Talos.AttachToWindow(title)` | Attaches to the only window with that title. Use it only in a controlled session |

The search is tied to one process, to the Windows session of the test and to the creation time of the process. With `Application(path)` it also checks the file path. Two matching windows are an error. An attached application is never closed; only the link is released.

#### Control lookup

The locator is resolved again on every query, so a recreated control is found anew. Zero matches mean wait, and more than one is `AmbiguousElement`. Names are compared character by character: `Validação` matches neither `Validacao` nor `validação`, and a spelling that stores the accent as a separate character is refused too. Each scope restores its parent for the next command.

<a id="uia-actions"></a>

#### Patterns behind each command

Every action needs a real UI Automation pattern on an enabled control. It never uses the mouse position, the keyboard focus or the clipboard, so another window in front does not change where the input goes. A control without the pattern fails with `NotSupportedException`, because waiting cannot fix it.

| Command | Pattern | Waits while |
|---|---|---|
| `Fill(selector, text)` | Value | The control is missing, disabled or read-only |
| `Click(selector)` | Invoke | The control is missing or disabled |
| `Select(selector, item)` | SelectionItem on the item | The item is missing. Only real items count, never a label with the same text |
| `SetChecked(selector, value)` | Toggle | The control is missing or disabled. A box already in that state is left alone. A three-state box is refused |
| `Scroll(selector, percent)` | Scroll | The control is missing or disabled |
| `ShouldHaveValue(selector, expected)` | Value | The text is different |
| `ShouldDisplay`, `ShouldNotDisplay`, `ShouldBeEnabled` | None | The condition is not true yet |

**One input, never two.** Lookup and dispatch are separate, and nothing is sent before the last check. A window that owns an open modal dialog receives nothing, because Windows ignores input there. Once an input has been sent, a failure cannot be told apart from success, so the step stops with `DispatchException` and the input is never repeated. Check the effect with a read-only step, for example `ShouldDisplay("Address saves: 1")`.

**Provider isolation.** Every UI Automation call runs on one dedicated MTA thread, and the step deadline belongs to the caller. If the worker hangs and cannot be stopped, it is marked unusable and the next step fails at once with `InfrastructureException`. Recycle the test worker after that failure.

**Why the managed client.** The adapter uses `System.Windows.Automation` from the Windows Desktop references the project already needs, so it adds no package. `TalosStep.Core` and `TalosStep.Gherkin` do not reference UI Automation at all.

</details>

<a id="evidence"></a>

## Level 6. Keep evidence

When a desktop test fails, a picture of the screen saves a lot of guessing. Turn it on in the suite, or in `talosstep.json` as in Level 4:

```cs
.Evidence(e => e.ScreenshotOnFailure().VideoOnFailure())
```

Each attempt gets its own folder:

```text
artifacts/evidence/{runId}/{caseId}/attempt-NN/
    failure.png        the last masked frame of a failed attempt
    shot-<name>.png    one file for each CaptureScreenshot
    recording.mp4      the verified recording, when it is kept
    steps.jsonl        one line for each step
    manifest.json      written last, lists only files that exist
```

| Policy | Attempt passed | Attempt failed or cancelled |
|---|---|---|
| `ScreenshotOnFailure()` | Nothing | `failure.png` |
| `VideoOnFailure()` | The recording is dropped | `recording.mp4` |
| `AlwaysRecordVideo()` | `recording.mp4` | `recording.mp4` |
| `DisableVideo()` | No recording | No recording |

Only the test window is captured, never the whole desktop. To hide a sensitive field, add `Mask("XmlPath")` with its AutomationId: it is blacked out in memory before any file is written. The next example sets every option:

```csharp
using System;
using TalosStep;

var suite = Talos.Configure()
    .Application(@"C:\QA\PayrollDemo.exe")
    .MainWindow("XML Validator")
    .Evidence(evidence => evidence
        .Directory(@"C:\QA\evidence")
        .ScreenshotOnFailure()
        .VideoOnFailure()
        .FramesPerSecond(4)
        .QueueCapacity(8)
        .FinalizeWithin(TimeSpan.FromSeconds(30))
        .Required(true)
        .Mask("XmlPath"))
    .Build();

await suite.Direct("XML-001")
    .Fill("#XmlPath", @"C:\QA\valid.xml")
    .Click("#Validate")
    .CaptureScreenshot("accepted")
    .ShouldDisplay("Accepted")
    .RunAsync();
```

`Required(false)` turns an evidence problem into a warning on a test that passed. An evidence problem never replaces the real failure of a test.

### Find the failing step

1. Open `manifest.json`. `status` and `failure` give the outcome and the first failure, `warnings` the secondary problems and `video.state` whether a recording exists.
2. Open `steps.jsonl`. The first line whose `state` is not `Passed` is the failing step. It names the operation, the selector, the feature file and line, and `videoOffsetMs`, the position to seek in the video.
3. The log never holds typed or read text, so it is safe to share inside the team.

This program prints the failing step of one attempt folder:

```csharp
using System;
using System.IO;
using System.Text.Json;

string attempt = args.Length > 0 ? args[0] : @"artifacts\evidence\RUN\CASE\attempt-01";
foreach (string line in File.ReadLines(Path.Combine(attempt, "steps.jsonl")))
{
    using var document = JsonDocument.Parse(line);
    var step = document.RootElement;
    if (step.GetProperty("state").GetString() == "Passed") continue;
    Console.WriteLine($"Step {step.GetProperty("order").GetInt32()} ({step.GetProperty("operation").GetString()}, " +
        $"{step.GetProperty("selector").GetString()}) ended with {step.GetProperty("state").GetString()}.");
    var origin = step.GetProperty("origin");
    if (origin.TryGetProperty("source", out var source) && origin.TryGetProperty("line", out var number))
        Console.WriteLine($"Feature {source.GetString()}, line {number.GetInt32()}.");
    if (origin.TryGetProperty("row", out var row)) Console.WriteLine($"Examples row on line {row.GetInt32()}.");
    if (step.TryGetProperty("videoOffsetMs", out var offset))
        Console.WriteLine($"Seek recording.mp4 to {TimeSpan.FromMilliseconds(offset.GetDouble()):mm\\:ss\\.fff}.");
    break;
}
```

<details>
<summary>How the capture works and what can go wrong</summary>

Before the first action, the run checks that a frame can be captured, that MP4 is available and that the disk has room: 32 MB for screenshots and 256 MB with video. Files are written under a temporary name and then renamed, so an interrupted run leaves no half file. A video is kept only after it was reopened and one frame was decoded; `video.state` is then `Retained`, otherwise `Discarded`, `Unavailable` or `Disabled`. When the build tool runs the tests, the root is `artifacts/<execution>/evidence`. In MSTest, `MsTestEvidence` attaches the listed files to the test result after cleanup.

| Part | Type | Job | Refuses or reports |
|---|---|---|---|
| Window target | `UiaWindowTarget` (`IWindowTarget`) | Confirms the process, session, visibility, size and protected controls | Another owner or session, a minimized, hidden or closed window, a size outside 2 to 8192 pixels, a missing mask |
| Frame source | `PrintWindowSource` (`IFrameSource`) | Reads the pixels of that one window handle | A failed read |
| Masker | `BlackoutMasker` (`IFrameMasker`) | Paints the protected regions black in memory | A mask that is empty or outside the frame |
| Grabber | `FrameGrabber` | Returns a frame only when nothing moved during the read | A moved or resized window or mask |
| Image encoder | `PngImageEncoder` (`IImageEncoder`) | Writes the masked frame as PNG | Nothing |
| Recorder | `RecordingSession` | Keeps a bounded queue of masked frames | No safe frame, a finalization that runs out of time |
| Video encoder and verifier | `FrameEncoder`, `VideoVerifier` | Renders the H.264 MP4, reopens it and decodes a frame | A file without duration or decodable frame |
| Store | `EvidenceStore` (`IEvidenceFiles`) | Writes, renames and checks free space | An existing folder, too little space, a full disk |
| Retention | `RetentionPolicy` | Decides after the attempt what is kept | Nothing |
| Report | `EvidenceReport` | Writes `steps.jsonl` and `manifest.json` from safe fields only | Nothing |

Every evidence problem has the code `EvidenceUnavailable` and a fixed English message, such as `EvidenceUnavailable: not enough disk space.`, `EvidenceUnavailable: the disk is full.`, `EvidenceUnavailable: invalid recording.`, `EvidenceUnavailable: window geometry changed.` or `EvidenceUnavailable: invalid capture target.`

- If the test already failed, that failure stays the result and the problems go to `Exception.Data["EvidenceProblems"]`.
- If the test passed and evidence is required, the attempt fails with the problem. With `Required(false)` it passes with a warning.
- Cancellation stops the recorder within the finalization limit and removes the temporary files.

Masks cannot detect sensitive text drawn on custom surfaces. Use synthetic data and restrict access to artifacts, TRX files and traces.

</details>

<a id="lifecycle"></a>

## Level 7. Prepare and clean the environment

Many applications need something before they open: a seeded database, a running service, a configuration file. And something after they close: an export, a cleanup. `ApplicationLifecycle` runs those steps in a guaranteed order:

1. **Before launch:** setup commands, in order. Any failure means the application never starts.
2. **Application:** started once. Your test runs against it.
3. **After exit:** once the exit is confirmed, the after-exit commands run, even if the test failed.
4. **Cleanup:** everything the attempt started is closed, in reverse order.

### Step 1: a lifecycle without a window

This program checks the order with three short processes and needs only `TalosStep.Lifecycle`. Create it from the repository root:

```powershell
dotnet new console -o .\samples\FirstRun --framework net10.0
```

Set `TargetFramework` in `samples/FirstRun/FirstRun.csproj` to `net10.0-windows`, then add the reference:

```powershell
dotnet add .\samples\FirstRun\FirstRun.csproj reference .\src\TalosStep.Lifecycle\TalosStep.Lifecycle.csproj
```

Replace `samples/FirstRun/Program.cs` with:

```csharp
using System;
using System.IO;
using System.Linq;
using TalosStep.Lifecycle;

if (args is ["write", var file, var value])
{
    File.AppendAllText(file, value + Environment.NewLine);
    return;
}

var app = Environment.ProcessPath
    ?? throw new InvalidOperationException("The application path is missing.");
if (!string.Equals(Path.GetFileNameWithoutExtension(app), "FirstRun",
                   StringComparison.OrdinalIgnoreCase))
    throw new InvalidOperationException("Start the FirstRun app host.");

var log = Path.GetTempFileName();
try
{
    var lifecycle = ApplicationLifecycle.Configure()
        .BeforeLaunch(setup => setup.Run(app, "write", log, "prepare"))
        .AfterExit(cleanup => cleanup.Run(app, "write", log, "finish"))
        .Build();

    await lifecycle.RunAsync(app,
        arguments: ["write", log, "validate"],
        onEvent: entry => Console.WriteLine($"{entry.Phase} {entry.State}"));

    var actual = File.ReadAllLines(log);
    if (!actual.SequenceEqual(new[] { "prepare", "validate", "finish" }))
        throw new InvalidOperationException("Unexpected process order.");

    Console.WriteLine(string.Join(" -> ", actual));
}
finally
{
    File.Delete(log);
}
```

```powershell
dotnet run --project .\samples\FirstRun\FirstRun.csproj --configuration Release
if ($LASTEXITCODE -ne 0) { throw 'The first test failed.' }
```

The last line is `prepare -> validate -> finish`. To see a failure, change the **expected** middle entry to `reject`, run again and look for `Unexpected process order.`

### Step 2: a service, a readiness rule and a suite

Now combine it with a desktop suite. The setup seeds data, starts a server and waits for its window. The after-exit commands export and clean up. `WithLifecycle` attaches the plan to the suite.

```csharp
using System;
using TalosStep;
using TalosStep.Lifecycle;

string setupPath = args[0];
string serverPath = args[1];
string exportPath = args[2];
string cleanupPath = args[3];
string appPath = args[4];
string scriptPath = args[5];

var lifecycle = ApplicationLifecycle.Configure()
    .BeforeLaunch(setup => setup
        .Run(setupPath, "--seed")                                  // Must exit with code 0.
        .Start(serverPath)                                         // Stays running. This attempt owns it.
        .WaitForWindow("Test Server", TimeSpan.FromSeconds(30)))   // Ready when its own main window shows.
    .AfterExit(teardown => teardown.Run(exportPath).Run(cleanupPath))
    .Timeouts(attemptTimeout: TimeSpan.FromMinutes(2), commandTimeout: TimeSpan.FromSeconds(30), shutdownTimeout: TimeSpan.FromSeconds(15))
    .Build();

var suite = Talos.Configure()
    .Application(appPath)
    .WithLifecycle(lifecycle)
    .MainWindow("XML Validator")
    .Build();

// The lifecycle also runs without a desktop suite. Each event names the phase, the order, the state and the process.
await lifecycle.RunAsync(appPath, ["--smoke"], onEvent: e => Console.WriteLine($"{e.Phase} {e.Order} {e.State} {e.ProcessId}"));

// Optional. A .sh file needs an interpreter that you already authorized. TalosStep does not install or bundle one.
string? bashPath = Environment.GetEnvironmentVariable("AUTHORIZED_BASH_PATH");
if (bashPath != null)
{
    var withScripts = ApplicationLifecycle.Configure().UseBash(bashPath)
        .BeforeLaunch(setup => setup.Run(scriptPath))
        .Build();
}
```

Building the lifecycle checks nothing and starts nothing. Files are checked, and processes start, only when `RunAsync` runs. Use absolute paths, pass each argument separately and never put secrets in arguments.

**Choose how to wait** for a dependency started with `Start(path)`:

| Rule | Ready when |
|---|---|
| `.WaitFor(TimeSpan.FromSeconds(5))` | The process stayed alive for that time |
| `.WaitForWindow("Test Server", timeout)` | That same process shows a main window with exactly that title |
| `.WaitUntil(() => File.Exists(marker), timeout)` | Your check returns true. It can also be async |

```mermaid
flowchart TD
  A[Validate paths] --> B{Setup ready?}
  B -->|No| H[Release dependencies]
  B -->|Yes| C[Launch application]
  C --> D[Run test or wait]
  D --> E{Exit confirmed?}
  E -->|Yes| F[Run post-exit commands]
  E -->|No| G[Report unconfirmed exit]
  F --> H
  G --> H
  H --> I[Report outcome]
```

<details>
<summary>Lifecycle in detail: methods, phases, failures and scripts</summary>

#### Builder methods

| Method | Behavior |
|---|---|
| `ApplicationLifecycle.Configure()` | Starts an independent configuration |
| `BeforeLaunch(setup => ...)` | Registers ordered prerequisites |
| `Run(filePath, params args)` | Runs a command that must exit with code 0 |
| `Start(filePath, params args)` | Launches an owned dependency, followed by one readiness rule |
| `WaitFor(duration)` | Pauses, or watches a started process during the delay |
| `WaitForWindow(title, timeout)` | Waits for the main window of the dependency launched by `Start` |
| `WaitUntil(isReady, timeout)` | Waits for a synchronous or cancellation-aware async check. Without `Start`, the resource stays externally owned |
| `AfterExit(teardown => ...)` | Registers ordered post-exit commands |
| `Timeouts(attemptTimeout, commandTimeout, shutdownTimeout)` | Defaults 120, 30 and 15 seconds, each positive and at most 24 hours |
| `UseBash(path)` | Allows `.sh` commands with an interpreter you authorized |
| `Build()` | Freezes the plan without starting a process |
| `RunAsync(applicationPath, arguments, test, cancellationToken, onEvent)` | Runs once per call. Without a `test` callback the target must exit on its own |

The `test` callback receives the process ID and a cancellation token, and it is awaited before cleanup, even after cancellation. Each `LifecycleEvent` passed to `onEvent` carries `Phase`, `Order`, `State`, `Duration`, `ProcessId` and `ExitCode`. Use `ApplicationLifecycle.RunConsoleAsync` for bounded console capture.

#### Phases

| Phase in events | What happens | If it fails |
|---|---|---|
| (validation) | The target and every command are checked. Relative paths, a missing file, an unsupported extension and a `.sh` file without an interpreter are refused | Nothing has started |
| `Before` | Setup steps in order. `Run` waits for exit code 0, `Start` keeps a dependency running | The application never starts. No after-exit command runs. Owned dependencies are released |
| `Application` | The application starts once | The failure is the cause. The exit is still confirmed |
| `After` | After-exit commands in order, even if the test failed | The next command still runs. Any failure fails the attempt |
| `Cleanup` | Owned dependencies close in reverse order | The next dependency is still released |

Readiness checks start immediately and repeat at most every 200 ms. A dependency that exits while a later step waits stops the attempt with `DependencyExited`, and it is never restarted. After-exit commands and cleanup have their own time limits, so a test that used the whole attempt time still gets its cleanup.

#### Ownership

The process ID, creation time and session of every started process are recorded and appear in the events (`ProcessId`, `StartedAtUtc`, `SessionId`). Every child gets `TALOSSTEP_ATTEMPT_ID`, the same token as `AttemptToken` in the events. A process is closed by force only if its ID and creation time still match, so a reused ID is never hit. Processes of other people and attached applications are never closed. A second run of the same plan on the same application at the same time is refused with `ApplicationAlreadyRunning`.

#### Failures

The first failure stays the cause. Later errors are in `Exception.Data["SecondaryErrors"]`.

| Situation | Result |
|---|---|
| A setup command exits with 7 | `CommandFailed (exit code 7)`. The application never starts |
| A setup command passes its time limit | `CommandTimeout`. The command is stopped |
| A dependency exits before it is ready | `DependencyExited (PID n, exit code c)` |
| A dependency never becomes ready | `DependencyTimeout`. The dependency is released |
| The application exits with an unexpected code | `ApplicationFailed (exit code c)`. After-exit commands still run |
| The application ignores the close request | It is ended by force and the attempt fails with `ApplicationForcedExit`. With `AllowForcedExit()` it does not fail |
| The exit cannot be confirmed | `ProcessExitUnconfirmed`. After-exit commands are skipped |
| The test and two after-exit commands fail | The test failure is thrown. The other two are in `SecondaryErrors` |

#### Optional shell scripts

The supported flow uses compiled `.exe` helpers. A `.sh` file is accepted only after `UseBash` with an interpreter you already authorized; otherwise it is refused before any effect with `Call UseBash with an authorized interpreter before running .sh files.` No interpreter is bundled. To check scripts on your machine, set `AUTHORIZED_BASH_PATH` and run:

```powershell
$project = '.\tests\TalosStep.Lifecycle.Checks\TalosStep.Lifecycle.Checks.csproj'
if (-not $env:AUTHORIZED_BASH_PATH) { throw 'An authorized interpreter is required.' }
dotnet run --project $project -c Release --no-build -- --bash $env:AUTHORIZED_BASH_PATH
if ($LASTEXITCODE -ne 0) { throw 'The script check failed.' }
```

</details>

<a id="bdd"></a>

## Level 8. Write tests in Gherkin

At this level, the steps of a test live in an English `.feature` file that business people can read and review. TalosStep turns every scenario into an MSTest test during the build.

### The short way: one `.feature`, one `.cs`

Reference `TalosStep.MSTest` (and `TalosStep.Windows` on Windows). Each feature file has one code file with the same name in the same folder. The name connects them, so there is no list to keep.

```text
MyApp.Tests/
  Setup.cs                 once for each project
  Features/
    Validation.feature     what to test
    Validation.cs          how to do it
```

```cs
public class Validation : FeatureTest
{
    protected override void Steps(FeatureSteps steps) => steps
        .Given("the file is {string}",  (screen, file) => screen.Fill("#XmlPath", file))
        .When("I validate the file",    screen => screen.Click("#Validate"))
        .Then("I see {string}",         (screen, text) => screen.ShouldDisplay(text));
}
```

```cs
public class Setup : TalosSetup
{
    protected override void Configure(SuiteBuilder suite) => suite
        .Application("PayrollDemo.exe")          // starts at the folder of the test program
        .MainWindow("XML Validator")
        .Evidence(evidence => evidence.ScreenshotOnFailure());
}
```

| In the `.feature` | In the `.cs` |
|---|---|
| `And`, `But` | The same method as the step before them |
| A text in quotation marks, a whole number | `{string}`, `{int}` |
| `<placeholder>` of a Scenario Outline | Nothing special. Each row arrives with its values already in the sentence |
| A table below a step | `GivenEachRow`, `WhenEachRow` or `ThenEachRow`, which run once for each row: `(screen, row) => screen.ShouldDisplay(row["message"])` |
| A Doc String | One more value, after the values of the sentence |

The sentences belong only to their own feature, so two files can use the same sentence for different things. A feature without code stops the build with the name and the folder of the file to create. A sentence without a step fails its test, before the application opens, with the line of code ready to paste. A step that no sentence uses gives a warning in the build. On Linux and macOS, `.OutsideWindows(sessions)` in the setup runs the same features against an application in memory.

### The long way: your own base class

The rest of this level builds the same connection by hand with `Bindings<T>`. Use it when several features must share their steps or when a step needs its own context. Both ways can live in one project.

**1. Write the feature** in the `support` folder. This is the real XML suite, `support/XmlValidation.feature`:

```gherkin
# language: en
@Desktop @XML
Feature: XML document validation
  As a payroll analyst
  I want to validate a file before submission
  So that I can correct errors before sending it

  Background:
    Given the XML validator is ready

  Rule: Only well-formed Demo documents with a non-empty id are accepted

    @Smoke @XML-001
    Scenario: Accept a valid XML document
      Given I have a valid XML document
      When I validate the file
      Then the document is accepted
      And I see a success message

    @Negative
    Scenario Outline: <caseId> - Reject <problem>
      Given I have the following XML file
        """xml
        <content>
        """
      When I validate the file
      Then I see the following validation result
        | field   | value       |
        | status  | rejected    |
        | message | invalid XML |
      But I do not see a success message

      # Each row runs in a new session.
      Examples: Invalid documents
        | caseId  | problem            | content          |
        | XML-002 | an empty id        | <Demo id="" />   |
        | XML-003 | an unexpected root | <Other id="1" /> |
        | XML-004 | malformed XML      | <Demo id="1">    |

  Rule: A missing file is distinct from an invalid document

    @Negative @XML-005
    Example: The selected file no longer exists
      Given I have selected a valid XML file
      * the selected file has been deleted
      When I validate the file
      Then I see a file not found message
      But I do not see an invalid XML message
```

- `Background` runs before every case.
- Each `Examples` row is a separate test with its own case ID, here `XML-002` to `XML-004`.
- Tags such as `@Smoke` and `@Negative` become test categories that you can filter on in Level 9.

**2. Bind each sentence** to actions and checks. A binding only adds commands to a plan; nothing runs yet. These are the XML bindings from `tests/TalosStep.Windows.Tests/XmlStepDefinitions.cs`:

```csharp
using System;
using System.IO;
using System.Linq;
using TalosStep;
using TalosStep.Core;
using TalosStep.Gherkin;

var bindings = new Bindings<XmlContext>()
    .Define("the XML validator is ready",
        (c, s) => c.Plan.Check(c.Origin(s), ui => ui.ShouldBeEnabled("#Validate")))
    .Define("I have the following XML file",
        (c, s) => c.Select(s, s.Document?.Text ?? throw new FormatException("Expected a Doc String.")))
    .Define("I validate the file",
        (c, s) => c.Plan.Act(c.Origin(s), ui => ui.Click("#Validate")))
    .Define("I see the following validation result", (c, s) =>
    {
        foreach (var row in s.Table.Skip(1))
            c.See(s, row[1] switch { "rejected" => "Rejected", "invalid XML" => "Invalid XML",
                _ => throw new FormatException("Unknown expectation.") });
    })
    .Define("I do not see a success message", (c, s) => c.NotSee(s, "XML validated"));

if (bindings is null) throw new InvalidOperationException("Unreachable.");

sealed record XmlContext(ScenarioCase Item, BusinessPlan Plan, string File)
{
    public StepOrigin Origin(Step step) =>
        new(step.Phase, step.Text, step.Origin.File, step.Origin.Line, Item.Example?.Line, Item.Origin.Line);

    public void Select(Step step, string contents)
    {
        System.IO.File.WriteAllText(File, contents);
        Plan.Act(Origin(step), ui => ui.Fill("#XmlPath", File));
    }

    public void See(Step step, string message) => Plan.Check(Origin(step), ui => ui.ShouldDisplay(message));
    public void NotSee(Step step, string message) => Plan.Check(Origin(step), ui => ui.ShouldNotDisplay(message));
}
```

**3. Build.** `TalosStep.Generator` creates one MSTest method per case, for example `Case_XML_003` in `XmlValidationFeatureTests`. A syntax error, an undefined step or a duplicate case ID stops the build with the file, line and column, so a broken feature never opens a window.

**4. Run one case** by its ID: `dotnet run --project tools/TalosStep.Build -c Release -- test XML-003`.

| Case | Input | Expected result |
|---|---|---|
| XML-001 | `<Demo id="1" />` | `Accepted` and `XML validated` |
| XML-002 | `<Demo id="" />` | `Rejected` and `Invalid XML` |
| XML-003 | `<Other id="1" />` | `Rejected` and `Invalid XML` |
| XML-004 | `<Demo id="1">` | `Rejected` and `Invalid XML` |
| XML-005 | A selected file deleted before validation | `File not found`, no invalid XML message |

A binding can also turn part of a sentence into a typed value. This standalone example reads a number:

```csharp
using System;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using TalosStep.Gherkin;

var feature = FeatureReader.Parse("Feature: Count\nScenario: Submit\nWhen I submit 1 file").Single();
var recorded = new List<int>();
var bindings = new Bindings<List<int>>()
    .Define(@"I submit (\d+) file",
        (match, step) => int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture),
        (values, count, token) =>
        {
            token.ThrowIfCancellationRequested();
            values.Add(count);
            return Task.CompletedTask;
        });
await bindings.Resolve(feature)(recorded, default);
if (recorded.Single() != 1) throw new InvalidOperationException("Unexpected count.");
```

<details>
<summary>Gherkin in detail: syntax, generated code and pipeline</summary>

#### Supported syntax

English is the only dialect. A file without a directive is read as English, and a directive must be the first line and must be `# language: en`. Any other code fails with `file(1,1): Unsupported dialect 'fr'. Only 'en' is supported.`

- Aliases: `Business Need` and `Ability` for Feature, `Example` for Scenario, `Scenario Template` for Scenario Outline and `Scenarios` for Examples.
- A keyword is a header only when a colon follows it directly, so `Given I see Rule: x` stays a step. `Given: x` and a keyword without a sentence are rejected.
- A Data Table cell escapes a pipe as `\|`, a line break as `\n` and a backslash as `\\`.
- A Doc String opens with three double quotes or three backticks, may name a type such as `xml` and keeps indentation relative to the opening fence.
- A case ID is also an evidence folder name: letters, digits, dots, underscores and hyphens, starting with a letter or digit.
- Step text is only matched against registered patterns. It is never compiled, evaluated or passed to a shell.

The parser has not passed a complete upstream Gherkin conformance suite.

#### Generated MSTest cases

Every tag and the case ID become categories. Line numbers refer to `support/XmlValidation.feature`.

| Source | Template line | Data line | Case ID | Method | Categories |
|---|---|---|---|---|---|
| `Scenario: Accept a valid XML document` | 14 | none | XML-001 | `Case_XML_001` | Desktop, XML, Smoke, XML-001 |
| `Examples` row `XML-002` | 21 | 36 | XML-002 | `Case_XML_002` | Desktop, XML, Negative, XML-002 |
| `Examples` row `XML-003` | 21 | 37 | XML-003 | `Case_XML_003` | Desktop, XML, Negative, XML-003 |
| `Examples` row `XML-004` | 21 | 38 | XML-004 | `Case_XML_004` | Desktop, XML, Negative, XML-004 |
| `Example: The selected file no longer exists` | 43 | none | XML-005 | `Case_XML_005` | Desktop, XML, Negative, XML-005 |

The generator writes this for row `XML-003`:

```text
[TestClass]
public sealed partial class XmlValidationFeatureTests : global::TalosStep.MSTest.FeatureSuite
{
    [TestMethod]
    [Description("XML-003 - Reject an unexpected root")]
    [TestCategory("Desktop")]
    [TestCategory("XML")]
    [TestCategory("Negative")]
    [TestCategory("XML-003")]
    public System.Threading.Tasks.Task Case_XML_003() => RunCaseAsync("XmlValidation.feature", "XML-003");
}
```

The `TalosStep.MSTest` package runs the generator before the compiler, and only when a feature file changed. [Its page](docs/nuget/TalosStep.MSTest.md) lists the build properties and the error codes. The output depends only on the files. The same case ID in two files, or two names that map to the same method or class, stop the generator. A hand-written part of each class overrides `RunCaseAsync`, so `XmlValidationFeatureTests`, `ApplicationLifecycleFeatureTests` and `ScopedControlsFeatureTests` have separate step definitions. A repository test fails if any other test method carries a case ID.

#### Pipeline stages

The stages are injected into `FeaturePipeline`, so one can be replaced without touching the others.

| Stage | Type | What it does | What it rejects |
|---|---|---|---|
| Read | `FeatureSource.Load` | Reads strict UTF-8 | Invalid UTF-8 |
| Lex | `FeatureLexer` (`ILexer`) | One token per line. Cuts table cells, escapes and Doc Strings | A bad tag, an unterminated Doc String, a row without its closing pipe, a dialect other than `en` |
| Parse | `FeatureParser` (`IFeatureParser`) | Builds the immutable `FeatureSyntax` tree with every position | A second feature, a misplaced Background, Examples outside an outline, inconsistent table widths |
| Validate | `SyntaxValidator` (`ISyntaxValidator`) | Applies rules about meaning | A scenario without steps, an outline without Examples, blank or repeated column names |
| Expand | `CaseExpander` (`ICaseExpander`) | One `ScenarioCase` per scenario and example row, with Backgrounds and merged tags | A missing example column, a blank or repeated case ID |
| Resolve | `Bindings<T>.Bind` (`IStepBinder<T>`) | Chooses exactly one definition per step and converts arguments | An undefined or ambiguous step, an argument that cannot be converted |
| Execute | `StepExecution<T>.RunAsync` | Runs the callbacks in order, checking cancellation | Nothing |

</details>

<a id="ci"></a>

## Level 9. Run in CI with quality gates

Everything runs through one tool: `dotnet run --project tools/TalosStep.Build -c Release -- <mode>`. Each run writes to a new `artifacts/<timestamp>-<id>/` folder and returns a nonzero exit code on failure.

### Step 1: choose what to run

```powershell
dotnet run --project tools/TalosStep.Build -c Release -- test            # everything
dotnet run --project tools/TalosStep.Build -c Release -- test Smoke      # one category
dotnet run --project tools/TalosStep.Build -c Release -- test XML-003    # one case
dotnet run --project tools/TalosStep.Build -c Release -- core            # portable tests only, any OS
```

Every Gherkin tag and case ID is a category. The [test inventory](docs/test-inventory.json) fixes how many tests each must select, and an empty selection fails with exit code 8.

| Category | Tests | Category | Tests |
|---|---|---|---|
| `Smoke` | 1 | `Lifecycle` | 4 |
| `Negative` | 4 | `Registration` | 2 |
| `XML` | 5 | `Console` | 1 |
| `XML-001` to `XML-005` | 1 each | `Media` | 1 |
| `Proof` | 3 | `Recovery` | 5 |
| `Evidence`, `EVD-001` | 1 each | `Scoped`, `SCP-001` | 1 each |

There is no automatic retry. Rerun a failed case only after recording a known transient cause, and keep both run folders.

### Step 2: run in a pipeline

The repository has no pipeline definition. In the CI system you use, run one mode (`test`, `quality`, `all` or `release`) on a Windows agent, publish the TRX results and keep the reports and masked evidence even when a test fails:

1. Use an agent with an unlocked, disposable interactive session.
2. Install the approved SDK and the Windows media features.
3. Run `bootstrap` once on a trusted machine, review the lock files and commit them.
4. Set `TALOSSTEP_ISOLATED_AGENT` to 1 only on a disposable agent. For a release, set `BUILD_SOURCEVERSION` to the commit under test and `TALOSSTEP_REVIEWED_REVISION` to the revision that was reviewed.
5. Restrict artifact downloads and never run untrusted pull requests on a privileged interactive agent.

### Step 3: measure quality

```powershell
dotnet run --project tools/TalosStep.Build -c Release -- quality
```

`quality` adds coverage to the test run. Every production module must reach **covered = total** for lines, methods, blocks and branches; counts are compared exactly, never as percentages. The result is in `coverage-summary.json`, and each gap is listed with its file and line.

<a id="verify-all"></a>

### Step 4: verify everything on an isolated host

`all` adds packaging and a full mutation campaign. Use it only on an **isolated Windows test desktop** with no production applications, accounts or data, because the desktop suite sends real input and the campaign takes many hours.

```powershell
$env:TALOSSTEP_ISOLATED_AGENT = '1'
.\Verify.cmd all
$verificationExitCode = $LASTEXITCODE
Remove-Item Env:TALOSSTEP_ISOLATED_AGENT
if ($verificationExitCode -ne 0) { throw 'Inspect the run reports under artifacts.' }
```

### Step 5: publish a version to NuGet.org

[release.yml](.github/workflows/release.yml) publishes the six libraries and the project template when you push a tag. NuGet.org trusts that workflow file, so no API key is stored.

Set it up once:

1. On NuGet.org, open your user menu, then **Trusted Publishing**, and add a policy with repository owner `MarlonReis`, repository `Talos`, workflow file `release.yml` (the name only, without the folder) and environment `nuget`.
2. On GitHub, in **Settings > Environments**, create the `nuget` environment. Add yourself as a required reviewer to approve each release by hand.
3. In that environment, add the secret `NUGET_USER` with your NuGet.org profile name, not your email.

Then publish:

1. Merge the change into `main`. The tag sets the version, so `Directory.Build.props` does not need to change.
2. Start the Release workflow by hand on `main`. A manual run tests and packs, and publishes nothing.
3. Tag the commit on `main` with the version you want to publish and push the tag:

```powershell
git tag -a v0.3.0 -m "TalosStep 0.3.0"
git push origin v0.3.0
```

The run stops if the tag is not a version such as `v1.2.3` or `v1.2.3-preview.1`, if the commit is not on `main`, or if a test or the clean consumer fails. Add required reviewers to the `nuget` environment in the repository settings to approve each release by hand. A version on NuGet.org cannot be replaced, only unlisted. The workflow does not run the mutation campaign or the other gates of the `release` mode.

<details>
<summary>All build tool modes</summary>

| Mode | What it does | Needs Windows |
|---|---|---|
| `bootstrap` | Creates the lock files, restores, builds and audits | No |
| `audit` | Restores in locked mode and audits the dependencies | No |
| `core` | The portable suite only | No |
| `test [category]` | The portable suite, the Windows suite and the lifecycle checks. With a category, only the matching Windows tests run | The Windows suite, the lifecycle checks and a category do. Elsewhere only the portable suite runs |
| `quality` | `test` plus filtered discovery, an empty-selection check, the branch probes and the coverage gate | The full gate does. Elsewhere the gate covers the portable modules only |
| `pack` | Local packages and a clean consumer. Does not authorize publishing | Yes |
| `templates` | Local packages and one project for each combination of the template options, all compiled without warnings. On Windows it also lists their cases | No |
| `mutation [portable] [count]` | A mutation campaign. The default full scope needs `TALOSSTEP_ISOLATED_AGENT=1` | The full scope does. The portable scope runs on any system |
| `all` | Everything above, on an isolated host. Set `TALOSSTEP_BASH` to include script checks | Yes |
| `release` | `all` plus the release gates. Needs `TALOSSTEP_REVIEWED_REVISION` | Yes |

The [requirements map](docs/requirement-tests.json) links every acceptance ID to its tests, and each run reports missing evidence in `requirements.json`.

</details>

<details>
<summary>XML suite and proof tests in detail</summary>

Each XML filter is a separate run with its own `Windows/Windows.trx`, `test-counts.json`, log and evidence:

```powershell
dotnet run --project tools/TalosStep.Build -c Release -- test XML-001
dotnet run --project tools/TalosStep.Build -c Release -- test XML-002
dotnet run --project tools/TalosStep.Build -c Release -- test XML-003
dotnet run --project tools/TalosStep.Build -c Release -- test XML-004
dotnet run --project tools/TalosStep.Build -c Release -- test XML-005
dotnet run --project tools/TalosStep.Build -c Release -- test Proof
```

`XML-001` passes only when the screen reads `Accepted` and `XML validated`. `XML-002` to `XML-004` need `Rejected` and `Invalid XML`, and `XML-005` needs `Rejected` and `File not found`. Every case asserts `Clicks: 1`, then its required text, before checking that an unwanted message is absent. Inputs go to a unique temporary folder that the test removes.

`Proof` runs three tests that must each observe an expected failure: a wrong UI assertion with protected evidence, a dependency that never becomes ready and a failing post-exit command. Remove a finished run with `Remove-Item -Recurse -Force .\artifacts\<run-id>` after checking the path.

</details>

<details>
<summary>Coverage in detail</summary>

The production modules come from `production.json`, which classifies every project; the check fails if a project is missing or listed but absent. Lines, methods and blocks come from the native Microsoft collector. Branches come from Roslyn probes that instrument a temporary copy. The command behind it:

```powershell
dotnet run --project tests/TalosStep.Core.Tests -c Release --no-build -- `
  --results-directory artifacts/<run>/Core --report-trx --report-trx-filename Core.trx `
  --coverage --coverage-output-format xml --coverage-output Core.coverage.xml
```

| File in `artifacts/<run>/` | Content |
|---|---|
| `Core/Core.coverage.xml`, `Windows/Windows.coverage.xml` | Native coverage for lines, methods and blocks |
| `<module>.branches` | Every decision outcome the probes expect |
| `<module>.<process>.hits` | The outcomes that actually ran |
| `coverage-summary.json` | The consolidated result and the gaps |
| `Core/Core.trx`, `Windows/Windows.trx` | Test results. A skipped test fails the run |

Each entry in `metrics`:

```json
{ "module": "TalosStep.Core", "metric": "lines", "covered": 44, "total": 44, "missing": 0, "status": "Passed" }
```

`status` is `Passed`, `Failed` or `NotApplicable`. A gap is written as `file:line:offset:length:kind:outcome`:

```text
TalosStep.Core: src/TalosStep.Core/Execution.cs:39:1903:169:if:True
```

That one says the `True` outcome of an `if` on line 39 never ran. Compare the expected and actual lists:

```powershell
$run = 'artifacts/<run>'
Compare-Object (Get-Content "$run/TalosStep.Core.branches") (Get-Content "$run/TalosStep.Core.*.hits" | Sort-Object -Unique) |
  Where-Object SideIndicator -eq '<='
```

Add a test that takes the missing path. Never lower a total or delete code to close a gap. Check the probe build alone with `dotnet run --project tools/TalosStep.Mutation -c Release -- self-check artifacts/probe-check`.

| Refusal | Message |
|---|---|
| `COV001` | Coverage report is missing. |
| `COV002` | Coverage report is older than the run. |
| `COV003` | Coverage report is not valid XML. |
| `COV004` | Coverage report has no modules. |
| `COV005` | Run start marker is missing. |
| `COV006` | Missing module. Listed in `gaps`, with the module name. |

</details>

<a id="mutation"></a>

<details>
<summary>Mutation testing in detail</summary>

Coverage shows that a test ran a line, not that it would notice a wrong result there. Mutation testing changes the production code in one small way and expects at least one test to fail. A change that no test notices is a **survivor**.

The sample rule below accepts an attempt number only when it is greater than zero:

```cs
public static bool Accept(int attemptNumber) => attemptNumber > 0;
```

`ReplaceOperator` turns `>` into `>=`, which accepts zero. If the tests only check 1 and -1, the mutant survives. This check kills it:

```cs
Assert.IsFalse(Rule.Accept(0));   // RejectsZero
```

Try it with the demo, which writes `boundary-demo.json`:

```powershell
dotnet run --project tools/TalosStep.Mutation -c Release -- demo artifacts/boundary
```

Run a campaign after `dotnet build TalosStep.slnx -c Release --no-restore`, in a fresh folder each time:

```powershell
# Portable modules only (TalosStep.Core, TalosStep.Gherkin and TalosStep.MSTest). Runs the portable suite and needs no desktop.
dotnet run --project tools/TalosStep.Build -c Release -- mutation portable

# Every module. Runs the desktop suite too, so use an isolated, disposable Windows agent only.
$env:TALOSSTEP_ISOLATED_AGENT = '1'
dotnet run --project tools/TalosStep.Build -c Release -- mutation

# Lower level, with the catalog comparison and a saved, resumable progress file
dotnet tools/TalosStep.Mutation/bin/Release/net10.0/TalosStep.Mutation.dll campaign artifacts/mutation --scope portable --previous <earlier mutants.json> --justification docs/mutation-catalog.md
dotnet tools/TalosStep.Mutation/bin/Release/net10.0/TalosStep.Mutation.dll campaign artifacts/mutation --scope portable --resume
```

`tools/TalosStep.Mutation` discovers the mutable places in every production module, writes `mutants.json` before any test runs, builds each mutant in a throwaway copy with a 12-minute limit and reports in `mutation-summary.json`. A number after the folder limits the campaign, and a limited campaign always fails the gate. `--resume` continues from `progress.json`.

| Operator | Change |
|---|---|
| `ReplaceOperator` | A comparison, equality, logical or arithmetic operator is swapped |
| `NegateCondition` | The condition of an `if` is negated |
| `FlipBoolean` | `true` becomes `false` and the reverse |
| `ChangeConstant` | A small integer in a comparison or argument changes |
| `DefaultReturn` | A returned value-type expression becomes `default` |
| `RemoveCall` | A void call to an observable method is removed |

| State | Meaning |
|---|---|
| `Killed` | A test fails on the mutant, repeatably, and the original still passes. Only this counts |
| `Survived` | All tests passed on the mutant |
| `NoCoverage` | The changed line or binary never ran |
| `Timeout` | The run hit its limit |
| `Invalid` | The mutant did not compile |
| `InfrastructureError` | The runs cannot be compared |
| `EquivalentSuspected` | The rebuilt binary is identical. Needs review and blocks approval |

The gate passes only when every generated mutant ran and was `Killed`. To fix a survivor, read `sourceFile`, `line` and `alteration` in the summary, write a test against the original that fails with the alteration, and run a new campaign. The catalog (version 4, 924 mutants, 256 portable) is described in [docs/mutation-catalog.md](docs/mutation-catalog.md).

To read the results in the [Stryker dashboard](https://dashboard.stryker-mutator.io), convert a complete summary to the public mutation testing report schema with `dotnet tools/TalosStep.Mutation/bin/Release/net10.0/TalosStep.Mutation.dll dashboard mutation-report.json mutation-summary.json`. Only the format changes. The schema counts a timeout as detected, so the dashboard score can be higher than this gate. The [Mutation workflow](.github/workflows/mutation.yml) sends the report for `main` when the `STRYKER_DASHBOARD_API_KEY` secret exists.

</details>

### Quality status

| Target | Status |
|---|---|
| 100% of lines, methods, blocks and branches in every production module | Met in the `quality` run of the [validation record](docs/validation.md) |
| 100% of applicable requirements | Evidence for 37 rows from one `quality` run and T15 from a `pack` run. Human review pending |
| 100% of mutants killed | Pending. A quick check on macOS saw 714 of 923 killed, including all 256 portable ones. The rest need Windows, and only the full campaign there counts as the score |

<a id="cases"></a>

## Eight use cases

Complete recipes that combine the levels. Each one gives the command that runs its tests from the repository root and an illustrative snippet. Replace the `C:\QA\...` paths with absolute paths in a private test folder and use disposable data only.

[UC01](#uc01) · [UC02](#uc02) · [UC03](#uc03) · [UC04](#uc04) · [UC05](#uc05) · [UC06](#uc06) · [UC07](#uc07) · [UC08](#uc08)

<a id="uc01"></a>

### UC01. Prepare a service before opening the application

**Level 7. Run:** `dotnet run --project tools/TalosStep.Build -c Release -- test Lifecycle`

Seed a synthetic company, start the server, wait for its `Test Server` window, launch the validator once, then export the summary and clean the data.

```csharp
using System;
using TalosStep.Lifecycle;

var plan = ApplicationLifecycle.Configure()
    .BeforeLaunch(setup => setup
        .Run(@"C:\QA\Prepare.exe", "--company", "Demo Company")
        .Start(@"C:\QA\Server.exe")
        .WaitForWindow("Test Server", TimeSpan.FromSeconds(30)))
    .AfterExit(teardown => teardown
        .Run(@"C:\QA\Export.exe", "--summary")
        .Run(@"C:\QA\Cleanup.exe"))
    .Build();

await plan.RunAsync(@"C:\QA\PayrollDemo.exe",
    onEvent: entry => Console.WriteLine(entry));
```

Look for the `Before`, `Application`, `After` and `Cleanup` events. If setup exits with 7, expect `CommandFailed` with no launch and no after-exit command.

<a id="uc02"></a>

### UC02. Choose a delay or a readiness signal

**Level 7. Run:** `dotnet run --project tools/TalosStep.Build -c Release -- test Lifecycle`

When the helper's window is the signal, use the rule from UC01. For a fixed delay:

```csharp
var setupPlan = ApplicationLifecycle.Configure()
    .BeforeLaunch(setup => setup
        .Start(@"C:\QA\Server.exe")
        .WaitFor(TimeSpan.FromSeconds(5)))
    .Build();
```

For a resource you own, use `setup.WaitUntil(() => File.Exists(markerPath), TimeSpan.FromSeconds(30))`. A fixed delay only proves that the helper stayed alive. Stop the helper early or withhold the marker to see `DependencyExited` or `DependencyTimeout`.

<a id="uc03"></a>

### UC03. Validate an XML document

**Levels 2 and 3. Run:** `dotnet run --project tools/TalosStep.Build -c Release -- test XML-001`

```csharp
using System;
using TalosStep;

var suite = Talos.Configure()
    .Application(@"C:\QA\PayrollDemo.exe")
    .MainWindow("XML Validator")
    .StepTimeout(TimeSpan.FromSeconds(10))
    .Evidence(e => e.ScreenshotOnFailure().VideoOnFailure())
    .Build();

await suite.Scenario("XML-001", "Accept a valid XML document")
    .Given("I have a valid XML document",
        ui => ui.Fill("#XmlPath", @"C:\QA\valid.xml"))
    .When("I validate the file", ui => ui.Click("#Validate"))
    .Then("the document is accepted", ui => ui.ShouldDisplay("Accepted"))
    .And("I see a success message", ui => ui.ShouldDisplay("XML validated"))
    .RunAsync();
```

The same case as one chain:

```csharp
await Talos.Application(@"C:\QA\PayrollDemo.exe")
    .Window("XML Validator")
    .Fill("#XmlPath", @"C:\QA\valid.xml")
    .Click("#Validate")
    .ShouldDisplay("Accepted")
    .ShouldDisplay("XML validated")
    .RunAsync();
```

Expect one click and a passing attempt. If the wrong window appears, check the process and the readiness signal before changing selectors.

<a id="uc04"></a>

### UC04. Distinguish invalid XML from a missing file

**Level 8. Run:** `dotnet run --project tools/TalosStep.Build -c Release -- test Negative`

Each of the four negative cases gets a fresh session and a private input folder. Write the XML of each row without repairing it, and for XML-005 delete only the selected copy.

```gherkin
# language: en
Feature: Missing input
  Scenario: Detect a deleted document
    Given I have selected a valid XML file
    And the selected file has been deleted
    When I validate the file
    Then I see a file not found message
    But I do not see an invalid XML message
```

This excerpt illustrates the existing case; do not add another discoverable copy. Expect four passing tests.

<a id="uc05"></a>

### UC05. Save the correct panel in an existing window

**Level 5. Run:** `dotnet run --project tools/TalosStep.Build -c Release -- test Registration`

`PayrollDemo.exe --registration` has two `Save` buttons. Attach, scope the click to `Address`, confirm the dialog and check the message.

```csharp
await Talos.AttachToWindow("Registration")
    .Within("Address", panel => panel.Click("Save"))
    .InDialog("Confirmation", dialog => dialog.Click("Yes"))
    .ShouldDisplay("Address saved")
    .RunAsync();
```

The attached application stays open after the test.

<a id="uc06"></a>

### UC06. Verify a console utility

**Level 7. Run:** `dotnet run --project tools/TalosStep.Build -c Release -- test Console`

The lifecycle check executable doubles as a console helper. This probe expects exit code 7:

```powershell
$helper = (Resolve-Path '.\tests\TalosStep.Lifecycle.Checks\bin\Release\net10.0-windows\TalosStep.Lifecycle.Checks.exe').Path
& $helper exit 7
$actual = $LASTEXITCODE
if ($actual -ne 7) { throw "Expected 7, observed $actual." }
```

To assert on output, use `Talos.Console`. With `helper` set to that path, the `flood` mode writes to both streams and exits with 7:

```csharp
var output = await Talos.Console(helper).Arguments("flood")
    .ExpectExitCode(7).Limit(256)
    .OutputContains("OOO").ErrorContains("EEE")
    .RunAsync();
if (!output.Truncated) throw new InvalidOperationException("Expected bounded output.");
```

The limit applies to each stream, from 1 to 16777216 characters. Never write captured text into a public log.

<a id="uc07"></a>

### UC07. Diagnose a failed assertion with visual evidence

**Level 6. Run:** `dotnet run --project tools/TalosStep.Build -c Release -- test Media`

Enable `ScreenshotOnFailure()` and `VideoOnFailure()` on the UC03 suite and expect the wrong message on purpose in a separate run. Match the failure, the PNG and the MP4 to the same attempt, then restore the assertion.

```gherkin
# language: en
Feature: Protected failure evidence
  Scenario: Inspect a failed validation
    Given recording is enabled for failed attempts
    When the expected status differs from the actual status
    Then the assertion is the primary failure
    And the evidence belongs to the same attempt
```

If the encoder fails too, the assertion stays the failure and the media problem is reported separately.

<a id="uc08"></a>

### UC08. Select the right tests in continuous integration

**Level 9. Run:** `dotnet run --project tools/TalosStep.Build -c Release -- test XML`

Discover the five XML cases, run `Smoke` (one case) and `Negative` (four cases) in independent jobs and compare the IDs with the TRX files.

```gherkin
# language: en
Feature: Test selection
  Scenario: Reject an empty category
    Given the XML suite has five cases
    When the selected category matches no case
    Then the job fails with an empty selection diagnostic
```

An empty selection, a failed assertion and a missing required artifact fail the job.

<a id="troubleshooting"></a>

## Troubleshooting

| Symptom | Likely cause | Fix |
|---|---|---|
| Missing file before launch | A relative path, or the file moved | Use absolute paths for the target and every command |
| The window test cannot interact | The desktop is locked or shared | Use a dedicated unlocked session and do not touch it during the run |
| `TimeoutException` on a check | The text never appeared, or the selector is wrong | Check the exact name or `#AutomationId`, and the evidence of the attempt |
| `AmbiguousElement` | Two controls matched | Add `Within`, `InDialog` or a stable AutomationId |
| `DispatchException` | An input was sent and its outcome is unknown | Do not repeat it. Check the effect with a read-only step |
| `InfrastructureException` after a hang | The automation worker was quarantined | Recycle the test worker |
| `CommandFailed` | A setup helper returned a nonzero code | Check the phase, the order and the arguments |
| `DependencyExited` | The helper closed early | Check its exit code and launch the long-lived executable directly |
| `DependencyTimeout` | The title differs or readiness was never reached | Check the process, the title, the session and the readiness rule |
| `EvidenceUnavailable: not enough disk space` | Less than 32 MB (screenshots) or 256 MB (video) free | Free space or point `Directory` elsewhere |
| `EvidenceUnavailable: invalid recording` | The MP4 could not be reopened or decoded | Check codec support. `video.state` is `Unavailable` |
| `EvidenceUnavailable: invalid capture target` | The window is minimized, hidden, closed or in another session | Keep the window restored in the test session |
| `EvidenceUnavailable: window geometry changed` | The window moved during a read | Keep the window still while recording |
| `EvidenceUnavailable: protected element missing` | A `Mask` ID is not in the window | Fix the AutomationId |
| Empty selection (exit code 8) | No case matched the category | Compare the discovered IDs with the filter |

<a id="reference"></a>

## Reference

### Fluent API

| Context | Methods |
|---|---|
| Builder | `Talos.Configure(path?)`, `Application`, `MainWindow`, `ReadyWhen`, `OpenTimeout`, `StepTimeout`, `AttemptTimeout`, `PollEvery`, `Evidence`, `Build` |
| Builder services | `WithLifecycle(plan)`, `WithTimeProvider(clock)`, `WithWaitStrategy(strategy)`, `WithSessions(factory)` for an in-memory application, `WithExecutor(executor)` for contract tests |
| Direct | `suite.Direct(caseId, attempt)`. IDs have 1 to 100 safe characters and start with an ASCII letter or digit |
| BDD | `suite.Scenario(id, title).Given(...).When(...).Then(...)`, with `And` and `But`. Only `Then` exposes execution |
| Generated cases | `suite.BusinessCase(id)` with `Act(origin, action)`, `Arrange(origin, callback)` and `Check(origin, assertion)` |
| Actions | `Fill`, `Click`, `Select`, `SetChecked`, `Scroll` |
| Checks | `ShouldDisplay`, `ShouldNotDisplay`, `ShouldHaveValue`, `ShouldBeEnabled` |
| Scopes | `Within(panel, ...)`, `InDialog(title, ...)`, `SwitchToWindow(window)` |
| Evidence | `ScreenshotOnFailure`, `VideoOnFailure`, `AlwaysRecordVideo`, `DisableVideo`, `Mask`, `Directory`, `FramesPerSecond`, `QueueCapacity`, `FinalizeWithin`, `Required`, and `CaptureScreenshot` in a plan |
| Execution | `RunAsync(token)` throws on failure, `TryRunAsync(token)` returns `RunResult` |
| Console | `Talos.Console(path).Arguments(...).Limit(n).ExpectExitCode(c).OutputContains(text).ErrorContains(text).RunAsync(token)` returns `ConsoleResult` |
| Shortcuts | `Talos.Application(path).Window(title)`, `Talos.Window(title)`, `Talos.AttachToWindow(title)`, `Arguments(...)` |

The exact public surface, with parameter names, is [docs/fluent-api.txt](docs/fluent-api.txt). A test keeps it in step with the code.

### Architecture

| Module | Target | Responsibility |
|---|---|---|
| `TalosStep.Core` | `net10.0` | Attempt identity, commands, results, time limits, the polling engine and the portable `PlanRunner`. No Windows types and no package references |
| `TalosStep.Gherkin` | `net10.0` | Reads English feature files and binds steps. Starts nothing |
| `TalosStep.Lifecycle` | `net10.0` | Owns processes: setup, readiness, launch, shutdown and cleanup |
| `TalosStep` | `net10.0` | Composition root: the fluent `Talos` entry point, settings and evidence. Finds the desktop backend of the system |
| `TalosStep.Windows` | `net10.0-windows10.0.19041.0` | The Windows desktop backend: the UI Automation driver, window capture and the MP4 recorder |
| `TalosStep.MSTest` | `net10.0` | Creates the MSTest cases of feature files at build time and attaches evidence. The only package that depends on `MSTest.TestFramework` |
| `TalosStep.Templates` | template | The `dotnet new talosstep-uitest` project. It has no assembly |

```mermaid
flowchart LR
  W["TalosStep.Windows<br/>Windows desktop backend"] --> A["TalosStep<br/>fluent API, settings and evidence"]
  A --> B["TalosStep.Core"]
  A --> C["TalosStep.Gherkin"]
  A --> D["TalosStep.Lifecycle"]
  M["TalosStep.MSTest<br/>MSTest cases and evidence"] --> B
  M --> C
```

`TalosStep` never references a backend. On Windows it finds `TalosStep.WindowsBackend` in the `TalosStep.Windows` assembly by name; on other systems, or without that package, `Build()` explains how to run plans through `WithSessions` or `WithExecutor` instead.

`Core`, `Gherkin` and `Lifecycle` do not reference each other. The core receives a driver, an executor and a `TimeProvider` from outside, so tests supply deterministic fakes. Every run is identified by an `AttemptId` (run ID, case ID and attempt number, written `run/case/attempt-NN`), which rejects unsafe values before any process starts; see [AttemptIdentity.feature](tests/TalosStep.Core.Tests/Features/AttemptIdentity.feature).

**Use the libraries in your project.** Reference `src/TalosStep.Windows/TalosStep.Windows.csproj` for desktop tests (`net10.0-windows10.0.19041.0` with WPF), `src/TalosStep/TalosStep.csproj` for plans against your own sessions on any system (`net10.0`), `src/TalosStep.Lifecycle/TalosStep.Lifecycle.csproj` for lifecycle only (`net10.0`) or `src/TalosStep.Gherkin/TalosStep.Gherkin.csproj` for parsing only (`net10.0`). The `pack` mode produces local packages if you prefer them.

| Folder | Contents |
|---|---|
| `src/` | The six libraries and the project template |
| `examples/` | `TalosStep.PayrollDemo` (WPF test target), `TalosStep.Consumer` (end-to-end sample) and optional shell scripts |
| `support/` | Business feature files compiled into MSTest cases |
| `tests/` | Portable tests, Windows tests and the `TalosStep.Lifecycle.Checks` executable |
| `tools/` | `TalosStep.Build` (entry point), `TalosStep.Generator`, `TalosStep.Quality` and `TalosStep.Mutation` |
| `docs/` | Design, validation and acceptance records |
| `artifacts/` | Run output. Ignored by Git |

<a id="maintenance"></a>

## Maintenance

### Contributing

- Keep the framework, diagnostics, tests, Gherkin and documentation in English. Preserve exact Unicode selectors, application values and external file names.
- Dependencies are limited to built-in .NET and Windows functionality and official Microsoft components listed in `docs/dependencies.json`.
- **New action:** separate lookup from dispatch and prove that a delayed result does not repeat the input.
- **New assertion:** expose a read-only operation and test success, timeout and a stale control.
- **New Gherkin step:** add one typed binding and test both missing and ambiguous definitions.
- **Public API change:** update [docs/fluent-api.txt](docs/fluent-api.txt).
- **This README:** a test parses every `gherkin` block and compiles every `csharp` block, and the build checks the logo, the eight use cases and every internal link. Short `cs` snippets are illustrations and are not compiled. Keep the number of `csharp` and `gherkin` blocks in step with `DocumentationTests`.
- **Upgrading an earlier preview:** update project references, imports, package IDs, scripts and the `TALOSSTEP_ATTEMPT_ID` key together, then rebuild consumers and rerun the checks.

### Documentation

| Document | Contents |
|---|---|
| [docs/architecture.md](docs/architecture.md) | Design decisions and how each principle is verified |
| [docs/naming.md](docs/naming.md) | Naming rules, configuration keys and the public API inventory |
| [docs/validation.md](docs/validation.md) | Results of the last measured runs |
| [docs/acceptance.md](docs/acceptance.md) | Acceptance matrix and pending items |
| [docs/requirement-tests.json](docs/requirement-tests.json) | Map from acceptance IDs to tests |
| [docs/test-inventory.json](docs/test-inventory.json) | Expected test counts per suite and category |
| [docs/mutation-catalog.md](docs/mutation-catalog.md) | Mutation operators and catalog history |
| [docs/prompt-09-report.md](docs/prompt-09-report.md) | Record of the latest change set |

### Known limitations

- The last measured revision was built and tested on one shared Windows workstation. The current revision has not been run on Windows yet.
- The desktop suite runs only on Windows. The Portable workflow builds every project and runs the portable suite on Ubuntu and macOS.
- Off Windows, the coverage gate covers `TalosStep.Core`, `TalosStep.Gherkin` and `TalosStep.MSTest` only. `TalosStep` and `TalosStep.Lifecycle` are still measured by the Windows suite.
- The official mutation campaign has not run over the framework, so there is no mutation score. See the macOS check in the [validation record](docs/validation.md).
- UI tests drive the real desktop. Input from another program or person can corrupt a run. Use a dedicated session.
- Native providers can hang or reject PrintWindow, and no separate provider-host process is included, so a stalled provider can require restarting the agent.
- Shell scripts are untested until you run the optional check with an authorized interpreter.
- Automatic retries and full Gherkin conformance certification are outside the verified scope.

### References

[NuGet signature verification](https://learn.microsoft.com/dotnet/core/tools/dotnet-nuget-verify) · [MTP execution](https://learn.microsoft.com/dotnet/core/testing/microsoft-testing-platform-run-and-debug) · [MSTest SDK](https://learn.microsoft.com/en-us/dotnet/core/testing/unit-testing-mstest-sdk) · [Microsoft coverage options](https://learn.microsoft.com/en-us/dotnet/core/testing/microsoft-testing-platform-code-coverage) · [Windows UI Automation](https://learn.microsoft.com/en-us/windows/win32/winauto/uiauto-uiautomationoverview) · [Gherkin syntax](https://cucumber.io/docs/gherkin/reference/)
