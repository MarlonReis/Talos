# Prompt 09 implementation report

## Changed files

- `tests/TalosStep.Windows.Tests/XmlValidationCases.cs`: use a distinct synthetic XML filename for every XML case and log the case ID, feature line, Examples line, attempt ID, outcome, manifest and attached artifact paths.
- `tests/TalosStep.Windows.Tests/XmlStepDefinitions.cs`: add `XmlValidatorPage` to map the business values `accepted`, `rejected` and `invalid XML` to the exact UI Automation labels.
- `tests/TalosStep.Windows.Tests/FeatureSuiteTests.cs`: assert one Validate command per case, check the page mapping and use case-specific temporary filenames.
- `tests/TalosStep.Windows.Tests/ContractTests.cs`: check a framework validation message under en-US and pt-BR.
- `tests/TalosStep.Core.Tests/IdentityTests.cs` and `CoverageVerifierTests.cs`: allow class-level parallel execution for independent core tests and isolate culture-sensitive classes.
- `tests/TalosStep.Windows.Tests/WindowsTests.cs`, `LifecycleCoverageTests.cs` and `RecoveryTests.cs`: add the controlled assertion failure, missing readiness dependency and failed post-execution command to the separately filtered `Proof` run.
- `docs/test-inventory.json`: expect 469 Windows results and three `Proof` results after the added tests and culture rows.
- `docs/requirement-tests.json`: map all five XML IDs and the page-label mapping test to T06, all five IDs to T22, and the discovery/click assertions to T29.
- `README.md`: clarify the previous validation record, add exact complete and per-ID local commands, expected XML outcomes, MTP runner use, evidence paths and cleanup instructions.
- `docs/acceptance.md`: update XML coverage descriptions and record current host limitations without claiming coverage or mutation completion.

## Commands and results

| Command | Result |
|---|---|
| `dotnet build TalosStep.slnx -c Release --no-restore` | Blocked: Windows targeting requires `EnableWindowsTargeting` on macOS (`NETSDK1100`). |
| `dotnet build TalosStep.slnx -c Release --no-restore -p:EnableWindowsTargeting=true` | Blocked: existing NuGet assets refer to the unavailable Windows Visual Studio fallback package folder. |
| `dotnet build tests/TalosStep.Core.Tests/TalosStep.Core.Tests.csproj -c Release --no-restore` | Failed before compilation: `MSTest.Sdk/4.5.3` was unavailable and `api.nuget.org` could not be reached. |
| `dotnet run --project tools/TalosStep.Build -c Release -- core` | Restore could not complete because NuGet was unreachable; no TRX was produced. |
| `dotnet tools/TalosStep.Generator/bin/Release/net10.0/TalosStep.Generator.dll support /tmp/talos-prompt09-generated.cs` | Passed: generator completed. The generated source contains exactly XML-001 through XML-005, one Smoke and four Negative categories. |
| Python JSON checks of `docs/test-inventory.json` and `docs/requirement-tests.json` | Passed: valid JSON, 469 Windows results, three Proof cases and all five XML IDs mapped to T06 and T22. |
| Search of the changed C# and documentation for introduced Portuguese framework terms | Passed: no matches. |

MSTest cases completed: **0 passed, 0 failed, 0 skipped**; no test run completed because the test runner could not be restored. The source generator, JSON checks and language scan above passed. The XML cases, their five isolated filters, the WPF simulator, lifecycle checks, and three `Proof` cases require an interactive Windows host and remain Pending. The logo was inspected: `docs/assets/talosstep-logo.png` is a transparent PNG showing the navy helmet and bronze mark; the root README references it with the required relative path and width 320.

## Coverage and mutation

Current-revision coverage: **not measured**. Line, method, block and branch numerators and denominators: **unavailable**. No 100% claim is made.

Current-revision mutation campaign: **not run**. Mutant counts by state (killed, survived, invalid, timeout, uncovered): **unavailable**. No mutation score is claimed.

The historical validation files describe an earlier measured revision; they are not evidence for this change. Run the documented Windows suite, coverage gate and isolated mutation campaign, then replace these Pending values with reports from the current revision.
