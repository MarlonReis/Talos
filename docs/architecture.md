# TalosStep architecture

The portable core owns attempt identity, commands, polling and result contracts. Gherkin only parses and binds business steps. Neither references Windows. TalosStep is the portable composition root: the fluent entry point, settings and evidence, on `net10.0`. TalosStep.Windows is the desktop backend for Windows. It combines the lifecycle, an MTA automation worker and window capture, and TalosStep finds it by name only on Windows. TalosStep.MSTest connects feature files and evidence to MSTest. It is the only package that depends on the test framework, and it carries the generator, which is a build tool and not a runtime dependency. TalosStep.Templates is a project template without an assembly. Both test projects use the Microsoft test runner. The consumer exercises the project or isolated local packages.

| Principle | Design decision | Verification |
|---|---|---|
| Single responsibility | Separate process planning, dispatch, frame storage and syntax expansion | Contract and fixture tests |
| Open/closed | Implement a new probe or step binding without modifying the polling engine | Delayed fake and new binding |
| Liskov substitution | A successful dispatch is terminal for both test doubles and Windows | One click per successful invocation |
| Interface segregation | Assertions cannot issue input commands | Negative compilation tests |
| Dependency inversion | Portable polling uses an injected driver and TimeProvider | In-memory driver and deterministic deadlines |

The inherited preview validated paths and supported ordered setup and teardown. Its synchronous-only readiness checks, detached cancellation of callbacks, unbounded waits on external providers and discarded helper output required review. A callback must cooperate with cancellation. A provider that never returns can still require recycling the isolated Windows agent. A launched child that delegates to an unrelated process requires a separate ownership policy.

The execution identity uses run, case and attempt. A child process receives a per-execution hexadecimal token. Artifacts link the structured attempt to PID, phase and time. Consumers must treat recordings as restricted information even after masking.

## Plan execution

The fluent types only build a plan in memory. `RunAsync` hands the plan to an `IPlanExecutor`. Two executors exist. `WindowsExecutor` drives the desktop and writes evidence. `PlanRunner` is portable. It opens an `IUiSession` through an `IUiSessionFactory`, runs the commands in order with the limits of a `RunLimits`, and returns the ordered events and one status.

| Principle | Decision in this step | Verification |
|---|---|---|
| Single responsibility | `RunLimits` holds time limits, `PollingEngine` repeats one command, `PlanRunner` orders steps and deadlines, `OutcomeMap` turns the first failure into a status | One test class for each of them |
| Open/closed | A new pause policy implements `IWaitStrategy`. The engine and both executors are not edited | A strategy defined inside a test changes every pause |
| Liskov substitution | `PlanRunner` and `WindowsExecutor` are interchangeable behind `IPlanExecutor` and report the same status for the same failure | Both use `OutcomeMap`. The fluent API runs on either executor |
| Interface segregation | A session only answers queries and can be released. A factory only opens it. A strategy only returns a pause | The in-memory adapters are about 30 lines |
| Dependency inversion | The runner takes the sessions, the limits, the clock and the strategy from outside. It never touches Windows | The runner tests need no desktop and move time by hand |

## Desktop backends

`TalosStep` targets `net10.0` and never references a backend, so it builds, runs and is measured on Windows, Linux and macOS. `DesktopBackends.Resolve` looks up `TalosStep.WindowsBackend, TalosStep.Windows` by name, and only on Windows. Without a backend, `Build()` fails with a message that names `WithSessions` and `WithExecutor`, which run the same plans through `PlanRunner`. The system test and the type lookup are arguments of an internal overload, so every branch is tested on every system.

| Principle | Decision | Verification |
|---|---|---|
| Dependency inversion | The portable library depends on `IDesktopBackend`. The Windows package implements it | The portable suite resolves a fake backend; the Windows suite resolves the real one |
| Open/closed | A backend for another system is a new package with its own `IDesktopBackend`. The portable library and the fluent API are not edited | Only `DesktopBackends.Resolve` names a backend |

The first failure of an attempt is the cause. Later failures, for example while releasing the session, are warnings. A step gets the smaller of its own limit and the time left in the attempt, and a step that would finish exactly at its limit counts as timed out. An action that may already have been sent is never sent again, and a plan is never repeated automatically.

## Process lifecycle

`ApplicationLifecycle` decides the order of an attempt: setup, application, after-exit commands, release of dependencies. Each job inside that order has its own type.

