# Mutation catalog

This file records the operator rules in force and every reduction of the catalog, with the reason. The tool reads it as the written justification when a catalog is smaller than the previous one (`--justification docs/mutation-catalog.md`).

## Version 4

The operators, the ID recipe and the `Rules` list are those of version 3, with one correction: `DefaultReturn` no longer replaces a returned value that already is the default of its type, such as `return false`. That change produced the same program, so no test could ever tell it apart.

| Scope | Mutants | Modules |
|---|---|---|
| `full` | 929 | TalosStep.Windows 328, TalosStep 176, TalosStep.Lifecycle 169, TalosStep.Gherkin 190, TalosStep.Core 66 |
| `portable` | 256 | TalosStep.Gherkin 190, TalosStep.Core 66 |

These are the counts of the current revision. The desktop backend now lives in its own module, `TalosStep.Windows`, so the 499 mutants of the former `TalosStep` module are split between the two. The rules did not change and no mutant was removed. The catalog grew by five: the four of the backend lookup in `TalosStep/DesktopBackend.cs` and one in the builder that calls it. A mutant ID includes its file, so the moved files have new IDs and a campaign saved before the split cannot be resumed. By operator: 340 `ReplaceOperator`, 168 `NegateCondition`, 134 `ChangeConstant`, 128 `FlipBoolean`, 106 `RemoveCall` and 47 `DefaultReturn`.

### Why version 4 is smaller than version 3 (969 to 923)

No mutant was removed because it was hard to kill. Two causes explain the whole difference.

| Cause | Where | Reason |
|---|---|---|
| Identity changes are not generated | `return false`, `return 0` and similar returns in every module | `default` of the type is the value already returned |
| Redundant code was removed | The files below | A change in code that cannot alter the result is equivalent. The code was simplified instead of excusing the mutant |

| File | Simplification |
|---|---|
| `TalosStep.Core/RunLimits.cs`, `Execution.cs`, `PlanRunner.cs` | The shorter of two limits is computed by one tested function, `RunLimits.Shorter` |
| `TalosStep.Gherkin/Dialect.cs`, `Lexer.cs`, `Parser.cs` | The header pattern and five loops no longer repeat a check that the next line makes |
| `TalosStep.Lifecycle/ApplicationLifecycle.cs` | A cancellation check that the linked token repeats, and the `0` stored as an unused dictionary value |
| `TalosStep.Lifecycle/ConsoleCapture.cs` | The two outputs were awaited a second time after both had finished |
| `TalosStep.Lifecycle/Readiness.cs` | The expiry and the pause are two tested functions, `IsExpired` and `Pause` |
| `TalosStep.Lifecycle/ProcessLauncher.cs` | Two named methods replace two Boolean arguments |
| `TalosStep/Fluent.cs` | The implementation repeated the default argument of the interface, which callers never saw |
| `TalosStep/Settings.cs` | The value returned next to a reported error was never read |
| `TalosStep/Windows/Desktop.cs` | `WaitOne(0)` is `WaitOne(TimeSpan.Zero)`. One millisecond more or less is not a behavior |
| `TalosStep/Windows/RecordingSession.cs` | Two tuning hints of the queue that change no result, and a stop check that the pause before it already makes |
| `TalosStep/Windows/ElementLocator.cs` | A single match went around the removal of nested matches, which leaves a single match as it is |
| `TalosStep/Windows/FrameEncoder.cs` | The shortest clip length is a maximum, so the case of equal lengths is no longer a separate decision |

## Version 3

Six operators: `ReplaceOperator`, `FlipBoolean`, `ChangeConstant`, `NegateCondition`, `DefaultReturn` and `RemoveCall`. The exact rule for each one is the `Rules` list in `tools/TalosStep.Mutation/Catalog.cs`, and `mutants.json` repeats it for every inventory. A mutant ID is the first 24 hex characters of SHA-256 over file, position, operator, original text and replacement. The ID does not change while that code does not change.

The inventory is written before any test runs and does not depend on a test result.

