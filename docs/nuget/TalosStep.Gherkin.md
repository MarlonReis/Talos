![TalosStep](https://raw.githubusercontent.com/MarlonReis/Talos/main/docs/assets/talosstep-logo.png)

# TalosStep.Gherkin

**Every step verified.** Reads English Gherkin feature files, expands every scenario and example row into a case, and binds each step to typed code. It starts nothing and has no package dependencies.

Part of the [TalosStep](https://www.nuget.org/packages/TalosStep.Windows) testing framework, and usable on its own on Windows, Linux and macOS.

## Install

```powershell
dotnet add package TalosStep.Gherkin
```

Targets `net10.0`.

## Parse and bind

```cs
using System.Globalization;
using TalosStep.Gherkin;

var feature = FeatureReader.Parse("Feature: Count\nScenario: Submit\nWhen I submit 1 file").Single();
var recorded = new List<int>();

var bindings = new Bindings<List<int>>()
    .Define(@"I submit (\d+) file",
        (match, step) => int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture),   // typed argument
        (values, count, token) =>
        {
            token.ThrowIfCancellationRequested();
            values.Add(count);
            return Task.CompletedTask;
        });

await bindings.Resolve(feature)(recorded, default);   // recorded is now [1]
```

`FeatureReader.Read(path)` reads a file instead of a string. Each `ScenarioCase` carries its ID, title, tags, steps and the file, line and column of every step, so a report can point back to the source.

## A feature file

```gherkin
# language: en
@Desktop @XML
Feature: XML document validation

  Background:
    Given the XML validator is ready

  Rule: Only well-formed Demo documents with a non-empty id are accepted

    @Smoke @XML-001
    Scenario: Accept a valid XML document
      Given I have a valid XML document
      When I validate the file
      Then the document is accepted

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

      Examples: Invalid documents
        | caseId  | problem            | content          |
        | XML-002 | an empty id        | <Demo id="" />   |
        | XML-003 | an unexpected root | <Other id="1" /> |
```

`Background` runs before every case, each `Examples` row is a separate case with its own ID, and tags are merged from the feature, rule and scenario.

## Supported syntax

- English is the only dialect. A directive, if present, must be the first line and must be `# language: en`.
- Feature, Rule, Background, Scenario, Scenario Outline, Examples, Data Tables, Doc Strings and tags, with the aliases `Business Need`, `Ability`, `Example`, `Scenario Template` and `Scenarios`.
- A case ID is safe as a folder name: letters, digits, dots, underscores and hyphens, starting with a letter or digit.
- Step text is only matched against registered patterns. It is never compiled, evaluated or passed to a shell.
- Errors name the file, line and column, for example `file(1,1): Unsupported dialect 'fr'. Only 'en' is supported.`

## Pipeline

`FeaturePipeline` is made of replaceable stages: `FeatureLexer`, `FeatureParser`, `SyntaxValidator` and `CaseExpander`, then `Bindings<T>` to resolve steps. An undefined or ambiguous step, a blank or repeated case ID and an argument that cannot be converted are reported before anything runs.

## Generate MSTest cases

`SuiteGenerator.Generate(featureFiles, suiteNamespace, baseType)` writes one test class per feature file and one test method per case, with every tag and case ID as a test category. The output depends only on the files, so it is stable across builds. `SuiteGenerator.WriteIfChanged(path, text)` writes it only when it changed.

## Learn more

- [Gherkin guide](https://github.com/MarlonReis/Talos#bdd)
- [Issues](https://github.com/MarlonReis/Talos/issues)

The parser has not passed a complete upstream Gherkin conformance suite.