| Principle | Decision in this step | Verification |
|---|---|---|
| Single responsibility | `LaunchValidator` checks files, `ProcessLauncher` starts and takes ownership, `Readiness` waits, `ProcessTerminator` closes, `ErrorLedger` keeps errors, `ProcessIdentity` proves who a process is | One test group for each type in `LifecycleOwnershipTests` |
| Open/closed | A readiness rule is a `SetupStep` kind and a way to end or await a process is a delegate, so a new rule or a new shutdown does not edit the orchestrator | Tests replace how a process is ended and awaited to reproduce shutdown races |
| Liskov substitution | A dependency, a setup command and the application all start through one launcher and are ended through one terminator, and they report events in the same shape | The same identity and token checks run on all three |
| Interface segregation | The orchestrator needs four small things: validate, start, wait and stop. None of them sees the others | Each can be tested with the real helper executable alone |
| Dependency inversion | The time limits, the way to end a process and the way to confirm an exit are given to the lifecycle, not read from the system | `ConfirmExit`, `Terminate` and `WaitForExit` are replaced in tests |

A process is closed by force only when its id and creation time match what was recorded when it started. The application of `AttachToWindow` and processes of other owners are never started or ended by this type. A plan cannot run the same application twice at the same time.

## Events while a test runs

`RunResult.Steps` exists only at the end. An `IRunObserver` sees the same steps while they run, and an editor can show them live. Both executors report through one `RunNotifier`, so the order and the data are the same: `AttemptStarted`, then `StepStarted` and `StepFinished` for each step, `Lifecycle` for each change around the application, and `AttemptFinished`. Without an observer the notifier creates nothing.

An observer only watches. The executor adds each event to a queue of 256 entries and goes on, and a background task calls the observer. A full queue drops the event, and an exception in the observer is ignored. Both are counted, and the next event has the number. The attempt never waits for the delivery, so the result can be ready before the last event was read.

`EventSender` is the observer of a suite when the environment variable `TALOSSTEP_EVENTS_PIPE` has the name of a pipe. It writes one JSON object on each line to a named pipe of the current user. It waits at most 500 ms to connect and 500 ms for one line. After one failure the channel stays closed for the rest of the process.

| Field | Value |
|---|---|
| `version`, `attempt`, `sequence`, `utc`, `type` | Always present. `type` is `attemptStarted`, `stepStarted`, `stepFinished`, `lifecycle` or `attemptFinished` |
| `order`, `operation`, `selector`, `source`, `line`, `row` | The step. The selector passes `EvidenceReport.SafeSelector`, and the source is a file name |
| `state`, `durationMs`, `limitMs`, `videoOffsetMs` | `Started`, `Passed` or the type name of the exception, and the times in milliseconds |
| `phase`, `order`, `fileName`, `processId`, `exitCode`, `cause` | The lifecycle. `cause` is a fixed code of `LifecycleCause`, such as `CommandTimeout` |
| `manifest` | The full path of `manifest.json`, only in the last event |
| `dropped` | The number of lost events, when there are any |

The argument of a command, the sentence of a step, the text of a window and the message of an exception have no field in `EventLine`, so they cannot be sent. `LifecycleEvent` has the file name of a command for the same reason and never its arguments, because they can hold a secret.

## UI Automation adapter

`WindowDriver` is the adapter between the framework and a real Windows application. It pins one window and joins three small parts for each query. This is the only place that references UI Automation, so the portable core has no COM.

| Principle | Decision in this step | Verification |
|---|---|---|
| Single responsibility | `ElementLocator` finds a control and never sends input. `ControlActions` decide what to send and never search. `Delivery` decides what a failure means. `WindowRules` holds the rules for which process, window and control are acceptable. `WindowDriver` decides the order | `AutomationRulesTests` and `DesktopLayerTests` test each rule without a desktop |
| Open/closed | A new kind of input is a new `IControlAction` and one line in the registry. The driver is not edited | The registry test lists every input operation and its own action |
| Liskov substitution | The real adapter on WPF, the real adapter on WinForms and the hand-written double answer the same way | 23 contract tests run on all three |
| Interface segregation | `IUiDriver` has one method, and an action sees only the control, the command and a lookup | The double is about 150 lines |
| Dependency inversion | The core polls an `IUiDriver`. The locator receives the pinned process and the process policy from outside | The core tests use the in-memory runner and need no desktop |

A locator is an immutable value and is resolved again at every query. Nothing is sent before the last check. After input has been sent a failure is reported as unknown, and the step is never repeated.

## Gherkin reading and MSTest generation

A feature file is read in separate stages: `FeatureSource` (strict UTF-8), `FeatureLexer` (one token per line), `FeatureParser` (immutable `FeatureSyntax` tree), `SyntaxValidator`, `CaseExpander` (one `ScenarioCase` per scenario and per example row), `Bindings<T>.Bind` (one definition per step) and `StepExecution<T>` (runs the chosen callbacks). `FeaturePipeline` joins the first four. `SuiteGenerator` turns the cases into MSTest classes at build time. `SuiteCommand` reads a request file, reports every problem as `path(line,column): error CODE: text` and calls the generator. `TalosStep.Generator` is a three-line shell around it.

