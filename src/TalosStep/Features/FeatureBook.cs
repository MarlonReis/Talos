using System.Collections.Immutable;
using System.Text;
using TalosStep.Gherkin;

namespace TalosStep;

/// <summary>
/// One feature file next to its code. It finds the step of every sentence before anything runs, and it writes the messages that a person
/// who does not program must be able to follow.
/// </summary>
internal sealed class FeatureBook
{
    /// <summary>The words of the fluent API for the operations that have another name inside a plan.</summary>
    private static readonly Dictionary<Operation,string> _commands=new()
    {
        [Operation.Display]="ShouldDisplay",[Operation.Missing]="ShouldNotDisplay",[Operation.Enabled]="ShouldBeEnabled",
        [Operation.Value]="ShouldHaveValue",[Operation.Screenshot]="CaptureScreenshot",[Operation.Window]="SwitchToWindow"
    };

    /// <summary>The name of the feature file.</summary>
    private readonly string _file;
    /// <summary>The name of the code file.</summary>
    private readonly string _code;
    /// <summary>The cases of the feature.</summary>
    private readonly ImmutableArray<ScenarioCase> _cases;
    /// <summary>The steps of the code.</summary>
    private readonly IReadOnlyList<StepDefinition> _steps;

    /// <summary>Joins a feature with its steps.</summary>
    /// <param name="file">The name of the feature file, without a folder.</param>
    /// <param name="text">The text of the feature.</param>
    /// <param name="steps">The steps of its code.</param>
    /// <exception cref="FormatException">The text is not a valid feature.</exception>
    internal FeatureBook(string file,string text,FeatureSteps steps)
    {
        (_file,_code,_steps)=(file,Path.ChangeExtension(file,".cs"),steps.Definitions);
        _cases=FeatureReader.Parse(text,file);
        var sentences=_cases.SelectMany(item=>item.Steps).ToArray();
        Warnings=[.._steps.Where(step=>!sentences.Any(sentence=>sentence.Phase==step.Phase && step.Matches(sentence)))
            .Select(step=>$"{_code}, line {step.Line}: no sentence of {_file} uses this step: {step.Phase} {step.Sentence}. Remove the step or correct its sentence.")];
    }

    /// <summary>One warning for each step that no sentence uses.</summary>
    internal ImmutableArray<string> Warnings {get;}

    /// <summary>Finds a case.</summary>
    /// <param name="id">The ID of the case.</param>
    /// <returns>The case.</returns>
    internal ScenarioCase Find(string id)=>_cases.Single(item=>item.Id==id);

    /// <summary>Finds the step of every sentence of a case. All the missing ones are reported together.</summary>
    /// <param name="item">The case.</param>
    /// <returns>Each sentence with its step, in order.</returns>
    /// <exception cref="FeatureProblem">A sentence has no step, has more than one, or does not fit its step.</exception>
    internal IReadOnlyList<(Step Sentence,StepDefinition Step)> Bind(ScenarioCase item)
    {
        var bound=new List<(Step,StepDefinition)>();
        var missing=new List<Step>();
        foreach(var sentence in item.Steps)
        {
            var found=_steps.Where(step=>step.Phase==sentence.Phase && step.Matches(sentence)).ToArray();
            if(found.Length>1)
                throw new FeatureProblem($"{Place(sentence)}{Environment.NewLine}{_code} has more than one step for this sentence, in the lines {string.Join(" and ",found.Select(step=>step.Line))}. Keep only one.");
            if(found.Length==0) missing.Add(sentence);
            else
            {
                CheckShape(sentence,found[0]);
                bound.Add((sentence,found[0]));
            }
        }
        if(missing.Count>0) throw new FeatureProblem(Missing(missing));
        return bound;
    }

    /// <summary>Adds the commands of sentences that already have their steps.</summary>
    /// <param name="plan">Receives the commands.</param>
    /// <param name="item">The case.</param>
    /// <param name="bound">The sentences with their steps.</param>
    /// <exception cref="FeatureProblem">The code of a step failed.</exception>
    internal void AddTo(BusinessPlan plan,ScenarioCase item,IReadOnlyList<(Step Sentence,StepDefinition Step)> bound)
    {
        foreach(var pair in bound)
        {
            var (sentence,step)=pair;
            var origin=new StepOrigin(sentence.Phase,sentence.Text,sentence.Origin.File,sentence.Origin.Line,item.Example?.Line,item.Origin.Line);
            try {step.AddTo(plan,origin,sentence);}
            catch(Exception failure) {throw new FeatureProblem($"{Place(sentence)}{Environment.NewLine}The step in {_code}, line {step.Line}, failed: {failure.Message}",failure);}
        }
    }

