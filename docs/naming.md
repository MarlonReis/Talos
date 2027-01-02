# TalosStep language and naming conventions

Use English for every framework-owned name and message, from private fields to package metadata. Apply the same policy to source files, test data created for the demo, code generators, CI steps, XML documentation, error codes, exceptions, log templates, CLI help and reports. The API names below are design contracts for the steps that implement them.

| Element | Convention | Example |
|---|---|---|
| Solution and root namespace | PascalCase | `TalosStep.slnx`, `TalosStep` |
| Project and namespace | Group by responsibility | `TalosStep.Lifecycle` |
| Types, members and events | PascalCase | `LifecycleEvent`, `BeforeLaunch` |
| Interfaces | I followed by a role | `IAssertions` |
| Local variables and parameters | camelCase | `applicationPath`, `cancellationToken` |
| Private fields, including `static` and `const` | _camelCase | `_attemptTimeout`, `_pollInterval` |
| Asynchronous operations | Async suffix | `RunAsync` |
| Configuration | camelCase keys in `talosstep.json`. Durations end with `Ms` and hold milliseconds | `stepTimeoutMs` |
| Environment variables | TALOSSTEP_ prefix | `TALOSSTEP_ATTEMPT_ID`, `TALOSSTEP_EVENTS_PIPE` |
| Tests | `Operation_Condition_ExpectedBehavior`. Applied to the attempt identity and package audit tests. Other suites keep sentence names that the [requirement map](requirement-tests.json) refers to | `Create_WithZeroAttemptNumber_ThrowsArgumentOutOfRangeException` |
| Feature files | English names and language declaration | `XmlValidation.feature`, `# language: en` |

## Fluent vocabulary

| Responsibility | Method names |
|---|---|
| Configure a suite | `Talos.Configure`, `Talos.Application`, `Application`, `MainWindow`, `StepTimeout`, `Evidence`, `WithLifecycle`, `Build` |
| Scope a target | `Talos.Window`, `Talos.AttachToWindow`, `Within`, `InDialog`, `SwitchToWindow` |
| Structure and run a scenario | `Scenario`, `Given`, `When`, `Then`, `And`, `But`, `RunAsync` |
| Interact with controls | `Fill`, `Click`, `Select`, `SetChecked`, `Scroll` |
| Check outcomes | `ShouldDisplay`, `ShouldNotDisplay`, `ShouldBeEnabled`, `ShouldHaveValue` |
| Capture evidence | `CaptureScreenshot`, `ScreenshotOnFailure`, `VideoOnFailure`, `AlwaysRecordVideo`, `DisableVideo` |
| Configure the lifecycle | `ApplicationLifecycle.Configure`, `BeforeLaunch`, `AfterExit`, `UseBash`, `Timeouts`, `Build`, `RunAsync` |
| Run commands and wait | `Run`, `Start`, `WaitFor`, `WaitForWindow`, `WaitUntil` |
| Follow a run | `IRunObserver`, `Observe`, `RunEvent`, `RunEventKind`, `PhaseEvent`, `PlanRunner.Observer`, `LifecycleCause.Of` |
| Write a feature and its code | `FeatureTest`, `Steps`, `FeatureSteps`, `Given`, `When`, `Then`, `GivenEachRow`, `WhenEachRow`, `ThenEachRow`, `StepValue`, `StepRow`, `IScreen` |
| Configure a project once | `TalosSetup`, `Configure`, `OutsideWindows` |
| Connect to MSTest | `FeatureSuite`, `RunCaseAsync`, `Load`, `MsTestEvidence.Attach` |

## Build and template names

MSBuild properties and items of `TalosStep.MSTest` start with `TalosStep`: `TalosStepGenerateSuites`, `TalosStepEnableDefaultFeatures`, `TalosStepCopyFeatures`, `TalosStepSuiteNamespace`, `TalosStepSuiteBaseType`, `TalosStepSuiteFile`, `TalosStepPairedSuiteFile`, `TalosStepGeneratorPath` and the item `TalosStepFeature`. Build errors use `TALOSSTEP` and three digits. The template is `talosstep-uitest`, and its options are `application`, `windowTitle`, `screenshotOnFailure`, `videoOnFailure`, `sampleFeature` and `lifecycle`.

## Public API inventory

[`fluent-api.txt`](fluent-api.txt) is the inventory of the public fluent surface. Each line is `Type.Method(parameterNames)` with parameter names, so a rename of a named argument is a breaking change too. It lists 116 signatures across 21 types: `Talos`, `FeatureSteps`, `SuiteBuilder`, `Suite`, `EvidenceBuilder`, `BusinessPlan`, `ConsolePlan`, the staged interfaces (`IActions`, `IChecks`, `IExecutable`, `IScenarioStart`, `IGiven`, `IWhen`, `IThen`) and the lifecycle builders (`ApplicationLifecycle`, `LifecycleBuilder`, `SetupBuilder`, `ReadinessBuilder`, `TeardownBuilder`).

`CheckNamedArgumentsAndStagedContracts` compares the compiled public surface with this file and fails on any difference. To change the API on purpose, edit the code and this file in the same change and describe the break for consumers. Do not add aliases.

## User data and language

The sample application is `PayrollDemo.exe`. Use the window title `XML Validator`, the field label `XML file`, the action `Validate`, the statuses `Accepted` and `Rejected`, and the messages `XML validated`, `Invalid XML` and `File not found`.

Treat actual application titles, accessible names, file paths, XML values and consumer-provided text as data. Preserve the original Unicode values. Apply configured redaction when recording evidence. Keep library diagnostics in English and retain native exceptions as inner causes. Use invariant representations for serialized timestamps and numbers. Test English text and localized inputs under both en-US and pt-BR cultures.

## Migration

Update declarations and all consumers together, including named arguments, script variables, test fixtures, paths, generated code, sample configuration and package references. Keep a public API inventory in the repository. Reject accidental changes and bilingual aliases. Document intentional breaking changes for consumers.

## Brand assets

Use `TalosStep` as the project and namespace root, `Talos` as the fluent entry point and `TALOSSTEP_` as the environment prefix. Keep the original transparent logo at `docs/assets/talosstep-logo.png`. The root `README.md` is the primary user guide. Preserve the image proportions and use English alternative text. Never embed a workstation path.