| Scope | Mutants | Modules |
|---|---|---|
| `full` | 969 | TalosStep 521, TalosStep.Lifecycle 183, TalosStep.Gherkin 197, TalosStep.Core 68 |
| `portable` | 265 | TalosStep.Gherkin 197, TalosStep.Core 68 |

These were the counts of the last version 3 revision (see "Growth for evidence capture" below). The version 3 catalog first had 778 mutants, and the next section explains how it got there from 841.

## Change from version 2 to version 3

Version 2 had 841 mutants. Version 3 has 778. Same six operators, so no operator was removed.

| Step | Count | Reason |
|---|---|---|
| Version 2 inventory | 841 | Written as a bare array without a module field |
| Generator no longer negates an `if` that declares a variable | 839 | Negating `if (x is T value)` or `if (Try(out var value))` makes the variable unassigned in the code that follows, which is an error in any build |
| Changes that do not compile in the real build | 778 | 61 changes were removed. See below |

The 61 removed changes are the ones that raise a compiler error that the unchanged module does not already raise. The build treats warnings as errors and enables nullable analysis, so a change that breaks nullable flow (for example negating a null check) or makes code unreachable produces a compiler error and does not build. The campaign would have recorded each of them as `Invalid`, which is never `Killed`, so a catalog that kept them could not pass its own gate. They were not removed because they were hard to kill, and a change that compiles is never dropped.

By operator: 34 `ReplaceOperator`, 20 `NegateCondition`, 4 `RemoveCall`, 3 `FlipBoolean`. By file: `WindowDriver.cs` 15, `FeatureReader.cs` 14, `ApplicationLifecycle.cs` 14, `WindowsExecutor.cs` 8, `ConsolePlan.cs` 4, `Execution.cs` 3, `LifecycleBuilder.cs` 1, `Settings.cs` 1, `RecordingSession.cs` 1.

Each inventory writes `not-generated.json` with the file, line, operator and alteration of every removed change, so a reviewer can read them and check that none compiles. Source files changed between the two versions as well, so the per-file counts also include code that was added or removed. The tool compares catalogs by ID. Version 2 built its IDs with another recipe, so against version 2 almost every ID differs (587 added, 650 removed) and the report says `Same rules: False`. Only the totals and the per-file counts are comparable across the two versions. From version 3 on, an ID is stable, so `Added` and `Removed` list exactly the changes that appeared or disappeared with the code.

Net change per file against version 2: `Execution.cs` 25 to 22, `FeatureReader.cs` 184 to 167, `ApplicationLifecycle.cs` 155 to 142, `LifecycleBuilder.cs` 20 to 19, `ConsolePlan.cs` 11 to 7, `Settings.cs` 52 to 48, `Desktop.cs` 21 to 20, `ProtectedFrames.cs` 66 to 67, `RecordingSession.cs` 23 to 22, `WindowDriver.cs` 119 to 108 and `WindowsExecutor.cs` 74 to 65. Other files are unchanged.

## Growth for fluent execution

The rules did not change, so the version is still 3. The portable runner, the run limits and the wait strategy are new production code in `TalosStep.Core`, and the builder gained two methods. The catalog grew from 778 to 825 mutants, so no reduction needs a reason.

| File | Before | After |
|---|---|---|
| `src/TalosStep.Core/PlanRunner.cs` | 0 | 23 |
| `src/TalosStep.Core/RunLimits.cs` | 0 | 18 |
| `src/TalosStep/Talos.cs` | 14 | 20 |

By module: `TalosStep` 405, `TalosStep.Gherkin` 179, `TalosStep.Lifecycle` 173, `TalosStep.Core` 68. By operator: `ReplaceOperator` 280, `NegateCondition` 159, `FlipBoolean` 130, `ChangeConstant` 112, `RemoveCall` 98, `DefaultReturn` 46.

Not generated: 66 changes (61 before). The five new ones come from code added for this step. Four are in `PlanRunner.cs`: negating `session != null` and `command.Fixture != null`, and swapping `!=` for `==` in each. Nullable analysis rejects them, because the code that follows would use a value that may be null. The fifth is `!=` swapped for `==` on line 60 of `Talos.cs`, which has the same cause. The three in `Execution.cs` were already there. Every one is listed with its line in `not-generated.json`. In `TalosStep.Core` that is 7 of 75 changes, so 91% are kept.