    /// <summary>Describes a run: one line for each command, with the line of the feature file it came from.</summary>
    /// <param name="item">The case.</param>
    /// <param name="result">The result of the run.</param>
    /// <returns>The lines, joined.</returns>
    internal string Describe(ScenarioCase item,RunResult result)
    {
        var text=new StringBuilder(item.Id).Append(" - ").Append(item.Title);
        foreach(var step in result.Steps)
            text.AppendLine().Append("  ").Append(_file).Append(':').Append(step.Origin.Line).Append("  ").Append(step.Origin.Keyword).Append(' ').Append(step.Origin.Text)
                .Append("  =>  ").Append(Name(step)).Append("  [").Append(step.State).Append(']');
        return text.ToString();
    }

    /// <summary>Explains a run that did not pass.</summary>
    /// <param name="result">The result of the run.</param>
    /// <returns>The line of the feature file, the command that failed and the reason. Null when the run passed.</returns>
    internal string? Explain(RunResult result)
    {
        if(result.Status==Outcome.Passed) return null;
        string reason=result.Error?.Message ?? result.Status.ToString();
        if(result.Steps.LastOrDefault() is not { State: not "Passed" } step) return $"{_file}: the scenario could not run. {reason}";
        string limit=result.Status==Outcome.TimedOut ? "did not happen in time" : "failed";
        return $"{_file}, line {step.Origin.Line}: {step.Origin.Keyword} {step.Origin.Text}{Environment.NewLine}{Name(step)} {limit}. {reason}";
    }

    /// <summary>Writes a command as the code does.</summary>
    /// <param name="step">The command that ran.</param>
    /// <returns>The method and its control.</returns>
    private static string Name(StepEvent step)=>$"{_commands.GetValueOrDefault(step.Operation,step.Operation.ToString())} \"{step.Selector}\"";

    /// <summary>Writes where a sentence is.</summary>
    /// <param name="sentence">The sentence.</param>
    /// <returns>The file, the line and the sentence.</returns>
    private string Place(Step sentence)=>$"{_file}, line {sentence.Origin.Line}: {sentence.Keyword} {sentence.Text}";

    /// <summary>Lists the sentences without a step and the lines of code that they need.</summary>
    /// <param name="missing">The sentences.</param>
    /// <returns>The message.</returns>
    private string Missing(List<Step> missing)
    {
        var text=new StringBuilder();
        foreach(var sentence in missing)
        {
            text.Append(Place(sentence)).AppendLine().Append("This sentence has no step");
            var other=_steps.FirstOrDefault(step=>step.Matches(sentence));
            text.AppendLine(other==null ? "." : $" for {sentence.Phase}. Line {other.Line} of {_code} has it as {other.Phase}.");
        }
        text.Append("Add to ").Append(_code).Append(':');
        foreach(string line in missing.Select(StepDefinition.Suggest).Distinct()) text.AppendLine().Append("    ").Append(line);
        return text.ToString();
    }

    /// <summary>Compares what a sentence gives with what its step takes.</summary>
    /// <param name="sentence">The sentence.</param>
    /// <param name="step">Its step.</param>
    /// <exception cref="FeatureProblem">They do not fit.</exception>
    private void CheckShape(Step sentence,StepDefinition step)
    {
        int given=step.Read(sentence).Length;
        string? problem=
            step.EachRow && sentence.Table.Length<2 ? $"{step.Phase}EachRow needs a table with a header and at least one row below the sentence." :
            !step.EachRow && sentence.Table.Length>0 ? $"The sentence has a table. Use {step.Phase}EachRow, which runs once for each row." :
            given!=step.Values ? $"The sentence gives {given} value(s) and the step takes {step.Values}. Write one name for each value after \"{(step.EachRow ? "row" : "screen")}\"." : null;
        if(problem!=null) throw new FeatureProblem($"{Place(sentence)}{Environment.NewLine}{_code}, line {step.Line}: {problem}");
    }
}
