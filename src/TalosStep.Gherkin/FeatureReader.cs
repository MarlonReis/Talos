using System.Collections.Immutable;

namespace TalosStep.Gherkin;

public sealed record Location(string File,int Line,int Column);
public sealed record DocString(string Text,string? ContentType);
public sealed record Step(string Keyword,string Phase,string Text,Location Origin,
    DocString? Document,ImmutableArray<ImmutableArray<string>> Table);
public sealed record ScenarioCase(string Id,string Feature,string? Rule,string Title,Location Origin,
    Location? Example,ImmutableArray<string> Tags,ImmutableArray<Step> Steps);

/// <summary>
/// Runs the reading stages in order: tokens, tree, validation, expansion. Each stage is injected, so a different lexer,
/// parser, validator or expander can be used without changing the others. Nothing here starts an application.
/// </summary>
public sealed class FeaturePipeline(ILexer lexer,IFeatureParser parser,ISyntaxValidator validator,ICaseExpander expander)
{
    public static FeaturePipeline Default {get;}=new(new FeatureLexer(),new FeatureParser(),new SyntaxValidator(),new CaseExpander());

    /// <summary>Parses and validates one source and returns its tree without expanding examples.</summary>
    public FeatureSyntax Analyze(FeatureSource source)
    {
        var tree=parser.Parse(lexer.Tokenize(source));
        validator.Validate(tree);
        return tree;
    }

    public ImmutableArray<ScenarioCase> Read(FeatureSource source) => expander.Expand(Analyze(source));
}

/// <summary>Reads an English Gherkin document and expands all example rows before any step runs.</summary>
public static class FeatureReader
{
    public static ImmutableArray<ScenarioCase> Read(string path) => FeaturePipeline.Default.Read(FeatureSource.Load(path));

    public static ImmutableArray<ScenarioCase> Parse(string source,string file="input.feature") =>
        FeaturePipeline.Default.Read(new(file,source));
}