The tool compared this inventory with the one made just before it: 778 to 825, 178 IDs added, 131 IDs removed, same rules. An ID depends on the position of the code, so an edit in the middle of a file moves the IDs of the mutants after it. The per-file counts above are the net change.

## Growth for the process lifecycle

The rules did not change, so the version is still 3. `ApplicationLifecycle` was split into six smaller types and gained the identity of each process. The catalog grew from 825 to 835 mutants, so no reduction needs a reason. The tool compared the two inventories: same rules, 152 IDs added, 142 removed. An ID depends on the position of the code, so moving code between files changes IDs. The per-file counts are the net change.

| File | Before | After |
|---|---|---|
| `src/TalosStep.Lifecycle/ApplicationLifecycle.cs` | 142 | 78 |
| `src/TalosStep.Lifecycle/ErrorLedger.cs` | 0 | 12 |
| `src/TalosStep.Lifecycle/LaunchValidator.cs` | 0 | 7 |
| `src/TalosStep.Lifecycle/ProcessIdentity.cs` | 0 | 6 |
| `src/TalosStep.Lifecycle/ProcessLauncher.cs` | 0 | 12 |
| `src/TalosStep.Lifecycle/ProcessTerminator.cs` | 0 | 18 |
| `src/TalosStep.Lifecycle/Readiness.cs` | 0 | 19 |

The module `TalosStep.Lifecycle` has 183 mutants (173 before). Not generated: 68 changes (66 before). In `TalosStep.Lifecycle` they are `ApplicationLifecycle.cs` 10, `ErrorLedger.cs` 2, `LaunchValidator.cs` 2, `LifecycleBuilder.cs` 1, `ProcessTerminator.cs` 1 and `Readiness.cs` 1. They break nullable flow, for example negating a null check before a dereference. Each one is listed with its line in `not-generated.json`.

## Growth for the UI Automation adapter

The rules did not change, so the version is still 3. `WindowDriver` was split into a locator, the actions, the delivery rules and the window rules. The catalog grew from 835 to 851 mutants, so no reduction needs a reason. The tool compared the two inventories: same rules, 144 IDs added, 128 removed. An ID depends on the position of the code, so moving code between files changes IDs. The per-file counts are the net change.

| File | Before | After |
|---|---|---|
| `src/TalosStep/Windows/WindowDriver.cs` | 108 | 43 |
| `src/TalosStep/Windows/ElementLocator.cs` | 0 | 30 |
| `src/TalosStep/Windows/ControlActions.cs` | 0 | 14 |
| `src/TalosStep/Windows/Delivery.cs` | 0 | 6 |
| `src/TalosStep/Windows/WindowRules.cs` | 0 | 31 |

The module `TalosStep` has 421 mutants (405 before). Not generated: 70 changes (68 before). In the adapter they are `WindowDriver.cs` 10, `ControlActions.cs` 3, `ElementLocator.cs` 3 and `WindowRules.cs` 1. They break nullable flow, for example by negating a null check before a dereference. Each one is listed with its line in `not-generated.json`.

## Growth for the Gherkin pipeline

The rules did not change, so the version is still 3. FeatureReader was one 150-line method. It is now a lexer, a parser, a validator and an expander, plus a dialect table, a suite generator that moved from the build tool into the production assembly, and an execution stage. The catalog grew from 851 to 869 mutants, so no reduction needs a reason. The tool compared the two inventories: same rules, 197 IDs added, 179 removed. An ID depends on the position of the code, so moving code between files changes IDs.

| File | Before | After |
|---|---|---|
| `src/TalosStep.Gherkin/FeatureReader.cs` | 167 | 0 |
| `src/TalosStep.Gherkin/Lexer.cs` | 0 | 73 |
| `src/TalosStep.Gherkin/Parser.cs` | 0 | 56 |
| `src/TalosStep.Gherkin/SuiteGenerator.cs` | 0 | 18 |
| `src/TalosStep.Gherkin/CaseExpander.cs` | 0 | 18 |
| `src/TalosStep.Gherkin/Bindings.cs` | 12 | 12 |
| `src/TalosStep.Gherkin/Dialect.cs` | 0 | 10 |
| `src/TalosStep.Gherkin/SyntaxValidator.cs` | 0 | 10 |

