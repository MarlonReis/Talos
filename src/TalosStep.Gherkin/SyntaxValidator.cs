namespace TalosStep.Gherkin;

/// <summary>Rules about the meaning of a tree that the grammar cannot express.</summary>
public interface ISyntaxValidator
{
    /// <summary>Throws a located <see cref="FormatException"/> for the first violation.</summary>
    void Validate(FeatureSyntax feature);
}

public sealed class SyntaxValidator : ISyntaxValidator
{
    public void Validate(FeatureSyntax feature)
    {
        foreach(var scenario in feature.Scenarios.Concat(feature.Rules.SelectMany(rule=>rule.Scenarios)))
            Check(scenario);
    }

    private static void Check(ScenarioSyntax scenario)
    {
        if(scenario.Steps.IsEmpty) throw Diagnostic.At(scenario.At,"Scenario has no steps.");
        if(!scenario.IsOutline) return;
        if(scenario.Examples.IsEmpty) throw Diagnostic.At(scenario.At,"Outline has no examples.");
        foreach(var group in scenario.Examples)
        {
            if(group.Rows.Length<2) throw Diagnostic.At(group.At,"Examples require headers and data.");
            var names=group.Rows[0].Cells;
            if(names.Any(string.IsNullOrWhiteSpace) || names.Distinct().Count()!=names.Length)
                throw Diagnostic.At(group.At,"Blank or duplicate example name.");
        }
    }
}
