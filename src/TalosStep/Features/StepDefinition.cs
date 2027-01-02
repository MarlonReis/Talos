using System.Globalization;
using System.Text.RegularExpressions;

namespace TalosStep;

/// <summary>A mistake in a feature file or in its code, told in words that say where it is and what to do.</summary>
/// <param name="message">The whole message.</param>
/// <param name="inner">The exception behind it, or null.</param>
internal sealed class FeatureProblem(string message,Exception? inner=null) : Exception(message,inner) { }

/// <summary>One step of the code: its sentence, its place and what it adds to a plan.</summary>
internal sealed class StepDefinition
{
    /// <summary>Finds a text in quotation marks or a whole number in a sentence of a feature file.</summary>
    private static readonly Regex _value=new("\"[^\"]*\"|(?<![\\w.,])[+-]?\\d+(?![\\w]|[.,]\\d)",RegexOptions.CultureInvariant);

    /// <summary>Matches the whole sentence and captures its values.</summary>
    private readonly Regex _pattern;
    /// <summary>Adds the commands of the step to a plan.</summary>
    private readonly Action<BusinessPlan,StepOrigin,StepValue[],StepRow?> _add;

    /// <summary>Creates a step.</summary>
    /// <param name="phase"><c>Given</c>, <c>When</c> or <c>Then</c>.</param>
    /// <param name="sentence">The sentence, with <c>{string}</c> and <c>{int}</c>.</param>
    /// <param name="line">The line in the code.</param>
    /// <param name="values">How many values the code takes.</param>
    /// <param name="eachRow">True when the code runs once for each row of a table.</param>
    /// <param name="add">Adds the commands of the step to a plan.</param>
    internal StepDefinition(string phase,string sentence,int line,int values,bool eachRow,Action<BusinessPlan,StepOrigin,StepValue[],StepRow?> add)
    {
        (Phase,Sentence,Line,Values,EachRow,_add)=(phase,sentence.Trim(),line,values,eachRow,add);
        // Only the two placeholders have a meaning. Everything else is compared literally.
        string pattern=Regex.Escape(Sentence).Replace(@"\{string}","\"([^\"]*)\"",StringComparison.Ordinal).Replace(@"\{int}",@"([+-]?\d+)",StringComparison.Ordinal);
        _pattern=new(@"\A"+pattern+@"\z",RegexOptions.CultureInvariant);
    }

    /// <summary><c>Given</c>, <c>When</c> or <c>Then</c>.</summary>
    internal string Phase {get;}
    /// <summary>The sentence, with its placeholders.</summary>
    internal string Sentence {get;}
    /// <summary>The line in the code.</summary>
    internal int Line {get;}
    /// <summary>How many values the code takes.</summary>
    internal int Values {get;}
    /// <summary>True when the code runs once for each row of a table.</summary>
    internal bool EachRow {get;}

    /// <summary>Tells whether this step belongs to a sentence, whatever its keyword.</summary>
    /// <param name="step">The sentence of the feature file.</param>
    /// <returns>True when the text matches.</returns>
    internal bool Matches(Gherkin.Step step)=>_pattern.IsMatch(step.Text);

    /// <summary>Reads the values of a sentence: the ones in the text first, and then the Doc String.</summary>
    /// <param name="step">The sentence of the feature file.</param>
    /// <returns>The values, in order.</returns>
    internal StepValue[] Read(Gherkin.Step step)
    {
        var values=_pattern.Match(step.Text).Groups.Values.Skip(1).Select(group=>new StepValue(group.Value));
        return step.Document is { } document ? [..values,new StepValue(document.Text)] : [..values];
    }

    /// <summary>Adds the commands of the step to a plan, once or once for each row.</summary>
    /// <param name="plan">Receives the commands.</param>
    /// <param name="origin">Where the sentence is.</param>
    /// <param name="step">The sentence of the feature file.</param>
    internal void AddTo(BusinessPlan plan,StepOrigin origin,Gherkin.Step step)
    {
        var values=Read(step);
        if(!EachRow) _add(plan,origin,values,null);
        else foreach(var cells in step.Table.Skip(1)) _add(plan,origin,values,new(step.Table[0],cells));
    }

    /// <summary>Writes the line of code that a sentence needs, ready to paste.</summary>
    /// <param name="step">The sentence of the feature file.</param>
    /// <returns>One line of C# that compiles.</returns>
    internal static string Suggest(Gherkin.Step step)
    {
        int count=0;
        string sentence=_value.Replace(step.Text,match=>
        {
            count++;
            return match.Value[0]=='"' ? "{string}" : "{int}";
        });
        if(step.Document!=null) count++;
        bool table=step.Table.Length>0;
        string[] names=[..Enumerable.Range(1,count).Select(number=>count==1 ? "value" : "value"+number.ToString(CultureInfo.InvariantCulture))];
        string[] inputs=["screen",..table ? ["row"] : Array.Empty<string>(),..names];
        string shown=table ? $"row[{Quote(step.Table[0][0])}]" : names.LastOrDefault() ?? "\"text on the screen\"";
        string command=step.Phase=="Then" ? $"screen.ShouldDisplay({shown})" : table || count>0 ? $"screen.Fill(\"#ControlId\", {shown})" : "screen.Click(\"#ControlId\")";
        string parameters=inputs.Length==1 ? inputs[0] : "("+string.Join(", ",inputs)+")";
        return $".{step.Phase}{(table ? "EachRow" : "")}({Quote(sentence)}, {parameters} => {command})";
    }

    /// <summary>Writes a text as a C# string.</summary>
    /// <param name="text">One line of text.</param>
    /// <returns>The text with its quotation marks.</returns>
    private static string Quote(string text)=>"\""+text.Replace("\\","\\\\",StringComparison.Ordinal).Replace("\"","\\\"",StringComparison.Ordinal)+"\"";
}
