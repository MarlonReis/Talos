using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace TalosStep.Mutation;

internal sealed record Change(string Id, string File, int Line, string Operator, int Offset, int Length, string Replacement, string Original)
{
    /// <summary>The module folder name under src, taken from the relative file path.</summary>
    public string Module => File.Split('/')[1];

    /// <summary>A short readable form of the alteration for reports.</summary>
    public string Alteration => Shorten(Original) + " -> " + Shorten(Replacement);

    /// <summary>Applies this one change to the source text it was discovered in. Position and length must still match the original text.</summary>
    public string Apply(string source)
    {
        if (Offset < 0 || Length < 0 || Offset + Length > source.Length || source.Substring(Offset, Length) != Original)
            throw new InvalidDataException("The source no longer matches the discovered change " + Id + ".");
        return source.Remove(Offset, Length).Insert(Offset, Replacement);
    }

    private static string Shorten(string text)
    {
        string single = string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return single.Length <= 60 ? single : single[..57] + "...";
    }
}
internal sealed record Unit(string Name, string Folder, CSharpCompilation Model);

internal static class Discovery
{
    public static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    /// <param name="only">Loads only these modules. Without it, every module of src that has an assembly.</param>
    public static IEnumerable<Unit> Load(string root, string[]? only = null)
    {
        using var kinds = JsonDocument.Parse(File.ReadAllText(Path.Combine(root,"production.json")));
        foreach (string dir in Directory.GetDirectories(Path.Combine(root,"src")).Order())
        {
            if (only != null && !only.Contains(Path.GetFileName(dir))) continue;
            // A template package has no assembly, so it has no code to change.
            if (kinds.RootElement.TryGetProperty(Path.GetFileName(dir),out var kind) && kind.GetString()=="template") continue;
            var referencesFile = Directory.GetFiles(Path.Combine(dir,"obj","Release"),"talos.references",SearchOption.AllDirectories).Single();
            var references = File.ReadLines(referencesFile).Where(File.Exists).Distinct().Select(p => MetadataReference.CreateFromFile(p));
            var files = File.ReadLines(Path.Combine(Path.GetDirectoryName(referencesFile)!,"talos.sources"));
            // Code of a source generator is not in the list. A project that saves it has it in this folder.
            var generated = Path.Combine(Path.GetDirectoryName(referencesFile)!,"generated");
            if (Directory.Exists(generated)) files = files.Concat(Directory.GetFiles(generated,"*.cs",SearchOption.AllDirectories));
            var trees = files.Where(File.Exists).Distinct().Select(path => CSharpSyntaxTree.ParseText(
                File.ReadAllText(path), new CSharpParseOptions(preprocessorSymbols:["TRACE","NET","NET10_0","WINDOWS"]), path, System.Text.Encoding.UTF8)).ToArray();
            var name = Path.GetFileName(dir);
            var compilation = CSharpCompilation.Create(name, trees,references,new CSharpCompilationOptions(
                trees.Any(t => t.GetRoot().ChildNodes().OfType<GlobalStatementSyntax>().Any()) ? OutputKind.ConsoleApplication : OutputKind.DynamicallyLinkedLibrary,
                allowUnsafe:true, optimizationLevel: OptimizationLevel.Release, deterministic: true));
            var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Take(4).ToArray();
            if (errors.Length!=0) throw new InvalidOperationException(string.Join(Environment.NewLine,errors.Select(d => d.ToString())));
            yield return new Unit(name,dir,compilation);
        }
    }

    private static readonly Dictionary<string,string> _operators = new()
    {
        [">"]=">=", [">="]=">", ["<"]="<=", ["<="]="<", ["=="]="!=", ["!="]="==",
        ["&&"]="||", ["||"]="&&", ["+"]="-", ["-"]="+", ["*"]="/", ["/"]="*"
    };

    /// <summary>
    /// True when a condition introduces a variable: an out or deconstruction declaration, a declaration pattern such as
    /// <c>is string text</c>, or a variable inside a recursive pattern. Negating such a condition makes the variable
    /// unassigned later, so the change would not compile and would be reported as Invalid for no fault of the tests.
    /// </summary>
    internal static bool DeclaresVariable(ExpressionSyntax condition) =>
        condition.DescendantNodesAndSelf().Any(node => node is DeclarationExpressionSyntax or DeclarationPatternSyntax or SingleVariableDesignationSyntax);

