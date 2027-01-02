![TalosStep](https://raw.githubusercontent.com/MarlonReis/Talos/main/docs/assets/talosstep-logo.png)

# TalosStep.MSTest

**Every step verified.** Turns English Gherkin feature files into MSTest cases when the project is built, and attaches the evidence of an attempt to its test result.

Part of the [TalosStep](https://www.nuget.org/packages/TalosStep.Windows) testing framework.

## Install

```powershell
dotnet add package TalosStep.MSTest
```

Targets `net10.0`. It depends on `MSTest.TestFramework` and `TalosStep`. To start from a complete project, use [TalosStep.Templates](https://www.nuget.org/packages/TalosStep.Templates).

## One `.feature`, one `.cs`

Put a code file with the same name next to the feature file. The name connects them.

```cs
// Features/Discount.cs is the code of Features/Discount.feature
public class Discount : FeatureTest
{
    protected override void Steps(FeatureSteps steps) => steps
        .Given("the coupon is {string}", (screen, coupon) => screen.Fill("#Coupon", coupon))
        .When("I calculate the total", screen => screen.Click("#Calculate"))
        .Then("I see the total {string}", (screen, total) => screen.ShouldDisplay("Total: " + total));
}
```

Write the settings once for the whole project:

```cs
public class Setup : TalosSetup
{
    protected override void Configure(SuiteBuilder suite) => suite
        .Application("Shop.exe")
        .MainWindow("Discount calculator");
}
```

`FeatureTest` is in `TalosStep.MSTest`. `FeatureSteps`, `TalosSetup` and `SuiteBuilder` are in `TalosStep`.

## Run every case with your own base class

To share steps between features, use `Bindings<T>` and one base class. Add a `.feature` file to the project. The next build writes one test class for each file and one test method for each scenario and example row. Every tag and case ID is a test category. One base class decides how a case runs:

```cs
using TalosStep.MSTest;

public abstract class DesktopSuite : FeatureSuite
{
    protected override async Task RunCaseAsync(string file, string id)
    {
        var item = Load(file, id);
        var plan = suite.BusinessCase(id);
        await steps.Bind(item).RunAsync(plan, TestContext.CancellationToken);
        var result = await plan.TryRunAsync(TestContext.CancellationToken);
        MsTestEvidence.Attach(TestContext, result);
        Assert.AreEqual(Outcome.Passed, result.Status);
    }
}
```

```xml
<TalosStepSuiteBaseType>MyApp.Tests.DesktopSuite</TalosStepSuiteBaseType>
```

`MsTestEvidence.Attach` attaches only files that exist, that the manifest lists, that are in the folder of the attempt and whose content matches their extension.

## Build properties

| Property | Default | Meaning |
|---|---|---|
| `TalosStepGenerateSuites` | `true` | `false` turns the generator off |
| `TalosStepEnableDefaultFeatures` | `true` | `false` stops the search for `*.feature` files. Add `TalosStepFeature` items yourself |
| `TalosStepCopyFeatures` | `true` | Copies each feature file to `Features/` in the output folder, where `FeatureSuite.Load` reads it |
| `TalosStepSuiteNamespace` | `$(RootNamespace)` | The namespace of the generated classes |
| `TalosStepSuiteBaseType` | `global::TalosStep.MSTest.FeatureSuite` | The base class of the generated classes |
| `TalosStepSuiteFile` | `obj/.../TalosStep.FeatureSuites.g.cs` | The generated file |
| `TalosStepPairedSuiteFile` | `obj/.../TalosStep.FeatureTests.g.cs` | The generated file of the features with their own code |
| `TalosStepGeneratorPath` | inside the package | The generator to run |

Two feature files without their own code cannot have the same name, because the class and the copy in `Features/` take it. Features with their own code can, when each folder has its own namespace. The generator runs only when a feature file, a property or the generator changed.

## Build errors

A problem names the file, line and column, so an editor opens it at the right place: `C:\Tests\Login.feature(12,5): error TALOSSTEP001: Inconsistent step table.`

| Code | Meaning |
|---|---|
| `TALOSSTEP000` | No test was generated, because of the problems listed before it |
| `TALOSSTEP001` | A feature file is not valid |
| `TALOSSTEP002` | A case ID, class or method is repeated, or there is no case |
| `TALOSSTEP003` | A property is not valid |
| `TALOSSTEP004` | The generator could not run |
| `TALOSSTEP005` | A feature file has no code file next to it |
| `TALOSSTEP006` | The code file does not have the class with the name of the feature |
| `TALOSSTEP007` | A warning: no sentence of the feature uses a step of its code |

## Learn more

- [Gherkin guide](https://github.com/MarlonReis/Talos#bdd)
- [Issues](https://github.com/MarlonReis/Talos/issues)
