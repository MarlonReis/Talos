using System.Collections.Immutable;

namespace TalosStep.Gherkin;

/// <summary>One row of a Data Table or of an Examples block, with the position of the row in the file.</summary>
/// <param name="At">The position of the row.</param>
/// <param name="Cells">The cells, trimmed and with their escapes resolved.</param>
public sealed record TableRowSyntax(Location At,ImmutableArray<string> Cells);

/// <summary>A step as written. The tabular argument and the Doc String are kept apart because only one of them is allowed.</summary>
/// <param name="At">The position of the step.</param>
/// <param name="Keyword">The keyword as written.</param>
/// <param name="Text">The sentence. It may still hold placeholders.</param>
/// <param name="Document">The Doc String, or null.</param>
/// <param name="Table">The rows of the data table, or an empty array.</param>
public sealed record StepSyntax(Location At,string Keyword,string Text,DocString? Document,ImmutableArray<TableRowSyntax> Table);

/// <summary>The steps that run before every scenario of a feature or rule.</summary>
/// <param name="At">The position of the header.</param>
/// <param name="Keyword">The keyword as written.</param>
/// <param name="Name">The name after the colon. It may be empty.</param>
/// <param name="Description">The lines of free text below the header.</param>
/// <param name="Steps">The steps, in order.</param>
public sealed record BackgroundSyntax(Location At,string Keyword,string Name,ImmutableArray<string> Description,
    ImmutableArray<StepSyntax> Steps);

/// <summary>One examples block of an outline. The first row holds the column names.</summary>
/// <param name="At">The position of the header.</param>
/// <param name="Keyword">The keyword as written.</param>
/// <param name="Name">The name after the colon. It may be empty.</param>
/// <param name="Tags">The tags of this block. Only the cases of this block get them.</param>
/// <param name="Description">The lines of free text below the header.</param>
/// <param name="Rows">The column names followed by one row for each case.</param>
public sealed record ExamplesSyntax(Location At,string Keyword,string Name,ImmutableArray<string> Tags,
    ImmutableArray<string> Description,ImmutableArray<TableRowSyntax> Rows);

/// <summary>A scenario or a scenario outline as written.</summary>
/// <param name="At">The position of the header.</param>
/// <param name="Keyword">The keyword as written.</param>
/// <param name="IsOutline">True for an outline, which has examples and placeholders.</param>
/// <param name="Name">The name after the colon.</param>
/// <param name="Tags">The tags of the scenario itself, without inherited ones.</param>
/// <param name="Description">The lines of free text below the header.</param>
/// <param name="Steps">The steps, in order.</param>
/// <param name="Examples">The examples blocks. It is empty for a plain scenario.</param>
public sealed record ScenarioSyntax(Location At,string Keyword,bool IsOutline,string Name,ImmutableArray<string> Tags,
    ImmutableArray<string> Description,ImmutableArray<StepSyntax> Steps,ImmutableArray<ExamplesSyntax> Examples);

/// <summary>A business rule that groups scenarios.</summary>
/// <param name="At">The position of the header.</param>
/// <param name="Keyword">The keyword as written.</param>
/// <param name="Name">The name after the colon.</param>
/// <param name="Tags">The tags of the rule. Its cases inherit them.</param>
/// <param name="Description">The lines of free text below the header.</param>
/// <param name="Background">The background of the rule, or null. It runs after the background of the feature.</param>
/// <param name="Scenarios">The scenarios of the rule.</param>
public sealed record RuleSyntax(Location At,string Keyword,string Name,ImmutableArray<string> Tags,
    ImmutableArray<string> Description,BackgroundSyntax? Background,ImmutableArray<ScenarioSyntax> Scenarios);

/// <summary>The immutable tree of one feature file. Scenarios outside any rule come first, followed by the rules in file order.</summary>
/// <param name="At">The position of the header.</param>
/// <param name="Keyword">The keyword as written.</param>
/// <param name="Name">The name after the colon.</param>
/// <param name="Tags">The tags of the feature. Every case inherits them.</param>
/// <param name="Description">The lines of free text below the header.</param>
/// <param name="Background">The background of the feature, or null.</param>
/// <param name="Scenarios">The scenarios outside any rule.</param>
/// <param name="Rules">The rules, in file order.</param>
public sealed record FeatureSyntax(Location At,string Keyword,string Name,ImmutableArray<string> Tags,
    ImmutableArray<string> Description,BackgroundSyntax? Background,ImmutableArray<ScenarioSyntax> Scenarios,
    ImmutableArray<RuleSyntax> Rules);
