![TalosStep](https://raw.githubusercontent.com/MarlonReis/Talos/main/docs/assets/talosstep-logo.png)

# TalosStep.Templates

**Every step verified.** A `dotnet new` template that creates an MSTest project to test a Windows application with [TalosStep](https://www.nuget.org/packages/TalosStep.Windows) and feature files.

## Install and create

```powershell
dotnet new install TalosStep.Templates
dotnet new talosstep-uitest -n MyApp.UITests --application "C:\QA\MyApp.exe" --windowTitle "My application"
dotnet build MyApp.UITests
```

## Options

| Option | Default | Meaning |
|---|---|---|
| `-n`, `--name` | the folder name | The project and its namespace |
| `--application` | a placeholder | The absolute path of the `.exe` file to test |
| `--windowTitle` | a placeholder | The exact title of the main window |
| `--screenshotOnFailure` | `true` | Keeps a picture of the window when a case fails |
| `--videoOnFailure` | `false` | Keeps a video of the window when a case fails |
| `--sampleFeature` | `true` | Adds a feature file with two scenarios |
| `--lifecycle` | `false` | Adds a place for commands that run before the application starts and after it exits |

## What you get

| File | Contents |
|---|---|
| `talosstep.json` | The settings. It is copied next to the test program |
| `DesktopSuite.cs` | Runs every case and attaches its evidence |
| `StepDefinitions.cs` | Connects the sentences to the application |
| `Features/MainWindow.feature` | The sample feature |
| `ApplicationSetup.cs` | The lifecycle, when you ask for it |

The project targets `net10.0-windows10.0.19041.0`. It pins the version of TalosStep that was published with the template, and [TalosStep.MSTest](https://www.nuget.org/packages/TalosStep.MSTest) turns every scenario into a test case.

## Learn more

- [User guide](https://github.com/MarlonReis/Talos#readme)
- [Issues](https://github.com/MarlonReis/Talos/issues)