    /// <summary>
    /// Returns the changes that do not break the build. The module is compiled with nullable analysis on and every warning an error,
    /// as the real build does, so a change can fail without being wrong C#: negating <c>x != null</c> removes the guarantee that
    /// <c>x</c> is not null, and <c>while (false)</c> leaves unreachable code. Such a change can never be killed and would only be
    /// reported as Invalid, so it is not generated.
    /// A change is dropped only when it adds an error that the unchanged module does not already have. Errors the unchanged module
    /// reports under these settings, such as runtime version notices from a platform package, are noise and are ignored for both sides.
    /// </summary>
    public static IEnumerable<Change> Buildable(Unit module, IEnumerable<Change> changes, string root)
    {
        var options = module.Model.Options.WithGeneralDiagnosticOption(ReportDiagnostic.Error)
            .WithNullableContextOptions(NullableContextOptions.Enable);
        var unchanged = module.Model.WithOptions(options);
        var known = Errors(unchanged);
        foreach (var change in changes)
        {
            var tree = module.Model.SyntaxTrees.Single(t => Path.GetRelativePath(root, t.FilePath).Replace('\\', '/') == change.File);
            var altered = CSharpSyntaxTree.ParseText(change.Apply(tree.GetText().ToString()), (CSharpParseOptions)tree.Options, tree.FilePath);
            var added = Errors(unchanged.ReplaceSyntaxTree(tree, altered)).Where(error => !known.Contains(error));
            if (!added.Any()) yield return change;
        }
    }

    // An error is identified by its id and message with the line removed, so moving code does not make an old error look new.
    private static HashSet<string> Errors(Compilation compilation) => compilation.GetDiagnostics()
        .Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.Id + "|" + d.GetMessage()).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// True when the returned expression is a constant that equals the default of the returned type, such as <c>return false</c>. Replacing it with
    /// <c>default</c> compiles to the same program, so no test could ever tell them apart. A converted constant, such as 0 returned as
    /// <c>int?</c>, is not the default of the returned type and is still changed.
    /// </summary>
    private static bool IsDefaultConstant(SemanticModel semantic, ExpressionSyntax expression)
    {
        var type = semantic.GetTypeInfo(expression);
        return SymbolEqualityComparer.Default.Equals(type.Type, type.ConvertedType) &&
            semantic.GetConstantValue(expression) is { HasValue: true, Value: false or 0 or 0L };
    }

    public static IEnumerable<Change> Enumerate(string root, Unit module)
    {
        foreach (var tree in module.Model.SyntaxTrees.Where(t => !t.FilePath.Split(Path.DirectorySeparatorChar).Contains("obj")))
        {
            string rel = Path.GetRelativePath(root,tree.FilePath).Replace('\\','/');
            var semantic = module.Model.GetSemanticModel(tree);
            Change Make(SyntaxNodeOrToken n, string op, string replacement)
            {
                int line = tree.GetLineSpan(n.Span).StartLinePosition.Line+1;
                return new(Hash($"{rel}:{n.SpanStart}:{op}:{n}:{replacement}")[..24],rel,line,op,n.SpanStart,n.Span.Length,replacement,n.ToString());
            }
            foreach (var n in tree.GetRoot().DescendantNodes())
            {
                if (n is BinaryExpressionSyntax b && _operators.TryGetValue(b.OperatorToken.Text,out var token))
                {
                    if (semantic.GetTypeInfo(b).Type?.SpecialType is SpecialType.System_Boolean or SpecialType.System_Int32
                        or SpecialType.System_Int64 or SpecialType.System_Double)
                        yield return Make(b.OperatorToken,"ReplaceOperator",token);
                }
                if (n is LiteralExpressionSyntax value && value.Token.Value is bool boolean)
                    yield return Make(n,"FlipBoolean",boolean ? "false" : "true");
                if (n is LiteralExpressionSyntax literal && literal.Token.Value is int number && number is 0 or 1 or 2 or 10 or 30 or 120 or 200
                    && n.Parent is BinaryExpressionSyntax or ArgumentSyntax)
                    yield return Make(n,"ChangeConstant",number==0 ? "1" : "0");
                if (n is IfStatementSyntax branch && !DeclaresVariable(branch.Condition))
                    yield return Make(branch.Condition,"NegateCondition","!("+branch.Condition+")");
                if (n is ReturnStatementSyntax {Expression: {} expr} && !expr.IsKind(SyntaxKind.DefaultLiteralExpression)
                    && semantic.GetTypeInfo(expr).ConvertedType is {IsValueType:true} && !IsDefaultConstant(semantic,expr))
                    yield return Make(expr,"DefaultReturn","default");
                if (n is ExpressionStatementSyntax { Expression: InvocationExpressionSyntax call }
                    && semantic.GetSymbolInfo(call).Symbol is IMethodSymbol {ReturnsVoid:true} method &&
                    method.Name is "Emit" or "CheckDependencies" or "ThrowIfCancellationRequested" or "Validate" or "Close" or "Invoke" or "Add" or "SetValue")
                    yield return Make(n,"RemoveCall","{}");
            }
        }
    }
}
