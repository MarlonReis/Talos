using System.Collections.Immutable;

namespace TalosStep.Gherkin;

/// <summary>Builds the tree from tokens and rejects tokens that are not allowed where they appear.</summary>
public interface IFeatureParser
{
    /// <summary>Builds the tree of one feature.</summary>
    /// <param name="tokens">The tokens of one file. The last one must be <see cref="TokenKind.EndOfFile"/>.</param>
    /// <returns>The tree. An <see cref="ISyntaxValidator"/> still has to check its meaning.</returns>
    /// <exception cref="FormatException">A token is not allowed where it appears, or a table has rows of different lengths.</exception>
    FeatureSyntax Parse(ImmutableArray<Token> tokens);
}

/// <summary>
/// A recursive-descent parser. Feature and Rule share one scope loop, so a Background and the scenarios that follow it
/// belong to the innermost open declaration.
/// </summary>
/// <remarks>
/// <para>What each declaration can hold:</para>
/// <code language="text">
/// Feature
/// |-- Background (at most one, before the scenarios)
/// |-- Scenario / Scenario Outline --> Step --> Data Table or Doc String
/// |                           \-----> Examples --> Row
/// \-- Rule
///     |-- Background
///     \-- Scenario / Scenario Outline
/// </code>
/// </remarks>
public sealed class FeatureParser : IFeatureParser
{
    /// <inheritdoc/>
    public FeatureSyntax Parse(ImmutableArray<Token> tokens) => new Run(tokens).Feature();

    /// <summary>The state of one parse: the tokens and the position of the next one.</summary>
    /// <param name="tokens">The tokens of one file.</param>
    private sealed class Run(ImmutableArray<Token> tokens)
    {
        /// <summary>The index of the next token.</summary>
        private int _next;

        /// <summary>The next token, without consuming it.</summary>
        private Token Current => tokens[_next];

        /// <summary>Consumes the next token.</summary>
        /// <returns>The consumed token.</returns>
        private Token Take() => tokens[_next++];

        /// <summary>The first token after any tags, without consuming the tags.</summary>
        /// <returns>The token that the tags belong to.</returns>
        private Token AfterTags()
        {
            int index=_next;
            while(tokens[index].Kind==TokenKind.Tags) index++;
            return tokens[index];
        }

        /// <summary>Consumes every line of tags before a declaration.</summary>
        /// <returns>The tag names, in order.</returns>
        private ImmutableArray<string> TakeTags()
        {
            var names=ImmutableArray.CreateBuilder<string>();
            while(Current.Kind==TokenKind.Tags) names.AddRange(Take().Items);
            return names.ToImmutable();
        }

        /// <summary>Free text is a description only right after a header. Anything else is reported by the enclosing scope.</summary>
        /// <returns>The lines of the description. It is empty when there is none.</returns>
        private ImmutableArray<string> Description()
        {
            var lines=ImmutableArray.CreateBuilder<string>();
            while(Current.Kind==TokenKind.Text)
            {
                var line=Take();
                lines.Add(line.Text);
            }
            return lines.ToImmutable();
        }

        /// <summary>Parses the whole file.</summary>
        /// <returns>The tree of the feature.</returns>
        public FeatureSyntax Feature()
        {
            var next=AfterTags();
            if(next.Kind!=TokenKind.Feature) throw BeforeFeature(next);
            var tags=TakeTags();
            var header=Take();
            var description=Description();
            var (background,scenarios,rules)=Scope(true);
            if(scenarios.IsEmpty && rules.All(rule=>rule.Scenarios.IsEmpty)) throw Diagnostic.At(Current.At,"Incomplete feature document.");
            return new(header.At,header.Keyword,header.Text,tags,description,background,scenarios,rules);
        }

        /// <summary>Chooses the error for a file that does not start with a feature.</summary>
        /// <param name="next">The first token after any tags.</param>
        /// <returns>The located error, for the caller to throw.</returns>
        private static FormatException BeforeFeature(Token next) => next.Kind switch
        {
            TokenKind.EndOfFile=>Diagnostic.At(next.At,"Incomplete feature document."),
            TokenKind.Rule or TokenKind.Background or TokenKind.Scenario or TokenKind.Outline or TokenKind.Examples=>
                Diagnostic.At(next.At,"Expected a feature."),
            _=>Diagnostic.At(next.At,"A declaration must follow tags.")
        };