The module `TalosStep.Gherkin` has 197 mutants (179 before): 74 `ReplaceOperator`, 43 `ChangeConstant`, 35 `NegateCondition`, 24 `RemoveCall`, 11 `DefaultReturn` and 10 `FlipBoolean`. The whole catalog has 288 `ReplaceOperator`, 164 `NegateCondition`, 126 `FlipBoolean`, 120 `ChangeConstant`, 107 `RemoveCall` and 64 `DefaultReturn`.

Not generated: 59 changes (70 before). Three are in `TalosStep.Gherkin` (14 before). `Dialect.cs:71` would replace the result of `TryGetValue` and leave an `out` parameter unassigned. `FeatureReader.cs:24` would remove the call to the validator, which leaves a constructor parameter unread, and the build treats that as an error. `Parser.cs:75` would turn `while (true)` into `while (false)`, which makes the rest of the loop unreachable. The other 56 are in the three other modules, and the count there did not change. Each one is listed with its line in `not-generated.json`. In `TalosStep.Core` that is still 7 of 75 changes, so 91% are kept.
## Growth for evidence capture

The rules did not change, so the version is still 3. `WindowsExecutor` and `ProtectedFrames` were split into a frame grabber, a masker, an image encoder, a store, a retention policy, a report, an evidence problem, a video verifier and the Windows window target and frame source. The catalog grew from 869 to 969 mutants, so no reduction needs a reason. The tool compared the two inventories: same rules, 348 IDs added, 248 removed. An ID depends on the position of the code, so moving code between files changes IDs.

| File | Before | After |
|---|---|---|
| `src/TalosStep/Windows/ProtectedFrames.cs` | 67 | 0 (removed) |
| `src/TalosStep/Windows/CaptureRules.cs` | 0 | 40 |
| `src/TalosStep/Windows/WindowCapture.cs` | 0 | 40 |
| `src/TalosStep/Evidence/Capture.cs` | 0 | 58 |
| `src/TalosStep/Evidence/EvidenceStore.cs` | 0 | 9 |
| `src/TalosStep/Evidence/Retention.cs` | 0 | 6 |
| `src/TalosStep/Evidence/EvidenceReport.cs` | 0 | 3 |
| `src/TalosStep/Evidence/EvidenceProblem.cs` | 0 | 1 |
| `src/TalosStep/Windows/WindowsExecutor.cs` | 65 | 62 |
| `src/TalosStep/Windows/RecordingSession.cs` | 22 | 30 |
| `src/TalosStep/Windows/FrameEncoder.cs` | 24 | 27 |
| `src/TalosStep/Windows/Desktop.cs` | 20 | 22 |

The module `TalosStep` has 521 mutants (421 before). The whole catalog has 351 `ReplaceOperator`, 170 `NegateCondition`, 140 `ChangeConstant`, 134 `FlipBoolean`, 108 `RemoveCall` and 66 `DefaultReturn`. Not generated: 61 changes (59 before). Thirty-four are in `TalosStep` (32 before). Eleven of them are in the evidence code: null checks and `!=` tests whose change breaks nullable flow (`WindowsExecutor.cs` 6 and `EvidenceProblem.cs` 4) and the `while (true)` of the recorder loop, which would make the rest unreachable (`RecordingSession.cs` 1). The other 27 are in the earlier adapter and settings code and did not change. Each one is listed with its line in `not-generated.json`. The other three modules are unchanged.
## Rules for the next change

- Raise `CatalogRules.Version` when an operator, its rule or the ID recipe changes.
- Run `inventory` with `--previous <earlier mutants.json>` before measuring. A smaller catalog stops with an error until this file, or another file passed with `--justification`, states the reason.
- Never remove a mutant to improve a score. Add a test instead.
