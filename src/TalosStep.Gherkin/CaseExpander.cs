using System.Collections.Immutable;
using System.Text.RegularExpressions;

namespace TalosStep.Gherkin;

/// <summary>Turns a validated tree into one independent case per scenario or per example row.</summary>
public interface ICaseExpander
{
    /// <summary>Creates the cases of a feature.</summary>
    /// <param name="feature">A tree that an <see cref="ISyntaxValidator"/> already accepted.</param>
    /// <returns>The cases in file order. The steps of a case include its backgrounds.</returns>
    /// <exception cref="FormatException">A placeholder has no column, or a case ID is blank or repeated.</exception>
    ImmutableArray<ScenarioCase> Expand(FeatureSyntax feature);
}

/// <summary>The default expander. It adds the backgrounds, replaces the placeholders and gives each case an ID.</summary>
/// <remarks>
/// <para>
/// The ID of a case is the value of its <c>caseId</c> column. Without that column it is the first tag such as <c>@XML-001</c>. Without
/// that tag it is made from the file name, the line of the scenario and the line of the row.
/// </para>
/// <para>
/// <b>Tip:</b> Give every scenario a tag, and every outline a <c>caseId</c> column. An ID made from line numbers changes when the file
/// is edited. A tag alone is not enough for an outline with several rows, because its rows would share the ID.
/// </para>
/// </remarks>
public sealed class CaseExpander : ICaseExpander
{
    /// <summary>Matches a placeholder such as <c>&lt;name&gt;</c>.</summary>
    private static readonly Regex _placeholder=new(@"<([\w.-]+)>",RegexOptions.CultureInvariant);
    /// <summary>Matches a tag that is a case ID, such as <c>XML-001</c>.</summary>
    private static readonly Regex _caseTag=new(@"^[A-Za-z]+-\d+$",RegexOptions.CultureInvariant);

    /// <inheritdoc/>
    public ImmutableArray<ScenarioCase> Expand(FeatureSyntax feature) => new Run(feature).All();

    /// <summary>The state of one expansion. A new instance for each feature keeps the expander free of shared state.</summary>
    /// <param name="feature">The feature to expand.</param>
    private sealed class Run(FeatureSyntax feature)
    {
        /// <summary>The cases created so far.</summary>
        private readonly ImmutableArray<ScenarioCase>.Builder _cases=ImmutableArray.CreateBuilder<ScenarioCase>();
        /// <summary>The IDs in use. Letter case does not make an ID different, because the ID names a folder.</summary>
        private readonly HashSet<string> _ids=new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Expands the scenarios of the feature and then those of each rule.</summary>
        /// <returns>Every case, in file order.</returns>
        public ImmutableArray<ScenarioCase> All()
        {
            foreach(var scenario in feature.Scenarios) Scenario(scenario,null);
            foreach(var rule in feature.Rules)
                foreach(var scenario in rule.Scenarios) Scenario(scenario,rule);
            return _cases.ToImmutable();
        }

        /// <summary>Adds one case for a plain scenario, or one for each examples row of an outline.</summary>
        /// <param name="scenario">The scenario to expand.</param>
        /// <param name="rule">The rule that contains it, or null.</param>
        private void Scenario(ScenarioSyntax scenario,RuleSyntax? rule)
        {
            // The feature background runs first, then the rule background, then the scenario itself.
            var steps=Phases(StepsOf(feature.Background)).Concat(Phases(StepsOf(rule?.Background)))
                .Concat(Phases(scenario.Steps)).ToImmutableArray();
            var tags=feature.Tags.Concat(rule is null ? ImmutableArray<string>.Empty : rule.Tags).Concat(scenario.Tags).ToImmutableArray();
            if(!scenario.IsOutline)
            {
                Add(scenario,rule,steps,null,tags,[]);
                return;
            }
            foreach(var group in scenario.Examples)
            {
                var columns=group.Rows[0].Cells;
                foreach(var row in group.Rows.Skip(1))
                    Add(scenario,rule,steps,row.At,[..tags,..group.Tags],
                        columns.Zip(row.Cells).ToDictionary(pair=>pair.First,pair=>pair.Second));
            }
        }

