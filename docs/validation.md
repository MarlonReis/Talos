# TalosStep verification record

**0.2.0-preview.2 · Verified on one Windows host · Release approval pending**

Prepared from 15 to 20 December 2026. Tests and coverage are from `artifacts/20261220T022430121-8850a9` (`quality` mode, current revision). Packaging and the per-requirement evidence come from `artifacts/20261215T231303247-65e7e5` (`all` mode), which ran before the foundation changes listed below and must be repeated before a release. Every number below comes from those run directories. The machine-readable form is `validation.json`. For operating instructions and examples, start with the root README.

## Host

Windows 10.0.26300 with the .NET SDK 10.0.401, on a shared domain-joined workstation with an interactive desktop. This is not a dedicated test desktop. See the open issues below.

## Results

| Stage | Result | Evidence |
|---|---|---|
| .NET 10 SDK | Passed | `dotnet --info` reports 10.0.401. `global.json` asks for 10.0.100 with feature roll-forward. |
| Restore | Passed | `dotnet restore TalosStep.slnx --locked-mode` for all 13 projects. |
| Dependency audit | Passed | 15 resolved packages. All are authored by Microsoft, come from NuGet.org and verified against their content hashes. The four production libraries have no third-party package references. |
| Build | Passed | Release, 0 warnings, 0 errors, warnings treated as errors. |
| Portable tests | Passed | 641 of 641, including the mutation tool tests, the portable runner and the Gherkin pipeline. |
| Windows tests | Passed | 466 of 466, including the five XML cases, the evidence scenario EVD-001, the evidence pipeline and real capture tests, the discovery checks of the generated suites, scoped dialogs, the recovery tests, the fluent execution tests, the process lifecycle tests and the contract tests of the UI Automation adapter. |
| Lifecycle checks | Passed | 13 `OK` lines. The optional Bash check was skipped by design. |
| Screenshots and video | Passed | PNG files and H.264 MP4 files were produced. The encoder decodes each MP4 before accepting it. A sampled failure PNG showed the masked `XmlPath` field. |
| Coverage | Passed | 100% of lines, methods, blocks and branches in all four production modules, with 0 gaps (table below). |
| Local packages | Passed | Four `.nupkg` files. A clean consumer restored them and ran the valid case and the expected rejection. Nothing was published. |
| Mutation | **Not run** | The official campaign has not run, so there is no score. The version 4 catalog has 923 mutants (256 in the portable scope). A development check on macOS saw 714 of them killed. See the mutation section and the open issues. |
| CI pipeline | **Not run** | A GitHub Actions workflow is now included, but it has not yet run on a CI agent. |
| Acceptance review | **Pending** | All 38 rows have passing mapped checks in one run. A reviewer has not approved them. |

### Coverage by module

| Module | Lines | Methods | Blocks | Branches |
|---|---|---|---|---|
| TalosStep.Core | 129/129 | 25/25 | 299/299 | 75/75 |
| TalosStep.Gherkin | 327/327 | 96/96 | 1069/1069 | 225/225 |
| TalosStep.Lifecycle | 345/345 | 71/71 | 817/817 | 182/182 |
| TalosStep | 825/825 | 273/273 | 2240/2240 | 478/478 |

Branch coverage comes from the project's own Roslyn probes. Line, method and block coverage come from the native Microsoft collector.

## Defects found and fixed

