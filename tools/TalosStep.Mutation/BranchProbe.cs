using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace TalosStep.Mutation;

// Only copies in the trial directory are instrumented. IDs always refer to original source.
internal sealed class BranchProbe(SemanticModel model, string file, List<string> expected) : CSharpSyntaxRewriter
{
    private static string Literal(string text) => SymbolDisplay.FormatLiteral(text,true);
    private string Key(SyntaxNode node,string kind) => string.Create(CultureInfo.InvariantCulture,
        $"{file}:{node.GetLocation().GetLineSpan().StartLinePosition.Line+1}:{node.SpanStart}:{node.Span.Length}:{kind}");

    private string Pair(SyntaxNode node,string kind)
    {
        string key=Key(node,kind);
        expected.Add(key+":True");
        expected.Add(key+":False");
        return key;
    }

    private StatementSyntax Hit(SyntaxNode original,string label)
    {
        var id=Key(original,label);
        expected.Add(id);
        return SyntaxFactory.ParseStatement("global::TalosBranch.Probe.Hit("+Literal(id)+");");
    }

    private static ExpressionSyntax Wrap(ExpressionSyntax value,string method,string key)
    {
        var expression=SyntaxFactory.InvocationExpression(
            SyntaxFactory.ParseExpression("global::TalosBranch.Probe."+method),
            SyntaxFactory.ArgumentList(SyntaxFactory.SeparatedList(new[]
            {
                SyntaxFactory.Argument(SyntaxFactory.ParseExpression(Literal(key))),
                SyntaxFactory.Argument(SyntaxFactory.ParenthesizedExpression(value.WithoutTrivia()))
            })));
        return SyntaxFactory.ParenthesizedExpression(expression).WithTriviaFrom(value);
    }