        /// <summary>The steps of a background, or none when there is no background.</summary>
        /// <param name="background">The background, or null.</param>
        /// <returns>The steps, never a default array.</returns>
        private static ImmutableArray<StepSyntax> StepsOf(BackgroundSyntax? background) =>
            background is null ? ImmutableArray<StepSyntax>.Empty : background.Steps;

        /// <summary>And, But and * continue the phase of the step before them. The first step of a list starts in Given.</summary>
        /// <param name="steps">The steps of one background or scenario.</param>
        /// <returns>Each step with <c>Given</c>, <c>When</c> or <c>Then</c>.</returns>
        private static IEnumerable<(StepSyntax Syntax,string Phase)> Phases(ImmutableArray<StepSyntax> steps)
        {
            string phase="Given";
            foreach(var step in steps)
            {
                if(!Dialect.Continues(step.Keyword)) phase=step.Keyword;
                yield return (step,phase);
            }
        }

        /// <summary>Adds one case after giving it an ID and replacing its placeholders.</summary>
        /// <param name="scenario">The scenario of the case.</param>
        /// <param name="rule">The rule that contains it, or null.</param>
        /// <param name="steps">The steps with their phases, backgrounds first.</param>
        /// <param name="example">The position of the examples row, or null.</param>
        /// <param name="tags">The tags of the feature, rule, scenario and examples block.</param>
        /// <param name="values">The value of each column. It is empty for a plain scenario.</param>
        private void Add(ScenarioSyntax scenario,RuleSyntax? rule,ImmutableArray<(StepSyntax Syntax,string Phase)> steps,
            Location? example,ImmutableArray<string> tags,Dictionary<string,string> values)
        {
            bool outline=scenario.IsOutline;
            var labels=tags.Distinct().ToImmutableArray();
            string id=values.GetValueOrDefault("caseId") ?? labels.FirstOrDefault(tag=>_caseTag.IsMatch(tag))
                ?? $"{Path.GetFileNameWithoutExtension(feature.At.File)}-{scenario.At.Line}-{example?.Line??0}";
            if(string.IsNullOrWhiteSpace(id) || !_ids.Add(id)) throw Diagnostic.At(example??scenario.At,"Blank or duplicate case ID.");
            var expanded=steps.Select(item=>Expand(item.Syntax,item.Phase,values,outline)).ToImmutableArray();
            _cases.Add(new(id,feature.Name,rule?.Name,Substitute(scenario.Name,scenario.At,values,outline,false),scenario.At,example,labels,expanded));
        }

        /// <summary>Creates the final step, with the placeholders replaced in its text, table and Doc String.</summary>
        /// <param name="step">The step as written.</param>
        /// <param name="phase">The phase it belongs to.</param>
        /// <param name="values">The value of each column.</param>
        /// <param name="outline">True when placeholders must be replaced.</param>
        /// <returns>The step of the case.</returns>
        private static Step Expand(StepSyntax step,string phase,Dictionary<string,string> values,bool outline)
        {
            string Text(string value,bool xml=false) => Substitute(value,step.At,values,outline,xml);
            var document=step.Document is { } doc ? doc with {Text=Text(doc.Text,doc.ContentType=="xml")} : null;
            var table=step.Table.Select(row=>row.Cells.Select(cell=>Text(cell)).ToImmutableArray()).ToImmutableArray();
            return new(step.Keyword,phase,Text(step.Text),step.At,document,table);
        }

        /// <summary>
        /// Replaces each placeholder once. A value that itself looks like a placeholder is not expanded again.
        /// In an XML Doc String, markup that has a closing tag of the same name stays as written.
        /// </summary>
        /// <param name="value">The text that may hold placeholders.</param>
        /// <param name="at">The position named in an error.</param>
        /// <param name="values">The value of each column.</param>
        /// <param name="outline">False returns the text as it is.</param>
        /// <param name="xml">True for the text of an XML Doc String.</param>
        /// <returns>The text with its placeholders replaced.</returns>
        private static string Substitute(string value,Location at,Dictionary<string,string> values,bool outline,bool xml) => !outline ? value :
            _placeholder.Replace(value,match=>values.TryGetValue(match.Groups[1].Value,out var actual) ? actual :
                xml && value.Contains("</"+match.Groups[1].Value+">",StringComparison.Ordinal) ? match.Value :
                throw Diagnostic.At(at,"Missing example column "+match.Groups[1].Value+"."));
    }
}
