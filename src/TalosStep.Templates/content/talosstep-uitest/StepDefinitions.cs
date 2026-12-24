using TalosStep;
using TalosStep.Core;
using TalosStep.Gherkin;

namespace PROJECT_NAMESPACE;

/// <summary>Connects the sentences of the feature files to the application. A definition adds commands to a plan; the plan runs later.</summary>
internal static class StepDefinitions
{
    internal static Bindings<BusinessPlan> Create() => new Bindings<BusinessPlan>()
        .Define("the application is open", (plan, step) => { })
        .Define("I keep a picture of the window", (plan, step) => plan.Act(From(step), ui => ui.CaptureScreenshot("window")))
        .Define("I fill \"(.+)\" with \"(.*)\"", (match, step) => (Control: match.Groups[1].Value, Text: match.Groups[2].Value, Step: step),
            (plan, input, token) => Add(() => plan.Act(From(input.Step), ui => ui.Fill(input.Control, input.Text))))
        .Define("I click \"(.+)\"", (match, step) => (Control: match.Groups[1].Value, Step: step),
            (plan, input, token) => Add(() => plan.Act(From(input.Step), ui => ui.Click(input.Control))))
        .Define("I see \"(.+)\"", (match, step) => (Text: match.Groups[1].Value, Step: step),
            (plan, input, token) => Add(() => plan.Check(From(input.Step), ui => ui.ShouldDisplay(input.Text))));

    private static StepOrigin From(Step step) => new(step.Phase, step.Text, step.Origin.File, step.Origin.Line);

    private static Task Add(Action command)
    {
        command();
        return Task.CompletedTask;
    }
}