    private ExpressionSyntax Value(ExpressionSyntax original,ExpressionSyntax value,string arm)
    {
        string key=Key(original,arm);
        if (value is ThrowExpressionSyntax thrown)
        {
            expected.Add(key);
            return thrown.WithExpression(Wrap(thrown.Expression,"Value",key));
        }
        var type=model.GetTypeInfo(original).Type;
        if(type==null && original.IsKind(SyntaxKind.NullLiteralExpression))
        {
            type=model.GetTypeInfo(original).ConvertedType;
            if(type!=null && (type.IsReferenceType || type.OriginalDefinition.SpecialType==SpecialType.System_Nullable_T))
            {
                var cast=SyntaxFactory.ParseTypeName(type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat));
                value=SyntaxFactory.CastExpression(cast,value.WithoutTrivia()).WithTriviaFrom(value);
            }
        }
        if(type==null || type.IsRefLikeType || type.SpecialType==SpecialType.System_Void)
        {
            expected.Add(key+":unsupported-result");
            return value;
        }
        expected.Add(key);
        return Wrap(value,"Value",key);
    }

    // Statement-level hits leave pattern variables and definite assignment in the compiler's control.
    public override SyntaxNode? VisitIfStatement(IfStatementSyntax node)
    {
        var visited=(IfStatementSyntax)base.VisitIfStatement(node)!;
        var yes=SyntaxFactory.Block(Hit(node,"if:True"),visited.Statement);
        var no=SyntaxFactory.Block(Hit(node,"if:False"));
        if(visited.Else!=null) no=no.AddStatements(visited.Else.Statement);
        return visited.WithStatement(yes).WithElse(SyntaxFactory.ElseClause(no));
    }

    public override SyntaxNode? VisitSwitchSection(SwitchSectionSyntax node)
    {
        var visited=(SwitchSectionSyntax)base.VisitSwitchSection(node)!;
        if(node.Labels.Count!=1) expected.Add(Key(node,"unsupported-shared-label"));
        return visited.WithStatements(visited.Statements.Insert(0,Hit(node,"switch-section")));
    }

    public override SyntaxNode? VisitSwitchStatement(SwitchStatementSyntax node)
    {
        if(!node.Sections.Any(s=>s.Labels.Any(l=>l.IsKind(SyntaxKind.DefaultSwitchLabel))))
            expected.Add(Key(node,"unsupported-implicit-default"));
        return base.VisitSwitchStatement(node);
    }

    public override SyntaxNode? VisitSwitchExpressionArm(SwitchExpressionArmSyntax node)
    {
        var visited=(SwitchExpressionArmSyntax)base.VisitSwitchExpressionArm(node)!;
        return visited.WithExpression(Value(node.Expression,visited.Expression,"switch-arm"));
    }

    public override SyntaxNode? VisitForEachStatement(ForEachStatementSyntax node)
    {
        var visited=(ForEachStatementSyntax)base.VisitForEachStatement(node)!;
        if(node.Statement.DescendantNodesAndSelf().Any(n=>n is BreakStatementSyntax or GotoStatementSyntax))
            expected.Add(Key(node,"unsupported-loop-transfer"));
        var loop=visited.WithStatement(SyntaxFactory.Block(Hit(node,"foreach:True"),visited.Statement));
        return SyntaxFactory.Block(loop,Hit(node,"foreach:False")).WithTriviaFrom(visited);
    }

    public override SyntaxNode? VisitForEachVariableStatement(ForEachVariableStatementSyntax node)
    {
        expected.Add(Key(node,"unsupported-deconstruction"));
        return base.VisitForEachVariableStatement(node);
    }

    public override SyntaxNode? VisitConditionalExpression(ConditionalExpressionSyntax node)
    {
        var visited=(ConditionalExpressionSyntax)base.VisitConditionalExpression(node)!;
        if (node.Condition.DescendantNodesAndSelf().OfType<SingleVariableDesignationSyntax>().Any())
            // Arm keys must not collide with the "<kind>:True/False" pair keys of a nested conditional.
            return visited.WithWhenTrue(Value(node.WhenTrue,visited.WhenTrue,"conditional-arm:True"))
                .WithWhenFalse(Value(node.WhenFalse,visited.WhenFalse,"conditional-arm:False"));
        return visited.WithCondition(Wrap(visited.Condition,"Mark",Pair(node,"conditional")));
    }

    public override SyntaxNode? VisitConditionalAccessExpression(ConditionalAccessExpressionSyntax node)
    {
        var visited=(ConditionalAccessExpressionSyntax)base.VisitConditionalAccessExpression(node)!;
        return visited.WithExpression(Wrap(visited.Expression,"IsNull",Pair(node,"null-access")));
    }

    public override SyntaxNode? VisitBinaryExpression(BinaryExpressionSyntax node)
    {
        var visited=(BinaryExpressionSyntax)base.VisitBinaryExpression(node)!;
        if(node.IsKind(SyntaxKind.CoalesceExpression))
            return visited.WithLeft(Wrap(visited.Left,"IsNull",Pair(node,"coalesce")));
        if(!node.IsKind(SyntaxKind.LogicalAndExpression) && !node.IsKind(SyntaxKind.LogicalOrExpression))
            return visited;
        if(model.GetTypeInfo(node.Left).Type?.SpecialType!=SpecialType.System_Boolean ||
            node.Left.DescendantNodesAndSelf().OfType<IsPatternExpressionSyntax>()
                .Any(p=>p.Pattern.DescendantNodesAndSelf().OfType<SingleVariableDesignationSyntax>().Any()))
        {
            expected.Add(Key(node,"unsupported-logical-binding"));
            return visited;
        }
        return visited.WithLeft(Wrap(visited.Left,"Mark",Pair(node,"short-circuit")));
    }

    public override SyntaxNode? VisitAssignmentExpression(AssignmentExpressionSyntax node)
    {
        if(node.IsKind(SyntaxKind.CoalesceAssignmentExpression)) expected.Add(Key(node,"unsupported-coalesce-assignment"));
        return base.VisitAssignmentExpression(node);
    }

    public override SyntaxNode? Visit(SyntaxNode? node)
    {
        var visited=base.Visit(node);
        if(node is not ExpressionSyntax original || visited is not ExpressionSyntax value) return visited;
        bool decision=node.Parent switch
        {
            WhileStatementSyntax w => w.Condition==node,
            DoStatementSyntax d => d.Condition==node,
            ForStatementSyntax f => f.Condition==node,
            WhenClauseSyntax w => w.Condition==node,
            CatchFilterClauseSyntax c => c.FilterExpression==node,
            _ => false
        };
        if(!decision || model.GetConstantValue(original).HasValue) return visited;
        if(original.DescendantNodesAndSelf().OfType<SingleVariableDesignationSyntax>().Any())
        {
            expected.Add(Key(node,"unsupported-bound-condition"));
            return visited;
        }
        return Wrap(value,"Mark",Pair(node,"condition"));
    }

    public static void Instrument(Unit module,string root,string work,string report)
    {
        List<string> expected=[];
        foreach(var tree in module.Model.SyntaxTrees.Where(t=>!t.FilePath.Split(Path.DirectorySeparatorChar).Contains("obj")))
        {
            string rel=Path.GetRelativePath(root,tree.FilePath).Replace('\\','/');
            var probe=new BranchProbe(module.Model.GetSemanticModel(tree),rel,expected);
            var rewritten=probe.Visit(tree.GetRoot())!;
            // The unmodified build already passed nullable analysis. Generic identity calls can
            // erase nullable flow information in the temporary measurement build only.
            // Every module gets its own internal probe type. A module that sees the internals of another one (TalosStep.Windows sees
            // TalosStep) therefore sees two, and CS0436 says the module's own type is used. That is the intended one, so it is not an error.
            string result=FileHeader+rewritten.ToFullString();
            var errors=CSharpSyntaxTree.ParseText(result,(CSharpParseOptions)tree.Options)
                .GetDiagnostics().Where(d=>d.Severity==DiagnosticSeverity.Error).ToArray();
            if(errors.Length!=0) throw new InvalidDataException("Invalid probe rewrite for "+rel+": "+errors[0]);
            File.WriteAllText(Path.Combine(work,rel),result);
        }
        var repeated=expected.GroupBy(x=>x,StringComparer.Ordinal).FirstOrDefault(g=>g.Count()>1);
        if(repeated!=null) throw new InvalidDataException("Duplicate decision ID: "+repeated.Key);
        File.WriteAllLines(Path.Combine(report,module.Name+".branches"),expected.Order(StringComparer.Ordinal));
        File.WriteAllText(Path.Combine(work,Path.GetRelativePath(root,module.Folder),"Probe.g.cs"),RuntimeSource);
    }

    internal const string FileHeader="#nullable disable warnings\n#pragma warning disable CS0436\n";

    internal const string RuntimeSource="""
        #pragma warning disable CS0436
        namespace TalosBranch;
        internal static class Probe
        {
            private static readonly object Gate=new();
            private static readonly System.Collections.Generic.HashSet<string> Seen=new();
            public static bool Mark(string id,bool value) => Value(id+":"+value,value);
            public static T IsNull<T>(string id,T value) => Value(id+":"+(value is null),value);
            public static T Value<T>(string key,T value) { Hit(key); return value; }
            public static void Hit(string key)
            {
                lock(Gate)
                {
                    if(!Seen.Add(key)) return;
                    string directory=System.Environment.GetEnvironmentVariable("TALOSSTEP_PROBES")!;
                    string name=typeof(Probe).Assembly.GetName().Name+"."+System.Environment.ProcessId+".hits";
                    System.IO.File.AppendAllText(System.IO.Path.Combine(directory,name),key+System.Environment.NewLine);
                }
            }
        }
        """;
}