The package `TalosStep.MSTest` has a `buildTransitive` target that runs that tool before `CoreCompile`. Names travel in a request file and never on a command line. The target has declared inputs and a stamp, so an unchanged project does not start the tool, and removing a feature file changes the request. `tests/TalosStep.Windows.Tests` imports the same target, so there is one path. `FeatureSuite` and `MsTestEvidence` are the public types.

| Principle | Decision in this step | Verification |
|---|---|---|
| Single responsibility | The lexer knows delimiters and keywords but not nesting. The parser knows nesting but not meaning. The validator knows meaning but not substitution. The expander knows substitution but not callbacks. Resolution never runs a callback and execution never reads step text | One test class for each stage, each with located messages |
| Open/closed | A language is a keyword table in `Dialect`. A different way to expand cases replaces `ICaseExpander`. A new feature file needs a new class only when its steps need a hand-written part | A fixed expander replaces the default and the other stages are unchanged |
| Liskov substitution | Any `ILexer`, `IFeatureParser`, `ISyntaxValidator` or `ICaseExpander` returns the same kind of result and throws the same kind of located error | Recording stages that wrap the defaults give the same cases |
| Interface segregation | `IStepBinder<T>` has one method. A runner does not see how definitions are registered | A runner that only binds works with any registry |
| Dependency inversion | `FeaturePipeline` receives its four stages. `FeatureSuite` receives the file and the ID from the generated method and decides how a case runs | Hand-built tokens parse without the lexer. The generated classes need no parser |

### A feature with its own code

`FeaturePairs` connects `Discount.feature` with the class `Discount` of `Discount.cs` in the same folder. It searches the code only for its namespace and its class. Each pair gives one generated class that holds the text of the feature and calls `FeatureTest.RunAsync<Discount>`. The text is in the class, so two folders can use one file name and the output folder needs no copy. A feature without code is an error unless the project chose a base class or wrote the other half of the generated class. Those projects get the same output as before.

`FeatureSteps` records the steps, `StepDefinition` matches one sentence, and `FeatureBook` joins both and writes every message. Steps are found before the settings are read, so a mistake never opens an application. `TalosSetup` is found once in the test assembly. `Given` and `When` get an `IScreen` with actions and checks, and `Then` gets `IAssertions`, so a check still cannot change the application. The output of a test shows the sentences of the feature file. Evidence files still do not.

Reading never starts an application. A step is matched only against registered patterns and is never compiled, evaluated or passed to a shell. A malformed file stops the build with its file, line and column. The generator output depends only on the files, so a second run gives the same text, and an unchanged output file is not rewritten.

## Evidence capture, storage and retention

`WindowsExecutor` only orders the work of an attempt. Capturing, masking, encoding, storing and keeping evidence are separate types: `UiaWindowTarget` (`IWindowTarget`), `PrintWindowSource` (`IFrameSource`), `BlackoutMasker` (`IFrameMasker`), `FrameGrabber`, `PngImageEncoder` (`IImageEncoder`), `RecordingSession`, `FrameEncoder` (`IFrameEncoder`), `VideoVerifier` (`IVideoVerifier`), `EvidenceStore` (`IEvidenceFiles`), `RetentionPolicy`, `EvidenceReport` and `EvidenceProblem`.

| Principle | Decision in this step | Verification |
|---|---|---|
| Single responsibility | The target decides whether a window may be captured, the source reads pixels, the masker hides regions, the encoder writes files, the store moves them into place, the policy decides what stays and the report chooses what may be written | One test group for each type, most of them without a desktop |
| Open/closed | A new image format is another `IImageEncoder`, a different masking style is another `IFrameMasker` and a different place to keep files is another `IEvidenceFiles`. The executor is not edited | Tests replace the video encoder, the verifier and the file system |
| Liskov substitution | A synthetic window and a real window answer the same questions in the same way: a window that cannot be trusted throws and returns no frame | The same grabber runs on both and refuses a moved or resized window and a mask that moved |
| Interface segregation | The grabber needs two methods that read and one that hides. The store needs six file operations. A verifier has one method | The doubles are a few lines long |
| Dependency inversion | The executor receives the encoder, the verifier, the masker, the image encoder and the file system. Time comes from a `TimeProvider` | A full disk, a failed move and a file that is not a video are reproduced without touching the host |

The order inside one frame is fixed: measure the window, read the pixels, measure again, compare, mask in memory and only then encode. A frame that fails any step is dropped and the reason is a fixed English message. The retention decision happens once, after the last command and the whole cleanup, and a video is kept only after it was reopened and one frame was decoded. The manifest is written last, so it never lists a file that does not exist.
