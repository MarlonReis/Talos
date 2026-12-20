using System.Collections.Immutable;
using System.Text.RegularExpressions;

namespace TalosStep.Gherkin;

/// <summary>Turns a validated tree into one independent case per scenario or per example row.</summary>
public interface ICaseExpander
{
    ImmutableArray<ScenarioCase> Expand(FeatureSyntax feature);
}

public sealed class CaseExpander : ICaseExpander
{
    private static readonly Regex _placeholder=new(@"<([\w.-]+)>",RegexOptions.CultureInvariant);
    private static readonly Regex _caseTag=new(@"^[A-Za-z]+-\d+$",RegexOptions.CultureInvariant);

    public ImmutableArray<ScenarioCase> Expand(FeatureSyntax feature) => new Run(feature).All();

    private sealed class Run(FeatureSyntax feature)
    {
        private readonly ImmutableArray<ScenarioCase>.Builder _cases=ImmutableArray.CreateBuilder<ScenarioCase>();
        private readonly HashSet<string> _ids=new(StringComparer.OrdinalIgnoreCase);

        public ImmutableArray<ScenarioCase> All()
        {
            foreach(var scenario in feature.Scenarios) Scenario(scenario,null);
            foreach(var rule in feature.Rules)
                foreach(var scenario in rule.Scenarios) Scenario(scenario,rule);
            return _cases.ToImmutable();
        }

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

        private static ImmutableArray<StepSyntax> StepsOf(BackgroundSyntax? background) =>
            background is null ? ImmutableArray<StepSyntax>.Empty : background.Steps;

        /// <summary>And, But and * continue the phase of the step before them. The first step of a list starts in Given.</summary>
        private static IEnumerable<(StepSyntax Syntax,string Phase)> Phases(ImmutableArray<StepSyntax> steps)
        {
            string phase="Given";
            foreach(var step in steps)
            {
                if(!Dialect.Continues(step.Keyword)) phase=step.Keyword;
                yield return (step,phase);
            }
        }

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
        private static string Substitute(string value,Location at,Dictionary<string,string> values,bool outline,bool xml) => !outline ? value :
            _placeholder.Replace(value,match=>values.TryGetValue(match.Groups[1].Value,out var actual) ? actual :
                xml && value.Contains("</"+match.Groups[1].Value+">",StringComparison.Ordinal) ? match.Value :
                throw Diagnostic.At(at,"Missing example column "+match.Groups[1].Value+"."));
    }
}
