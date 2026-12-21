namespace TalosStep.Gherkin;

/// <summary>Rules about the meaning of a tree that the grammar cannot express.</summary>
public interface ISyntaxValidator
{
    /// <summary>Checks a tree and stops at the first violation.</summary>
    /// <param name="feature">The tree to check.</param>
    /// <exception cref="FormatException">The tree breaks a rule. The message starts with <c>file(line,column)</c>.</exception>
    void Validate(FeatureSyntax feature);
}

/// <summary>The default rules: every scenario has steps, and every outline has examples with data and unique column names.</summary>
public sealed class SyntaxValidator : ISyntaxValidator
{
    /// <inheritdoc/>
    public void Validate(FeatureSyntax feature)
    {
        foreach(var scenario in feature.Scenarios.Concat(feature.Rules.SelectMany(rule=>rule.Scenarios)))
            Check(scenario);
    }

    /// <summary>Checks one scenario, inside or outside a rule.</summary>
    /// <param name="scenario">The scenario to check.</param>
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
