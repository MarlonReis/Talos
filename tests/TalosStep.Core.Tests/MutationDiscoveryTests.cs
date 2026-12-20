using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Mutation;

namespace TalosStep.Tests;

[TestClass]
public sealed class MutationDiscoveryTests
{
    /// <summary>Compiles a snippet as module "Sample" so discovery can use the real semantic model.</summary>
    private static (Unit Module, string Root) Compile(string code)
    {
        string root = Path.GetFullPath("/sample-root");
        string path = Path.Combine(root, "src", "Sample", "Code.cs");
        var tree = CSharpSyntaxTree.ParseText(code, path: path);
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p));
        var compilation = CSharpCompilation.Create("Sample", [tree], references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        Assert.AreEqual(0, compilation.GetDiagnostics().Count(d => d.Severity == DiagnosticSeverity.Error), "The sample must compile.");
        return (new Unit("Sample", Path.Combine(root, "src", "Sample"), compilation), root);
    }

    private static Change[] Find(string code) { var (module, root) = Compile(code); return Discovery.Enumerate(root, module).ToArray(); }

    // ---- Operators ------------------------------------------------------------------------------

    [TestMethod]
    [DataRow(">", ">=")]
    [DataRow(">=", ">")]
    [DataRow("<", "<=")]
    [DataRow("<=", "<")]
    [DataRow("==", "!=")]
    [DataRow("!=", "==")]
    public void Enumerate_ForAComparison_SwapsTheBoundaryOrEquality(string original, string replacement)
    {
        var changes = Find($"public static class C {{ public static bool Rule(int n) => n {original} 0; }}");
        var change = changes.Single(c => c.Operator == "ReplaceOperator");
        Assert.AreEqual(original, change.Original);
        Assert.AreEqual(replacement, change.Replacement);
    }

    [TestMethod]
    [DataRow("&&", "||")]
    [DataRow("||", "&&")]
    public void Enumerate_ForALogicalOperator_SwapsIt(string original, string replacement)
    {
        var change = Find($"public static class C {{ public static bool Rule(bool a, bool b) => a {original} b; }}").Single(c => c.Operator == "ReplaceOperator");
        Assert.AreEqual(replacement, change.Replacement);
    }

    [TestMethod]
    [DataRow("+", "-")]
    [DataRow("-", "+")]
    [DataRow("*", "/")]
    [DataRow("/", "*")]
    public void Enumerate_ForAnArithmeticOperator_SwapsIt(string original, string replacement)
    {
        var change = Find($"public static class C {{ public static int Rule(int a, int b) => a {original} b; }}").Single(c => c.Operator == "ReplaceOperator");
        Assert.AreEqual(replacement, change.Replacement);
    }

    [TestMethod]
    public void Enumerate_ForAStringConcatenation_DoesNotTreatPlusAsArithmetic()
    {
        var changes = Find("public static class C { public static string Rule(string a, string b) => a + b; }");
        Assert.AreEqual(0, changes.Count(c => c.Operator == "ReplaceOperator"), "String concatenation is not a numeric operation.");
    }

    [TestMethod]
    public void Enumerate_ForABooleanLiteral_FlipsIt()
    {
        var changes = Find("public static class C { public static bool Yes() => true; public static bool No() => false; }");
        CollectionAssert.AreEquivalent(new[] { "false", "true" }, changes.Where(c => c.Operator == "FlipBoolean").Select(c => c.Replacement).ToArray());
    }

    [TestMethod]
    public void Enumerate_ForAnIfCondition_NegatesIt()
    {
        var change = Find("public static class C { public static int Rule(int n) { if (n > 5) return 1; return 0; } }").Single(c => c.Operator == "NegateCondition");
        Assert.AreEqual("n > 5", change.Original);
        Assert.AreEqual("!(n > 5)", change.Replacement);
    }

    [TestMethod]
    public void Enumerate_ForAnIfConditionThatDeclaresAVariable_NeverProducesCodeThatDoesNotCompile()
    {
        const string code = "public static class C { public static int Rule(object o) { if (o is string text) return text.Length; return 0; } }";
        foreach (var change in Find(code))
            CollectionAssert.AreEqual(Array.Empty<string>(), MutationCheck.Errors(change.Apply(code)), change.Operator + " " + change.Alteration);
    }

    [TestMethod]
    public void Enumerate_ForAPatternVariableUsedAfterTheCondition_SkipsTheNegation()
    {
        const string code = "public static class C { public static int Rule(object o) { if (o is not string text) return 0; return text.Length; } }";
        Assert.AreEqual(0, Find(code).Count(c => c.Operator == "NegateCondition"));
        foreach (var change in Find(code))
            CollectionAssert.AreEqual(Array.Empty<string>(), MutationCheck.Errors(change.Apply(code)), change.Operator + " " + change.Alteration);
    }

    [TestMethod]
    public void Enumerate_ForAReturnedValueType_ReplacesItWithDefault()
    {
        var change = Find("public static class C { public static int Rule(int n) { return n + 1; } }").Single(c => c.Operator == "DefaultReturn");
        Assert.AreEqual("default", change.Replacement);
        Assert.AreEqual("n + 1", change.Original);
    }

    [TestMethod]
    [DataRow("bool", "false")]
    [DataRow("int", "0")]
    [DataRow("long", "0L")]
    [DataRow("System.DayOfWeek", "System.DayOfWeek.Sunday")]
    public void Enumerate_ForAReturnedConstantThatIsAlreadyTheDefault_SkipsTheIdenticalProgram(string type, string value)
    {
        Assert.AreEqual(0, Find("public static class C { public static " + type + " Rule() { return " + value + "; } }").Count(c => c.Operator == "DefaultReturn"));
    }

    [TestMethod]
    [DataRow("bool", "true")]
    [DataRow("int", "1")]
    [DataRow("int?", "0")]
    [DataRow("bool?", "false")]
    [DataRow("System.DayOfWeek", "System.DayOfWeek.Monday")]
    public void Enumerate_ForAReturnedConstantThatIsNotTheDefault_StillReplacesIt(string type, string value)
    {
        Assert.AreEqual(1, Find("public static class C { public static " + type + " Rule() { return " + value + "; } }").Count(c => c.Operator == "DefaultReturn"));
    }

    [TestMethod]
    public void Enumerate_ForAReturnedReferenceType_DoesNotUseDefault()
    {
        var changes = Find("public static class C { public static string Rule() { return \"x\"; } }");
        Assert.AreEqual(0, changes.Count(c => c.Operator == "DefaultReturn"));
    }

    [TestMethod]
    [DataRow(0, "1")]
    [DataRow(1, "0")]
    [DataRow(2, "0")]
    [DataRow(10, "0")]
    [DataRow(30, "0")]
    [DataRow(120, "0")]
    [DataRow(200, "0")]
    public void Enumerate_ForARelevantConstantInAComparison_ChangesIt(int value, string replacement)
    {
        var change = Find($"public static class C {{ public static bool Rule(int n) => n == {value}; }}").Single(c => c.Operator == "ChangeConstant");
        Assert.AreEqual(replacement, change.Replacement);
    }

    [TestMethod]
    public void Enumerate_ForAnIrrelevantConstant_LeavesItAlone()
    {
        var changes = Find("public static class C { public static bool Rule(int n) => n == 7; }");
        Assert.AreEqual(0, changes.Count(c => c.Operator == "ChangeConstant"));
    }

    [TestMethod]
    public void Enumerate_ForObservableCalls_RemovesOnlyTheNamedOnes()
    {
        var changes = Find("using System.Collections.Generic; using System.Threading; public static class C { public static void Rule(List<int> l, CancellationToken t) " +
            "{ l.Add(1); t.ThrowIfCancellationRequested(); l.Clear(); } }").Where(c => c.Operator == "RemoveCall").ToArray();
        CollectionAssert.AreEquivalent(new[] { "l.Add(1);", "t.ThrowIfCancellationRequested();" }, changes.Select(c => c.Original).ToArray());
        Assert.IsTrue(changes.All(c => c.Replacement == "{}"));
    }

    // ---- Changes that break the build ---------------------------------------------------------------

    private static Change[] Buildable(string code)
    {
        var (module, root) = Compile(code);
        return Discovery.Buildable(module, Discovery.Enumerate(root, module), root).ToArray();
    }

    // The project compiles with nullable analysis on and warnings as errors. Compile() builds the sample the way Discovery.Load does,
    // so these snippets turn the analysis on themselves.
    private const string NullGuard = "#nullable enable\npublic sealed class Box { public System.Collections.Generic.List<int>? Items; }\n" +
        "public static class C { public static int Rule(Box box) { if (box.Items != null) { return box.Items.Count; } return 0; } }";

    [TestMethod]
    public void Buildable_ForANullGuardWhoseNegationBreaksTheBuild_DropsOnlyThatChange()
    {
        var all = Find(NullGuard);
        var kept = Buildable(NullGuard);
        var negation = all.Single(c => c.Operator == "NegateCondition");
        Assert.IsFalse(kept.Any(c => c.Id == negation.Id), "Negating a null guard makes the next dereference a warning, and warnings are errors.");
        Assert.IsTrue(kept.Length < all.Length, "Something must have been dropped.");
        Assert.IsTrue(kept.Length >= 1, "The other changes to the same method still compile and must stay.");
    }

    [TestMethod]
    public void Buildable_ForCodeWhereEveryChangeCompiles_KeepsEveryChange()
    {
        const string code = "public static class C { public static bool Rule(int n) => n > 0 && n < 10; }";
        Assert.AreEqual(Find(code).Length, Buildable(code).Length);
    }

    [TestMethod]
    public void Buildable_NeverReturnsAChangeThatFailsToCompile()
    {
        foreach (string code in new[] { NullGuard, "public static class C { public static bool Rule(int n) { if (n > 0) return true; return false; } }" })
            foreach (var change in Buildable(code))
                CollectionAssert.AreEqual(Array.Empty<string>(), MutationCheck.Errors(WithNullable(change.Apply(code))),
                    change.Operator + " " + change.Alteration);
    }

    /// <summary>Adds the nullable switch to code that has none, so the check compiles it the way the real project does.</summary>
    private static string WithNullable(string code) => code.StartsWith("#nullable", StringComparison.Ordinal) ? code : "#nullable enable\n" + code;

    // ---- Identity and application -------------------------------------------------------------------

    [TestMethod]
    public void Enumerate_RunTwice_GivesTheSameIdsInTheSameOrder()
    {
        const string code = "public static class C { public static bool Rule(int n) => n > 0 && n < 10; }";
        CollectionAssert.AreEqual(Find(code).Select(c => c.Id).ToArray(), Find(code).Select(c => c.Id).ToArray());
    }

    [TestMethod]
    public void Enumerate_ForAnyCode_GivesUniqueTwentyFourCharacterHexIds()
    {
        var changes = Find("public static class C { public static bool Rule(int n) { if (n > 0 && n < 10) return true; return false; } }");
        Assert.IsTrue(changes.Length >= 5);
        Assert.AreEqual(changes.Length, changes.Select(c => c.Id).Distinct().Count());
        Assert.IsTrue(changes.All(c => c.Id.Length == 24 && c.Id.All(Uri.IsHexDigit)));
    }

    [TestMethod]
    public void Enumerate_WhenTheLineMoves_TheIdChangesBecauseThePositionIsPartOfIt()
    {
        var plain = Find("public static class C { public static bool Rule(int n) => n > 0; }").Single(c => c.Operator == "ReplaceOperator");
        var moved = Find("// a comment\npublic static class C { public static bool Rule(int n) => n > 0; }").Single(c => c.Operator == "ReplaceOperator");
        Assert.AreNotEqual(plain.Id, moved.Id);
        Assert.AreEqual(1, plain.Line);
        Assert.AreEqual(2, moved.Line);
    }

    [TestMethod]
    public void Enumerate_ForTheSameOperatorTwiceInOneLine_GivesTwoIds()
    {
        var changes = Find("public static class C { public static bool Rule(int a, int b) => a > 0 && b > 0; }").Where(c => c.Original == ">").ToArray();
        Assert.AreEqual(2, changes.Length);
        Assert.AreNotEqual(changes[0].Id, changes[1].Id);
    }

    [TestMethod]
    public void Apply_ToTheSourceItWasFoundIn_ChangesExactlyThatOperator()
    {
        const string code = "public static class C { public static bool Rule(int n) => n > 0; }";
        var change = Find(code).Single(c => c.Operator == "ReplaceOperator");
        string mutant = change.Apply(code);
        Assert.AreEqual(code.Replace("n > 0", "n >= 0"), mutant);
        Assert.AreEqual(code.Length + 1, mutant.Length);
    }

    [TestMethod]
    public void Apply_ToSourceThatNoLongerMatches_Refuses()
    {
        const string code = "public static class C { public static bool Rule(int n) => n > 0; }";
        var change = Find(code).Single(c => c.Operator == "ReplaceOperator");
        var failure = Assert.ThrowsExactly<InvalidDataException>(() => change.Apply(code.Replace("n > 0", "n < 0")));
        StringAssert.StartsWith(failure.Message, "The source no longer matches the discovered change " + change.Id);
        Assert.ThrowsExactly<InvalidDataException>(() => change.Apply("short"));
    }

    [TestMethod]
    public void Apply_EveryDiscoveredChange_ProducesCodeThatStillParses()
    {
        const string code = "public static class C { public static int Rule(int n) { if (n > 0 && n < 10) return n * 2; return 0; } }";
        foreach (var change in Find(code))
        {
            var tree = CSharpSyntaxTree.ParseText(change.Apply(code));
            Assert.AreEqual(0, tree.GetDiagnostics().Count(d => d.Severity == DiagnosticSeverity.Error), change.Operator + " " + change.Alteration);
        }
    }

    [TestMethod]
    public void Alteration_ForLongOrMultiLineText_IsShortAndOnOneLine()
    {
        var change = new Change("id", "src/M/F.cs", 1, "X", 0, 0, "new", "first line\r\n   second   line " + new string('x', 80));
        Assert.IsFalse(change.Alteration.Contains('\n', StringComparison.Ordinal));
        Assert.IsTrue(change.Alteration.StartsWith("first line second line", StringComparison.Ordinal));
        Assert.IsTrue(change.Alteration.Contains("...", StringComparison.Ordinal));
        Assert.AreEqual("a -> b", new Change("i", "src/M/F.cs", 1, "X", 0, 0, "b", "a").Alteration);
    }

    [TestMethod]
    public void Module_ComesFromTheSecondPathSegment() =>
        Assert.AreEqual("TalosStep.Core", new Change("i", "src/TalosStep.Core/AttemptId.cs", 1, "X", 0, 0, "b", "a").Module);

    [TestMethod]
    public void Hash_OfTheSameText_IsStableAndSensitiveToChange()
    {
        Assert.AreEqual(Discovery.Hash("a"), Discovery.Hash("a"));
        Assert.AreNotEqual(Discovery.Hash("a"), Discovery.Hash("b"));
        Assert.AreEqual(64, Discovery.Hash("a").Length);
    }
}
