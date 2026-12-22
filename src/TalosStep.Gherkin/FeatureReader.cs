using System.Collections.Immutable;

namespace TalosStep.Gherkin;

/// <summary>A position in a feature file. Lines and columns start at 1.</summary>
/// <param name="File">The name used in diagnostics.</param>
/// <param name="Line">The line.</param>
/// <param name="Column">The column of the first character that is not white space.</param>
public sealed record Location(string File,int Line,int Column);

/// <summary>The block of text that belongs to a step.</summary>
/// <param name="Text">The text between the fences, with <c>\n</c> as line ending and without the indentation of the opening fence.</param>
/// <param name="ContentType">The word after the opening fence, for example <c>xml</c>, or null when there is none.</param>
public sealed record DocString(string Text,string? ContentType);

/// <summary>One step of a case, with its placeholders already replaced.</summary>
/// <param name="Keyword">The keyword as written, for example <c>And</c>.</param>
/// <param name="Phase">
/// The phase the step belongs to: <c>Given</c>, <c>When</c> or <c>Then</c>. An <c>And</c> has the phase of the step before it.
/// </param>
/// <param name="Text">The sentence without its keyword.</param>
/// <param name="Origin">The position of the step in the feature file.</param>
/// <param name="Document">The Doc String of the step, or null.</param>
/// <param name="Table">The rows and cells of the data table. It is empty when the step has none.</param>
/// <remarks>
/// <b>Tip:</b> Use <see cref="Phase"/> to decide between actions and checks, and <see cref="Keyword"/> only to show the step to a
/// person.
/// </remarks>
public sealed record Step(string Keyword,string Phase,string Text,Location Origin,
    DocString? Document,ImmutableArray<ImmutableArray<string>> Table);

/// <summary>One case that can run by itself: a scenario, or one examples row of an outline.</summary>
/// <param name="Id">The unique ID of the case. See <see cref="CaseExpander"/> for how it is chosen.</param>
/// <param name="Feature">The name of the feature.</param>
/// <param name="Rule">The name of the rule that contains the scenario, or null.</param>
/// <param name="Title">The name of the scenario, with its placeholders replaced.</param>
/// <param name="Origin">The position of the scenario.</param>
/// <param name="Example">The position of the examples row, or null for a plain scenario.</param>
/// <param name="Tags">The tags without <c>@</c>, inherited ones included and without repetition.</param>
/// <param name="Steps">The steps in the order they run, backgrounds first.</param>
public sealed record ScenarioCase(string Id,string Feature,string? Rule,string Title,Location Origin,
    Location? Example,ImmutableArray<string> Tags,ImmutableArray<Step> Steps);

/// <summary>
/// Runs the reading stages in order: tokens, tree, validation, expansion. Each stage is injected, so a different lexer,
/// parser, validator or expander can be used without changing the others. Nothing here starts an application.
/// </summary>
/// <param name="lexer">Splits the text into tokens.</param>
/// <param name="parser">Builds the tree.</param>
/// <param name="validator">Checks the meaning of the tree.</param>
/// <param name="expander">Creates the cases.</param>
/// <remarks>
/// <para>The four stages:</para>
/// <code language="text">
/// FeatureSource --> ILexer --> IFeatureParser --> ISyntaxValidator --> ICaseExpander --> ScenarioCase[]
///                   tokens     tree               first problem        one per scenario or row
/// </code>
/// <para><b>Tip:</b> Use <see cref="FeatureReader"/> unless you replace a stage.</para>
/// </remarks>
/// <example>
/// Read a text with the default stages.
/// <code language="csharp">
/// var source = new FeatureSource("demo.feature", "Feature: Demo\nScenario: One\nGiven a step");
/// var cases = FeaturePipeline.Default.Read(source);   // one case
/// </code>
/// </example>
public sealed class FeaturePipeline(ILexer lexer,IFeatureParser parser,ISyntaxValidator validator,ICaseExpander expander)
{
    /// <summary>The pipeline with the default stages. It holds no state, so it can be shared.</summary>
    public static FeaturePipeline Default {get;}=new(new FeatureLexer(),new FeatureParser(),new SyntaxValidator(),new CaseExpander());

    /// <summary>Parses and validates one source and returns its tree without expanding examples.</summary>
    /// <param name="source">The text to read.</param>
    /// <returns>The validated tree.</returns>
    /// <exception cref="FormatException">The text is not a valid feature. The message starts with <c>file(line,column)</c>.</exception>
    public FeatureSyntax Analyze(FeatureSource source)
    {
        var tree=parser.Parse(lexer.Tokenize(source));
        validator.Validate(tree);
        return tree;
    }

    /// <summary>Reads one source and creates its cases.</summary>
    /// <param name="source">The text to read.</param>
    /// <returns>The cases, in file order.</returns>
    /// <exception cref="FormatException">The text is not a valid feature. The message starts with <c>file(line,column)</c>.</exception>
    public ImmutableArray<ScenarioCase> Read(FeatureSource source) => expander.Expand(Analyze(source));
}

/// <summary>Reads an English Gherkin document and expands all example rows before any step runs.</summary>
/// <remarks><b>Tip:</b> Read the files when the tests start. A mistake in any file is then reported before an application opens.</remarks>
/// <example>
/// List the cases of a file.
/// <code language="csharp">
/// foreach (var item in FeatureReader.Read("XmlValidation.feature"))
///     Console.WriteLine($"{item.Id}: {item.Title} ({item.Steps.Length} steps)");
/// </code>
/// </example>
public static class FeatureReader
{
    /// <summary>Reads a feature file.</summary>
    /// <param name="path">The path of a UTF-8 file.</param>
    /// <returns>The cases, in file order.</returns>
    /// <exception cref="FormatException">The file is not a valid feature. The message starts with <c>file(line,column)</c>.</exception>
    /// <exception cref="FileNotFoundException">The file does not exist.</exception>
    /// <exception cref="System.Text.DecoderFallbackException">The file has bytes that are not UTF-8.</exception>
    public static ImmutableArray<ScenarioCase> Read(string path) => FeaturePipeline.Default.Read(FeatureSource.Load(path));

    /// <summary>Reads a feature from a text in memory. It is useful in tests of step definitions.</summary>
    /// <param name="source">The text of the feature.</param>
    /// <param name="file">The name used in diagnostics and in generated case IDs.</param>
    /// <returns>The cases, in file order.</returns>
    /// <exception cref="FormatException">The text is not a valid feature. The message starts with <c>file(line,column)</c>.</exception>
    /// <example>
    /// Parse a small feature.
    /// <code language="csharp">
    /// var cases = FeatureReader.Parse("""
    ///     Feature: Login
    ///       @LOGIN-001
    ///       Scenario: Accept a valid user
    ///         Given a valid user
    ///         When I sign in
    ///         Then I see the home page
    ///     """);
    /// Console.WriteLine(cases[0].Id);   // LOGIN-001
    /// </code>
    /// </example>
    public static ImmutableArray<ScenarioCase> Parse(string source,string file="input.feature") =>
        FeaturePipeline.Default.Read(new(file,source));
}
