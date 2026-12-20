using System.Collections.Immutable;

namespace TalosStep.Gherkin;

/// <summary>One row of a Data Table or of an Examples block, with the position of the row in the file.</summary>
public sealed record TableRowSyntax(Location At,ImmutableArray<string> Cells);

/// <summary>A step as written. The tabular argument and the Doc String are kept apart because only one of them is allowed.</summary>
public sealed record StepSyntax(Location At,string Keyword,string Text,DocString? Document,ImmutableArray<TableRowSyntax> Table);

public sealed record BackgroundSyntax(Location At,string Keyword,string Name,ImmutableArray<string> Description,
    ImmutableArray<StepSyntax> Steps);

public sealed record ExamplesSyntax(Location At,string Keyword,string Name,ImmutableArray<string> Tags,
    ImmutableArray<string> Description,ImmutableArray<TableRowSyntax> Rows);

public sealed record ScenarioSyntax(Location At,string Keyword,bool IsOutline,string Name,ImmutableArray<string> Tags,
    ImmutableArray<string> Description,ImmutableArray<StepSyntax> Steps,ImmutableArray<ExamplesSyntax> Examples);

public sealed record RuleSyntax(Location At,string Keyword,string Name,ImmutableArray<string> Tags,
    ImmutableArray<string> Description,BackgroundSyntax? Background,ImmutableArray<ScenarioSyntax> Scenarios);

/// <summary>The immutable tree of one feature file. Scenarios outside any rule come first, followed by the rules in file order.</summary>
public sealed record FeatureSyntax(Location At,string Keyword,string Name,ImmutableArray<string> Tags,
    ImmutableArray<string> Description,BackgroundSyntax? Background,ImmutableArray<ScenarioSyntax> Scenarios,
    ImmutableArray<RuleSyntax> Rules);