| Area | Defect | Fix |
|---|---|---|
| Build | `ReadinessTests` passed arguments to an assertion in the wrong order (MSTEST0017), so the Windows tests did not compile. | Renamed the local variable. |
| Media | `AttemptId` renders as `run/case/attempt-NN`. The evidence folder mixed `\` and `/`, and the Windows Runtime file API rejected it, so no MP4 was ever produced. | The folder is normalized with `Path.GetFullPath`. |
| UI Automation | A WPF button named `Validate` also exposes its text label with the same name, so a name selector matched two elements. | Matches nested inside another match are collapsed. Two real buttons in different panels are still ambiguous. |
| UI Automation | An owned dialog is parented under its owner, not the desktop, so `InDialog` could never find it. | The owner's children are searched as well. |
| Demo | WPF named the confirmation window after its content (`Yes`). | The window now has an explicit automation name. |
| Tests | Two tests used `WaitForInputIdle` on a WinForms helper, which fails if the message queue does not exist yet. | A helper waits for a real main window. |
| Mutation tool | `Duplicate decision ID` crashed the branch probe on a nested conditional. | Arm keys use a distinct kind. The error now names the duplicate. |
| Build tool | The clean-consumer restore used only the local feed and could not find the Windows SDK pack. | Package source mapping pins `TalosStep*` to the local feed and everything else to NuGet.org. |

### Foundation checks (attempt identity, audit and naming)

| Item | Result |
|---|---|
| `AttemptId` tests | 42 cases in the `Operation_Condition_ExpectedBehavior` style: representation, equality and hash, attempt number limits, blank, null and unsafe identifiers, the 100-character limit, and `pt-BR`, `fr-FR`, `ar-SA` and `en-US` cultures. |
| Acceptance scenario | `tests/TalosStep.Core.Tests/Features/AttemptIdentity.feature` runs through the project's own reader and bindings. A non-positive number is rejected and a counting executor proves no process starts. |
| Package audit tests | 28 cases. An unknown package origin fails the audit. It is tested directly and through `Verify` on an isolated sample with a foreign, an extra and a missing package source. |
| Private field naming | 11 private `static` and `const` fields renamed to `_camelCase`. |
| Docs | `naming.md` lists the real JSON keys and the public API inventory. The README has a foundation subsection with modules and the direction of references. |

Defect found by these tests: `DependencyAudit.Check` split the author text on commas, so the approved publisher `Microsoft Open Technologies, Inc.` could never match. It failed safe, rejecting a package it meant to allow. The whole text is now compared before splitting.

### Coverage verifier (exact measurement)

| Item | Result |
|---|---|
| Verifier tests | 40 cases in `CoverageVerifierTests`, plus 7 in `ExactCoverageScenarioTests` that run `Features/ExactCoverage.feature` through the real verifier. |
| Refusals | 9,999 of 10,000 lines, a partly covered line, one untaken decision outcome, an absent module, an empty report, a report that is not XML, a stale report, a missing start marker, a stale branch inventory, a stray decision result and two builds mixed in one module all fail. A fully covered sample passes. |
| Stable codes | `COV001` to `COV006`. The text and the numbers are identical under en-US, pt-BR and fr-FR. |
| `NotApplicable` | Only when the inventory proves a category empty. A module whose every metric is `NotApplicable` cannot pass. |
| Real sample | A native report from this project (13 functions, 109 of 113 blocks, 41 of 44 lines). The verifier reproduces the totals the collector declared. |
| Requirements | Reported apart from code: 38 applicable, 37 with every mapped check passing, 1 missing (T15, which needs the pack mode). |

The verifier tests were checked by breaking the verifier on purpose. Of 9 deliberate defects that ran, 5 first survived: a partly covered line counted as covered, stray decision results ignored, methods with unrun blocks not listed, stale branch results ignored, and block counts that disagree between reports. Each now fails a test. The probes ran against a copy that was restored afterwards.

### Mutation tool (Roslyn)

This table describes the version 3 revision that was measured on Windows.

| Item | Result |
|---|---|
| Catalog | Version 3, six operators, 969 mutants: TalosStep 521, TalosStep.Lifecycle 183, TalosStep.Gherkin 197, TalosStep.Core 68. The portable scope is 265. It grew from 778 with the portable runner, to 835 with the process lifecycle split, to 851 with the UI Automation adapter split to 869 with the Gherkin pipeline and to 969 with the evidence code, so no reduction needs a reason. The 61 changes that do not compile in the real build are listed in `not-generated.json`. The earlier reduction from 841 is justified in [mutation-catalog.md](mutation-catalog.md). |
| Tool tests | Discovery, classification, campaign, scope and catalog, resume and process tests, plus the five `MutationDetection.feature` scenarios (MUT-001 to MUT-005): boundary kill, boundary survivor, a failure that does not repeat, a timeout and a partial campaign. All passed in the run above. |
| Boundary demo | `demo` shows `attemptNumber > 0` changed to `>= 0`. It survives without a zero check and is killed by `RejectsZero` with it. The sample is separate from the framework and is not a score. |
| Real smoke run | 3 portable mutants. 2 were `Killed` (`FeatureReader.cs:59` and `FeatureReader.cs:176`). 1 ended `Invalid` because the generator produced a change that did not compile. The generator no longer produces such changes. Mean 188 s per mutant. This is not a score. The two killed mutants were in the old `FeatureReader.cs`, which is now `Lexer.cs` and `Parser.cs`. |
| Projection | At 188 s per mutant, the portable scope (247) takes about 13 hours and the full scope (851) about 44 hours at the time of the smoke run. With 265 and 969 mutants the estimates are about 14 hours and 50 hours. These are estimates from 3 mutants. |
| Defects found while building the tool | A negation that left a declared variable unassigned. Changes that compiled only with nullable or unreachable-code errors. A coverage collector that returned no modules when the repository path map was on. A probe run that wrote the same empty report and made `quality` fail with `COV004`. All fixed. |

### Mutation check on macOS (current revision)

This is a development check and not the score of the gate. A separate script applied each mutant once, rebuilt the changed module and ran the tests that can run without Windows. It used the kill rule of the campaign: a test that passes on the original must fail with an assertion. The campaign also repeats each result, which this check did not do.

| Module | Mutants | Killed on macOS | Left for Windows |
|---|---|---|---|
| TalosStep.Core and TalosStep.Gherkin | 256 | 256 | 0 |
| TalosStep.Lifecycle | 169 | 163 | 6 |
| TalosStep, parts that run without Windows | 345 | 295 | 50 |
| TalosStep, `WindowsExecutor`, `WindowDriver`, `WindowCapture` and `ControlActions` | 153 | Not measured | 153 |
| Total | 923 | 714 | 209 |

| Item | Result |
|---|---|
| Left for Windows | Besides the four files above: `ElementLocator` (UI Automation, 25), `FrameEncoder` (video, 18), the input desktop and its reservation in `Desktop.cs` (7), closing a window in `ProcessTerminator` (3) and finding one in `Readiness` (3). Tests for them were written but have not run against their mutants. |
| Test host | The Windows libraries ran on macOS with stand-ins for the system calls, so a result here does not prove behavior on Windows. Tests that need a window were left out. |
| Constants | Five mutants change a constant or a default argument, which the compiler copies into the tests. They were measured with the tests rebuilt, as the campaign does. |
| Official campaign | It does not run on an Apple silicon Mac. The first baseline passed 671 of 671. The coverage baseline failed, because the collector rewrites the modules on disk there and `AssemblyTrace` refuses a module that differs from the build. |
| Defect found: `FeatureSource` | Text that is not valid UTF-8 was accepted when the file starts with a byte order mark. It is refused now. |
| Defect found: test project | `XmlValidationCases.cs` did not compile (CS0023). |
| Defect found: campaign tool | The portable trial did not build `src/TalosStep`, which 12 tests of the tool need, so a portable campaign could not get a clean baseline. |

### Fluent API and portable runner

| Item | Result |
|---|---|
| New production code | `PlanRunner`, `IUiSession`, `IUiSessionFactory`, `RunLimits`, `IWaitStrategy`, `FixedWait` and `OutcomeMap` in `TalosStep.Core`. `SuiteBuilder` gained `WithSessions` and `WithWaitStrategy`. `WindowsExecutor` now takes its status from `OutcomeMap` and its pauses from the wait strategy. |
| Why | The orchestration (deadlines, ordered events, status, first cause, cancellation) was inside the Windows executor, so it could not be tested without a desktop. It now runs in memory against an exact clock. |
| New tests | 72 portable (`RunLimitsTests`, `OutcomeMapTests`, `StepDeadlineTests`, `PlanRunnerTests`) and 54 Windows without a desktop except one (`FluentExecutionTests`, `FluentExecutionScenarioTests`, `WaitStrategyDesktopTests`). |
| Acceptance scenario | `Features/FluentExecution.feature` (FLU-001, "A delayed response does not cause a second click") runs through the project's own reader, the fluent API and the portable runner. The click is sent once, the result appears on the third check, and the step lasts less than its limit. |
| Exact limits | A step that would end exactly at its limit times out. One tick before it passes. The same is proven for the attempt limit. A wait is cut to the time left, and a step gets only the time that is left in the attempt. |
| Precedence | One test per option (14) proves defaults, then `talosstep.json`, then `TALOSSTEP_*`, then fluent calls, and that fluent calls win over both. |
| Isolation | Two suites built with different step limits time out at their own limits (300 ms and 2 s) and never share a session. Changing the builder after `Build()` does not change the earlier suite. |
| No effect before `RunAsync` | Building the suite, a scenario, a direct chain, a business case and an attached window starts no process, creates no evidence folder and runs no fixture. |
| Single use | An empty plan, a second `RunAsync` and a second call while the first is still running are rejected, and the executor is called once. |
| Contract | The signatures of `IScenarioStart`, `IGiven`, `IWhen`, `IThen`, `IAssertions`, `IUiActions` and `IDirect`, including return types and parameter names, are compared with an exact list and with `docs/fluent-api.txt`. 16 invalid chains fail with `CS1061` naming the missing member, and a wrong parameter name fails with `CS1739`. |
| Direct and BDD | The same case written both ways produces the same operations, selectors, arguments and scopes. |
| Retries | None. A failing plan runs once and is never repeated. |

Deliberate defects. Eighteen changes were applied one at a time to the new production code and the matching tests were run. Four survived on the first round: the limit check at exactly zero time left, the step budget cut to the attempt time left, the filter that tells cancellation from the open limit, and the wait strategy reaching the Windows executor. Three made the tests wait for ever instead of failing: a pause longer than the interval, a repeated send after an uncertain click, and a second run accepted while the first was blocked. Two changes did not compile and were rewritten. Tests were added or tightened for each, and in the final rounds all 18 were killed by a failing assertion. This is a manual check of the new code, not the mutation campaign and not a score.

Defects found while building this step:

| Area | Defect | Fix |
|---|---|---|
| Mutation tool | The instrumented run that collects branch results was limited to 12 minutes, the limit of one mutant. With 513 portable tests the run took longer, was killed, and no branch inventory was written, so `quality` failed. | The run has its own limit of 1 hour. A test pins it. |
| Mutation tool | A desktop campaign without `TALOSSTEP_ISOLATED_AGENT=1` was refused only after every module was compiled to build the inventory. A test that timed it failed on a loaded host (3 min 58 s). | The refusal comes first, before any module is read. The test now checks that no inventory was written. |
| Mutation tool | `TalosStep.Core` now has 75 changes and 7 do not compile, above the limit the probe test allowed (4). | The limit is 7 of 75, which keeps 91%. The four new ones are null-check changes in the runner that nullable analysis rejects. |
| Test | A test of two runs at once waited for the executor and hung when the second run was wrongly accepted. | It fails after 5 seconds with a clear message. |

Observed once, not fixed: during one instrumented run the UI provider stalled in an older desktop test (`DriverPatternTests.TextIsWrittenAndReadBack`, 29 s) and the shared worker was quarantined, which failed 48 later tests of that run. The same suite passed 251 of 251 in the other runs of the same revision. The host is a shared interactive workstation, so a dedicated session is still needed.

### Process lifecycle

| Item | Result |
|---|---|
| Split of `ApplicationLifecycle` | It only orders the attempt now. `LaunchValidator` checks every file before anything starts. `ProcessLauncher` starts a process and takes ownership of it. `Readiness` waits for one setup step. `ProcessTerminator` closes or ends a process. `ErrorLedger` keeps the first failure as the cause and the later ones with it. The public API, the event order and the messages did not change, and the 75 earlier tests of the lifecycle, readiness, recovery and generated feature classes passed unchanged against the new structure. |
| Identity | Every process an attempt starts is recorded with its id, its creation time and the Windows session. The events carry them (`ProcessId`, `StartedAtUtc`, `SessionId`), and every child receives `TALOSSTEP_ATTEMPT_ID`. |
| Forced end | A process is signalled only after its id and creation time are checked against the record. A forged identity is refused with `ProcessIdentityMismatch` and nothing is signalled. An exited process is left alone. |
| Same application twice | A second run of the same plan on the same application at the same time is refused with `ApplicationAlreadyRunning` before any setup runs. The same file in other letter case is the same application. Another application, or a finished run, is not blocked. |
| New tests | 27 in `LifecycleOwnershipTests`, with real helper executables: identity of every event, a folder with spaces and arguments with spaces, `&`, quotes, Unicode and an empty value, the attempt token reaching a setup command, a dependency and the application, three failures in one attempt, a throwing event handler, the ledger and the validator. |
| Acceptance scenario | "A dependency does not become ready" in `support/ApplicationLifecycle.feature` (Given an owned dependency without the expected window, When the readiness deadline expires, Then the application never starts, And no after-exit command runs, But the owned dependency is released) passes through the generated desktop tests. |
| Helper cases | Delay and uptime, a window with the same title in another process, exit code 7, a dependency that exits early, a folder with spaces, full output streams with code 7, cancellation during setup, during the test and during a command, and a test failure followed by two failing after-exit commands. |
| Shell scripts | **Pending.** `AUTHORIZED_BASH_PATH` is empty on the test host, so no interpreter is authorized and no `.sh` file was run. The strict flow is shown with compiled `.exe` helpers (13 `OK` lines). Without `UseBash` a `.sh` file is refused before any effect, and a test proves the message. Nothing reports a script as passed. |
| Deliberate defects | Eighteen changes were applied one at a time to the new code: the case rule of the same-application guard, its release, the guard itself, the identity check before a signal and before the exit check, the creation time and the id in the match, the cause and the later errors in the ledger, the session and the creation time in events, the attempt token, the working folder, the interpreter rule and the identity of cleanup events. One survived on the first round (a single later error was not promoted) and one did not compile. Both were closed with a test and a change that compiles, and in the final round all 18 were detected. This is not the mutation campaign and not a score. |

Defects found while building this step:

| Area | Defect | Fix |
|---|---|---|
| Lifecycle | After the split, `ErrorLedger` threw through `ExceptionDispatchInfo`. The statements after that call can never run, so one block could not be covered and the coverage gate failed (345 of 346 lines). | The ledger returns the consolidated error and `ApplicationLifecycle` rethrows it in one place. |
| Test host | Twice the Windows suite failed 31 and 50 tests in a row. The first failing test was an older desktop test whose window did not open in 20 seconds. The shared UI worker was then quarantined and every later desktop test failed. In both runs the shell tool of the session also stopped answering, and the same tests passed 1 of 1 right after. A run with the display kept awake passed 278 of 278. | The cause is not proven. The code was the same in the failing run and in the passing run of this revision. See the open issues. A dedicated, unattended session is still needed. |

### UI Automation adapter

| Item | Result |
|---|---|
| Path | `System.Windows.Automation` from the Windows Desktop references of `net10.0-windows10.0.19041.0`. It adds no package. `TalosStep.Core` and `TalosStep.Gherkin` do not reference it, so the portable core has no COM. The `IUIAutomation` interop was not chosen, because it adds a COM lifetime and no feature the framework uses. |
| Split of `WindowDriver` | `Locator` and `ElementLocator` find a control, `ControlActions` hold one action for each kind of input, `Delivery` decides what a failure means, `WindowRules` holds the rules for which process, window and control are acceptable. `WindowDriver` only decides the order. The 64 earlier desktop tests passed against the new structure after their references were moved. |
| Locator | An immutable value with the name or the AutomationId, the acceptable control types and the scopes. It is resolved again at every query. Text is compared character by character after Windows has matched. Two ambiguous matches throw `InvalidOperationException` with the fixed message `AmbiguousElement: provide a unique ID or scope.` and `Data["Code"]` and `Data["Matches"]`, and no name or value. |
| Actions | One class for each of Value, Invoke, Fill, SelectionItem, Toggle and Scroll. A new kind of action is a new class. |
| Proof windows | The WPF `--controls` and `--registration` windows of the example, and a WinForms `controls` window in the helper. Both have the same controls, names and ids, with synthetic data only: a text box, a read-only box, a list, a box and a three-state box, a disabled button, a scroll area, plain text, a menu, a button named `Validação`, two panels that each have a Save button and a confirmation dialog, and a button that opens a modal. There is no inspector, editor or recorder. |
| Contract | 23 tests run against the real adapter on WPF, the real adapter on WinForms and a hand-written double (69 runs). Each real adapter has one extra test. `AutomationRulesTests` has the rules without a desktop. |
| Acceptance scenario | `support/ScopedControls.feature` (SCP-001, "Two panels contain a save button") runs on the real WPF window. An unscoped click is refused with two matches and nothing is clicked. The address is then saved once and the contact panel stays at zero saves. |
| Cases that the prompt names | A disabled button, a control recreated during a lookup, an unexpected modal, a change of focus, one input for each command and zero inputs on ambiguity. All ran in the interactive session of this host. |
| Deliberate defects | Eighteen changes were applied one at a time to the adapter. Sixteen were detected at once. One did not compile and was replaced. One survived: removing the mark that input was sent, which changes `DispatchUnknown` into a retry. A WinForms button that ends the application during the click was added, and the change is now detected. In the final round all 18 were detected. This is not the mutation campaign and not a score. |

Defects found while building this step:

| Area | Defect | Fix |
|---|---|---|
| Names | Windows treats a name that stores an accent as two characters as equal to the name that stores it as one. The framework promises exact text. | The adapter compares the text again, character by character. |
| Input | The framework could write into a window that was blocked by an open modal dialog, because UI Automation ignores modality. | Input to a window that Windows has disabled waits. Reading is still allowed, and the dialog itself can be used with `InDialog`. |
| Selection | `Select` accepted any element with the item text, so a label could be chosen instead of an item or reported as unsupported. | Only items count (list, tree, tab, menu and radio items). A control without that item keeps waiting. |
| Test data | The title bar of a window has a button named `Close`. The modal proof window also had one, so a scoped click was ambiguous. | The proof button is named `Dismiss`. |

### Gherkin reader, bindings and MSTest generation

| Item | Result |
|---|---|
| Stages | `FeatureReader` was one method that read, split, parsed, checked and expanded. It is now `FeatureSource` (strict UTF-8), `FeatureLexer`, `FeatureParser`, the immutable `FeatureSyntax` tree, `SyntaxValidator`, `CaseExpander`, `Bindings<T>.Bind` and `StepExecution<T>`. `FeaturePipeline` receives the first four as `ILexer`, `IFeatureParser`, `ISyntaxValidator` and `ICaseExpander`. `FeatureReader.Read` and `Parse` keep their signatures. |
| Dialect | English is the default and the only dialect. A directive must be the first line. Another code fails with `Unsupported dialect 'fr'. Only 'en' is supported.`, an empty code and a misplaced directive have their own messages, and each has a test. A new language is a keyword table in `Dialect`. |
| Grammar | Feature, Rule, Background, Scenario, Scenario Outline, Examples, Given, When, Then, And, But and `*`, with the aliases Business Need, Ability, Example, Scenario Template and Scenarios. A keyword is a header only when a colon directly follows it. `Given: x` and a bare `When` are rejected. Descriptions are kept in the tree. Data Tables and Doc Strings (three quotes or three backticks, an optional type, indentation, escapes) are separate argument kinds. |
| Order of errors | The pipeline keeps the order of the old reader: a lexical error at a line is reported before a grammar error at a later line. Three old tests had an unterminated Doc String at a position where a Doc String is not allowed, and that now reports `Unterminated Doc String.` first. Their data rows now include the closing fence so they still test the position rule. |
| Expansion | One case per scenario and per example row. The Feature Background runs first and the Rule Background second, only in that Rule. Each placeholder is replaced once, in the title, the step text, table cells and Doc Strings. A value that looks like a placeholder is not expanded again. An XML Doc String keeps markup that has a closing tag of the same name. Tags merge without repeats. Each case keeps its template line and its data row line. A repeated or blank case ID is rejected, case-insensitively. |
| Resolution and execution | `Bind` finds exactly one definition for every step before anything runs. `DefineAsync` registers an asynchronous sentence. Step text is matched only against registered patterns and is never evaluated. A negated XML sentence is bound to `ShouldNotDisplay` (`Operation.Missing`), which the Windows test `Run_EveryXmlCase_BindsANegatedSentenceToAQueryThatProvesAbsence` checks for all five cases. |
| Generator | `SuiteGenerator` moved from the build tool into the production assembly, so it is covered. `TalosStep.Generator` is a three-line shell. It writes one class per file (`XmlValidationFeatureTests`, `ApplicationLifecycleFeatureTests`, `ScopedControlsFeatureTests`) and one method per case, named `Case_<ID>` without a running number, with `Description`, one `TestCategory` for each tag and one for the ID. The output is identical for the same files in any order, and an unchanged file is not rewritten. A repeated ID, two IDs with the same method name, two files with the same class name and an empty set stop the build. A broken feature stops it with the file and line. |
| One runner for each ID | `FeatureSuiteTests` fails if any test method other than the generated one carries a case ID, so a fluent variant cannot run `XML-001` again. Each generated method opens a plan and a session of its own. |
| New tests | Portable: `GherkinLexerTests` 54, `GherkinSyntaxTests` 28, `GherkinExpansionTests` 17, `SuiteGeneratorTests` 14 and `BindingExecutionTests` 8, counting data rows. Windows: `FeatureSuiteTests` 6. The Unicode cases use English descriptions with values such as `Zoë Ångström`, `東京 😀` and Arabic text. |
| Defects found by the new checks | The branch probe cannot rewrite `x ?? []` because a collection expression has no type of its own inside a probe. The first `quality` run reported `branch inventory missing` for all four modules until `CaseExpander` was written without it. The build tool looked for the old numbered method names, so the Smoke and Negative selection check failed until its pattern was updated. The recorded run is the one after both fixes. |
| Deliberate defects | Forty-four changes were applied one at a time to the lexer, the dialect, the parser, the validator, the expander, the generator and the bindings. All 44 were detected by the portable tests. One did not compile at first (an unread constructor parameter) and was replaced by a change that does. Each file was restored. This is not a mutation score. The scripts and logs are `artifacts/gherkin-mutants.ps1` and its logs. |
| Not done | No mutation campaign was run over the new code. The parser has not been compared with an upstream Gherkin conformance suite. |

### Screenshots, video and protected evidence

| Item | Result |
|---|---|
| Parts | `WindowsExecutor` only orders an attempt. Window resolution (`UiaWindowTarget`), frame source (`PrintWindowSource`), masking (`BlackoutMasker`), the grabber that compares geometry on both sides of a read (`FrameGrabber`), PNG encoding, recording, video encoding and its verification (`FrameEncoder`, `VideoVerifier`), storage (`EvidenceStore` over `IEvidenceFiles`), retention (`RetentionPolicy`), the report (`EvidenceReport`) and the problem code (`EvidenceProblem`) are separate types. `ProtectedFrames` is gone. Its checks moved to `CaptureRules`. |
| Capture | Only the authorized window handle is read, with PrintWindow. The process, the Windows session, visibility, restored state, size and the protected controls are checked before and after each read. A moved window, a resized window, a moved mask, a frame of another size, another owner or session, a minimized, hidden or closed window and a missing declared mask all produce no frame. If a dialog handle was closed after the last command, the main window is captured and never the desktop. |
| Masks | Applied in memory before any encoder sees a frame. A synthetic window moves a protected field in each of 12 frames, and no frame contains the secret color. A real window gives a PNG that decodes and has one solid block where the declared field is. |
| Video | The recording starts at the beginning and the decision is made after the cleanup. A recording is kept only after it was reopened and one frame was decoded. A file that is not a video is deleted, is not listed in `files` and the manifest says `Unavailable`. `video.state` is `Retained`, `Discarded`, `Unavailable` or `Disabled`. Every line of `steps.jsonl` has `videoOffsetMs` when a recording runs. |
| Storage | Files are written as `name.<guid>.tmp` and moved. The manifest is published last. Before the first action the run needs 32 MB free for screenshots and 256 MB for video. A full disk and too little space report `EvidenceUnavailable` with the original exception as the inner cause, never replace a first failure, and fail a passing attempt only when evidence is required. |
| Acceptance scenario | EVD-001 (`support/EvidenceRetention.feature`) runs on the real desktop: the validation passes, the command after exit fails, the attempt fails, `recording.mp4` is retained and neither the typed value nor its folder appears in any evidence file, warning or exception. |
| New tests | `EvidencePipelineTests` (68, no desktop), `EvidenceExecutorTests` (9, real application with synthetic disks and encoders), `RealCaptureTests` (5, real windows) and EVD-001. `EvidenceFaultTests`, `DesktopLayerTests` and `ExecutorFaultTests` were updated for the new types and kept their checks. `MsTestEvidence` attaches only files that the manifest lists, that sit in the attempt folder and whose content has the shape of the extension. |
| Defects found by the new checks | The first `quality` run needed 463 Windows results but the inventory said 462. The second run reported 5 branch gaps: the branch probe cannot place `is` patterns with a binding inside `&&`, and one condition list had no test for each term. The expressions were rewritten and each signal now has its own test. The recorded run is the third. |
| Deliberate defects | Twenty-eight changes were applied one at a time to the frame, mask, store, retention, report, problem, recording and executor code. All were detected by the evidence tests. One did not compile at first (unreachable code) and was replaced. Each file was restored. This is not a mutation score. The scripts and logs are `artifacts/evidence-mutants.ps1` and its logs. |
| Not done | No mutation campaign was run over the new code. Windows.Graphics.Capture is not used. PrintWindow is the capture API. The mask hides edit boxes, documents, password boxes, sensitive labels and declared IDs. It cannot see text drawn in a custom surface. |

### Dead code removed

Conditions that could never decide an outcome were removed. They would have been unkillable mutants. Behavior is unchanged: a check on `active!=scenario.Steps`, a check on `!row.EndsWith('|')`, a `when` filter on a linked token, a `catch` for a process that never throws, a `null` check on `Process.Start`, a `null` check on a result that is always set, and a PID comparison that `Top()` already guaranteed.

### Testability seams

These are `internal`, keep behavior identical and do not change the public fluent surface, which `DocumentationTests` still matches against `docs/fluent-api.txt`: `ApplicationLifecycle.Terminate` and `WaitForExit`, `WorkerHealth.Reset`, an injectable `MtaWorker` shutdown limit, and small pure validators in `ProtectedFrames`, `Desktop`, `FrameEncoder` and `WindowDriver`.

## Scope of the test naming convention

Only the attempt identity and package audit tests use `Operation_Condition_ExpectedBehavior`. The other suites keep sentence names because `docs/requirement-tests.json` and `docs/acceptance.md` refer to them by name. Renaming them is a separate change that must update both files together.

## Open issues and blockers

1. **Mutation score is unmeasured.** See the mutation section. The campaign requires `TALOSSTEP_ISOLATED_AGENT=1` on a disposable Windows agent. This host is a shared domain-joined workstation with unrelated work open, so the flag was not set. A run builds and tests a copy of the repository per mutant, and every killed mutant gets two more confirmation trials. One Windows suite takes about four minutes here. Run `.\Verify.cmd all` on an isolated agent. The tool's own checks pass: the probe self-check shows identical behavior before and after rewriting, and the boundary demo shows a surviving mutant that a boundary test kills. Neither is a score.
2. **No dedicated test desktop.** UI tests drive the real desktop. During this work one test input was corrupted by a stray character (`uC:\...`) that nothing in the repository can produce. Several earlier runs showed one intermittent UI timeout each. The last full runs were clean. Run the Windows suite on a dedicated, unattended session before relying on it for a release.
3. **CI has not run.** The GitHub Actions workflow is defined, but no CI run has confirmed the suite or report publication.
4. **Acceptance rows need review.** A reviewer must approve each of the 38 rows for the exact revision. The statuses in `acceptance.md` are unchanged.
5. **Optional Bash scripts** were not run against a real interpreter. Interpreter handling was tested with a stand-in executable.
6. **Gherkin conformance.** The parser supports the documented English constructs. It has not passed the upstream conformance suite.

## Reproducing this record

```powershell
dotnet run --project tools/TalosStep.Build -c Release -- all
```

On a machine that is not declared isolated, this runs everything except mutation and then fails at the mutation gate, which is the intended behavior. Use `.\Verify.cmd quality` to skip packaging and mutation. A passing regular test command does not approve a release. The `release` mode rejects incomplete measurements, unreviewed requirements and an incomplete mutation campaign.
