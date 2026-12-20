using System.Collections.Immutable;

namespace TalosStep.Gherkin;

/// <summary>Builds the tree from tokens and rejects tokens that are not allowed where they appear.</summary>
public interface IFeatureParser
{
    FeatureSyntax Parse(ImmutableArray<Token> tokens);
}

/// <summary>
/// A recursive-descent parser. Feature and Rule share one scope loop, so a Background and the scenarios that follow it
/// belong to the innermost open declaration.
/// </summary>
public sealed class FeatureParser : IFeatureParser
{
    public FeatureSyntax Parse(ImmutableArray<Token> tokens) => new Run(tokens).Feature();

    private sealed class Run(ImmutableArray<Token> tokens)
    {
        private int _next;

        private Token Current => tokens[_next];

        private Token Take() => tokens[_next++];

        /// <summary>The first token after any tags, without consuming the tags.</summary>
        private Token AfterTags()
        {
            int index=_next;
            while(tokens[index].Kind==TokenKind.Tags) index++;
            return tokens[index];
        }

        private ImmutableArray<string> TakeTags()
        {
            var names=ImmutableArray.CreateBuilder<string>();
            while(Current.Kind==TokenKind.Tags) names.AddRange(Take().Items);
            return names.ToImmutable();
        }

        /// <summary>Free text is a description only right after a header. Anything else is reported by the enclosing scope.</summary>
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

        private static FormatException BeforeFeature(Token next) => next.Kind switch
        {
            TokenKind.EndOfFile=>Diagnostic.At(next.At,"Incomplete feature document."),
            TokenKind.Rule or TokenKind.Background or TokenKind.Scenario or TokenKind.Outline or TokenKind.Examples=>
                Diagnostic.At(next.At,"Expected a feature."),
            _=>Diagnostic.At(next.At,"A declaration must follow tags.")
        };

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
        private static FormatException Stray(Token token,bool tagged) =>
            tagged ? Diagnostic.At(token.At,"A declaration must follow tags.") : token.Kind switch
            {
                TokenKind.Step=>Diagnostic.At(token.At,"A scenario or background is required."),
                TokenKind.Row=>Diagnostic.At(token.At,"Unexpected table."),
                TokenKind.DocString=>Diagnostic.At(token.At,"Unexpected Doc String."),
                _=>Diagnostic.At(token.At,"Unexpected content.")
            };

        private RuleSyntax ParseRule()
        {
            var tags=TakeTags();
            var header=Take();
            var description=Description();
            var (background,scenarios,_)=Scope(false);
            return new(header.At,header.Keyword,header.Text,tags,description,background,scenarios);
        }

        private BackgroundSyntax ParseBackground()
        {
            var header=Take();
            return new(header.At,header.Keyword,header.Text,Description(),Steps());
        }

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