        /// <summary>Parses the declarations inside a feature or a rule, up to the end of that declaration.</summary>
        /// <param name="inFeature">True inside a feature, where rules are allowed. False inside a rule, which ends at the next rule.</param>
        /// <returns>The background, the scenarios and the rules of this level.</returns>
        private (BackgroundSyntax? Background,ImmutableArray<ScenarioSyntax> Scenarios,ImmutableArray<RuleSyntax> Rules) Scope(bool inFeature)
        {
            BackgroundSyntax? background=null;
            var scenarios=ImmutableArray.CreateBuilder<ScenarioSyntax>();
            var rules=ImmutableArray.CreateBuilder<RuleSyntax>();
            while(true)
            {
                var next=AfterTags();
                bool tagged=Current.Kind==TokenKind.Tags;
                switch(next.Kind)
                {
                    case TokenKind.Background:
                        if(tagged || background!=null || scenarios.Count>0) throw Diagnostic.At(next.At,"Misplaced or duplicate background.");
                        background=ParseBackground();
                        break;
                    case TokenKind.Scenario or TokenKind.Outline:
                        var scenario=ParseScenario();
                        scenarios.Add(scenario);
                        break;
                    case TokenKind.Rule when inFeature:
                        var rule=ParseRule();
                        rules.Add(rule);
                        break;
                    case TokenKind.Rule:
                        return (background,scenarios.ToImmutable(),rules.ToImmutable());
                    case TokenKind.EndOfFile:
                        if(tagged) throw Diagnostic.At(next.At,"Incomplete feature document.");
                        return (background,scenarios.ToImmutable(),rules.ToImmutable());
                    case TokenKind.Feature:
                        throw Diagnostic.At(next.At,"A document can contain only one feature.");
                    case TokenKind.Examples:
                        throw Diagnostic.At(next.At,"Examples require a scenario outline.");
                    default:
                        throw Stray(next,tagged);
                }
            }
        }

        /// <summary>A step, table, Doc String or text that no open declaration accepts.</summary>
        /// <param name="token">The token that is out of place.</param>
        /// <param name="tagged">True when tags come before it.</param>
        /// <returns>The located error, for the caller to throw.</returns>
        private static FormatException Stray(Token token,bool tagged) =>
            tagged ? Diagnostic.At(token.At,"A declaration must follow tags.") : token.Kind switch
            {
                TokenKind.Step=>Diagnostic.At(token.At,"A scenario or background is required."),
                TokenKind.Row=>Diagnostic.At(token.At,"Unexpected table."),
                TokenKind.DocString=>Diagnostic.At(token.At,"Unexpected Doc String."),
                _=>Diagnostic.At(token.At,"Unexpected content.")
            };

        /// <summary>Parses a rule with its background and scenarios.</summary>
        /// <returns>The rule.</returns>
        private RuleSyntax ParseRule()
        {
            var tags=TakeTags();
            var header=Take();
            var description=Description();
            var (background,scenarios,_)=Scope(false);
            return new(header.At,header.Keyword,header.Text,tags,description,background,scenarios);
        }

        /// <summary>Parses a background with its steps.</summary>
        /// <returns>The background.</returns>
        private BackgroundSyntax ParseBackground()
        {
            var header=Take();
            return new(header.At,header.Keyword,header.Text,Description(),Steps());
        }

        /// <summary>Parses a scenario or an outline with its steps and examples.</summary>
        /// <returns>The scenario.</returns>
        private ScenarioSyntax ParseScenario()
        {
            var tags=TakeTags();
            var header=Take();
            var description=Description();
            var steps=Steps();
            var examples=ImmutableArray.CreateBuilder<ExamplesSyntax>();
            // Examples are consumed only by an outline. A plain scenario leaves them for the enclosing scope to reject.
            while(header.Kind==TokenKind.Outline && AfterTags().Kind==TokenKind.Examples)
            {
                var block=ParseExamples();
                examples.Add(block);
            }
            return new(header.At,header.Keyword,header.Kind==TokenKind.Outline,header.Text,tags,description,steps,examples.ToImmutable());
        }

        /// <summary>Parses an examples block. Every row must have as many cells as the first.</summary>
        /// <returns>The examples block.</returns>
        private ExamplesSyntax ParseExamples()
        {
            var tags=TakeTags();
            var header=Take();
            var description=Description();
            var rows=ImmutableArray.CreateBuilder<TableRowSyntax>();
            while(Current.Kind==TokenKind.Row)
            {
                var row=Take();
                if(rows.Count>0 && rows[0].Cells.Length!=row.Items.Length) throw Diagnostic.At(row.At,"Inconsistent examples row.");
                rows.Add(new(row.At,row.Items));
            }
            return new(header.At,header.Keyword,header.Text,tags,description,rows.ToImmutable());
        }

        /// <summary>Parses consecutive steps.</summary>
        /// <returns>The steps, in order.</returns>
        private ImmutableArray<StepSyntax> Steps()
        {
            var steps=ImmutableArray.CreateBuilder<StepSyntax>();
            while(Current.Kind==TokenKind.Step)
            {
                var step=ParseStep();
                steps.Add(step);
            }
            return steps.ToImmutable();
        }

        /// <summary>A step takes either a Data Table or a Doc String, never both and never two of the same.</summary>
        /// <returns>The step with its argument.</returns>
        private StepSyntax ParseStep()
        {
            var line=Take();
            DocString? document=null;
            var table=ImmutableArray.CreateBuilder<TableRowSyntax>();
            while(Current.Kind is TokenKind.Row or TokenKind.DocString)
            {
                var token=Take();
                if(token.Kind==TokenKind.DocString)
                {
                    if(document!=null || table.Count>0) throw Diagnostic.At(token.At,"Unexpected Doc String.");
                    document=token.Document;
                }
                else
                {
                    if(document!=null) throw Diagnostic.At(token.At,"Unexpected table.");
                    if(table.Count>0 && table[0].Cells.Length!=token.Items.Length) throw Diagnostic.At(token.At,"Inconsistent step table.");
                    table.Add(new(token.At,token.Items));
                }
            }
            return new(line.At,line.Keyword,line.Text,document,table.ToImmutable());
        }
    }
}
