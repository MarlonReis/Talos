using System.Collections.Immutable;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Gherkin;

namespace TalosStep.Tests;

[TestClass]
public sealed class GherkinLexerTests
{
    private static ImmutableArray<Token> Lex(string text) => new FeatureLexer().Tokenize(new("t.feature", text));

    private static TokenKind[] Kinds(string text) => Lex(text).Select(t => t.Kind).ToArray();

    [TestMethod]
    public void Tokenize_EveryLineKind_BecomesOneTokenInFileOrder()
    {
        var tokens = Lex("@a @b\nFeature: F\n  free text\nBackground: B\nScenario Outline: O\nGiven x\n* y\n| a | b |\n```xml\n<a/>\n```\nExamples:\nGiven: z\nWhen");
        CollectionAssert.AreEqual(new[]
        {
            TokenKind.Tags, TokenKind.Feature, TokenKind.Text, TokenKind.Background, TokenKind.Outline, TokenKind.Step, TokenKind.Step,
            TokenKind.Row, TokenKind.DocString, TokenKind.Examples, TokenKind.Malformed, TokenKind.Malformed, TokenKind.EndOfFile
        }, tokens.Select(t => t.Kind).ToArray());
        CollectionAssert.AreEqual(new[] { "a", "b" }, tokens[0].Items.ToArray());
        Assert.AreEqual("F", tokens[1].Text);
        Assert.AreEqual("Feature", tokens[1].Keyword);
        Assert.AreEqual("free text", tokens[2].Text);
        Assert.AreEqual("*", tokens[6].Keyword);
        Assert.AreEqual("y", tokens[6].Text);
        CollectionAssert.AreEqual(new[] { "a", "b" }, tokens[7].Items.ToArray());
        Assert.AreEqual("<a/>", tokens[8].Document!.Text);
        Assert.AreEqual("xml", tokens[8].Document!.ContentType);
        Assert.AreEqual("Given: z", tokens[10].Text);
    }

    [TestMethod]
    [DataRow("Feature: x", TokenKind.Feature, "Feature")]
    [DataRow("Business Need: x", TokenKind.Feature, "Business Need")]
    [DataRow("Ability: x", TokenKind.Feature, "Ability")]
    [DataRow("Rule: x", TokenKind.Rule, "Rule")]
    [DataRow("Background: x", TokenKind.Background, "Background")]
    [DataRow("Scenario: x", TokenKind.Scenario, "Scenario")]
    [DataRow("Example: x", TokenKind.Scenario, "Example")]
    [DataRow("Scenario Outline: x", TokenKind.Outline, "Scenario Outline")]
    [DataRow("Scenario Template: x", TokenKind.Outline, "Scenario Template")]
    [DataRow("Examples: x", TokenKind.Examples, "Examples")]
    [DataRow("Scenarios: x", TokenKind.Examples, "Scenarios")]
    public void Tokenize_EachHeaderKeywordAndAlias_MapsToItsKindAndKeepsTheKeyword(string line, TokenKind kind, string keyword)
    {
        var token = Lex(line)[0];
        Assert.AreEqual(kind, token.Kind);
        Assert.AreEqual(keyword, token.Keyword);
        Assert.AreEqual("x", token.Text);
    }

    [TestMethod]
    [DataRow("Given a", "Given")]
    [DataRow("When a", "When")]
    [DataRow("Then a", "Then")]
    [DataRow("And a", "And")]
    [DataRow("But a", "But")]
    [DataRow("* a", "*")]
    [DataRow("Given\ta", "Given")]
    public void Tokenize_EveryStepKeyword_BecomesAStepWithItsSentence(string line, string keyword)
    {
        var token = Lex(line)[0];
        Assert.AreEqual(TokenKind.Step, token.Kind);
        Assert.AreEqual(keyword, token.Keyword);
        Assert.AreEqual("a", token.Text);
    }

    [TestMethod]
    [DataRow("Given I see Rule: x")]
    [DataRow("When the Scenario: is shown")]
    [DataRow("Then Feature: x is read")]
    public void Tokenize_AColonInsideAStep_DoesNotMakeAHeader(string line) =>
        Assert.AreEqual(TokenKind.Step, Lex(line)[0].Kind);

    [TestMethod]
    [DataRow("Example of a sentence")]
    [DataRow("Scenario Outline : x")]
    [DataRow("feature: x")]
    [DataRow("Givenx")]
    [DataRow("Scenarios x")]
    public void Tokenize_NearMissesOfKeywords_AreFreeText(string line) =>
        Assert.AreEqual(TokenKind.Text, Lex(line)[0].Kind);

    [TestMethod]
    [DataRow("Given: x")]
    [DataRow("Given:")]
    [DataRow("When")]
    [DataRow("Then")]
    [DataRow("And:")]
    [DataRow("But")]
    public void Tokenize_AStepKeywordWithoutASentence_IsMalformedAndNeverADescription(string line) =>
        Assert.AreEqual(TokenKind.Malformed, Lex(line)[0].Kind);

    [TestMethod]
    public void Tokenize_Positions_UseOneBasedLinesAndTheColumnOfTheFirstCharacter()
    {
        var tokens = Lex("Feature: F\n    Given a\n\t* b");
        Assert.AreEqual(new Location("t.feature", 1, 1), tokens[0].At);
        Assert.AreEqual(new Location("t.feature", 2, 5), tokens[1].At);
        Assert.AreEqual(new Location("t.feature", 3, 2), tokens[2].At);
    }

    [TestMethod]
    [DataRow("", 1, 1)]
    [DataRow("\n\n", 3, 1)]
    [DataRow("Feature: F", 1, 1)]
    [DataRow("Feature: F\n  ", 2, 3)]
    [DataRow("Feature: F\n\n   Given a\n", 4, 1)]
    public void Tokenize_TheLastTokenIsTheEndOfFileAtTheLastLine(string text, int line, int column)
    {
        var last = Lex(text)[^1];
        Assert.AreEqual(TokenKind.EndOfFile, last.Kind);
        Assert.AreEqual(new Location("t.feature", line, column), last.At);
    }

    [TestMethod]
    public void Tokenize_CrLfCrAndLfLineEndings_GiveTheSameTokensAndDocStringText()
    {
        const string body = "Feature: F\n@t\nScenario: S\nGiven a\n\"\"\"\none\ntwo\n\"\"\"\n";
        var lf = Lex(body);
        foreach (var variant in new[] { body.Replace("\n", "\r\n"), body.Replace("\n", "\r") })
        {
            var other = Lex(variant);
            CollectionAssert.AreEqual(lf.Select(t => (t.Kind, t.At)).ToArray(), other.Select(t => (t.Kind, t.At)).ToArray());
            Assert.AreEqual("one\ntwo", other.Single(t => t.Kind == TokenKind.DocString).Document!.Text);
        }
    }

    [TestMethod]
    public void Tokenize_AByteOrderMarkAndOrdinaryComments_AreIgnored()
    {
        var tokens = Lex("\uFEFF# comment\n  # another\nFeature: F");
        CollectionAssert.AreEqual(new[] { TokenKind.Feature, TokenKind.EndOfFile }, tokens.Select(t => t.Kind).ToArray());
        Assert.AreEqual(3, tokens[0].At.Line);
    }

    [TestMethod]
    public void Tokenize_TagsAndHeadersWithUnicode_KeepEveryCharacter()
    {
        var tokens = Lex("@東京 @naïve @😀\nFeature: Größe ✓\n  Given café \"ü\"");
        CollectionAssert.AreEqual(new[] { "東京", "naïve", "😀" }, tokens[0].Items.ToArray());
        Assert.AreEqual("Größe ✓", tokens[1].Text);
        Assert.AreEqual("café \"ü\"", tokens[2].Text);
    }

    [TestMethod]
    public void Tokenize_TableCells_ApplyEscapesAndKeepUnicodeAndEmptyCells()
    {
        var row = Lex("| a\\|b | c\\nd | e\\\\f | ß 日本 😀 |  | x\\y |").First(t => t.Kind == TokenKind.Row);
        CollectionAssert.AreEqual(new[] { "a|b", "c\nd", @"e\f", "ß 日本 😀", "", @"x\y" }, row.Items.ToArray());
    }

    [TestMethod]
    public void Tokenize_DocStrings_TrimTheFenceIndentationAndOnlyTheClosingFenceOfTheSameKindEndsThem()
    {
        var plain = Lex("    \"\"\"\n    a\n  b\n      c\n\n    ```\n    \\\"\"\"\n    \"\"\"").Single(t => t.Kind == TokenKind.DocString);
        Assert.AreEqual("a\nb\n  c\n\n```\n\"\"\"", plain.Document!.Text);
        Assert.IsNull(plain.Document.ContentType);
        var ticks = Lex("```json\n\"\"\"\n```").Single(t => t.Kind == TokenKind.DocString);
        Assert.AreEqual("\"\"\"", ticks.Document!.Text);
        Assert.AreEqual("json", ticks.Document.ContentType);
    }

    [TestMethod]
    public void Tokenize_AnEmptyDocString_HasEmptyText()
    {
        var document = Lex("\"\"\"\n\"\"\"").Single(t => t.Kind == TokenKind.DocString).Document!;
        Assert.AreEqual("", document.Text);
    }

    [TestMethod]
    public void Tokenize_LinesInsideADocString_AreNeverLexedAsDeclarations()
    {
        var tokens = Lex("\"\"\"\nFeature: x\n@tag\n| a |\n# language: fr\n\"\"\"");
        CollectionAssert.AreEqual(new[] { TokenKind.DocString, TokenKind.EndOfFile }, tokens.Select(t => t.Kind).ToArray());
    }

    [TestMethod]
    public void Tokenize_TheDefaultDialectIsEnglishAndAnExplicitDirectiveIsAccepted()
    {
        Assert.AreEqual(TokenKind.Feature, Lex("# language: en\nFeature: F")[0].Kind);
        Assert.AreEqual(TokenKind.Feature, new FeatureLexer(Dialect.English).Tokenize(new("t.feature", "Feature: F"))[0].Kind);
        Assert.AreSame(Dialect.English, Dialect.Find("en"));
        Assert.AreEqual("en", Dialect.English.Code);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("EN")]
    [DataRow("en-GB")]
    [DataRow("fr")]
    public void Find_AnythingButEn_IsNotSupported(string code) => Assert.IsNull(Dialect.Find(code));

    [TestMethod]
    public void Tokenize_ABadTag_ReportsItsLine()
    {
        var failure = Assert.ThrowsExactly<FormatException>(() => Lex("Feature: F\n@ok bad"));
        Assert.AreEqual("t.feature(2,1): Invalid tag.", failure.Message);
    }

    [TestMethod]
    public void Tokenize_AnUnterminatedDocString_ReportsTheOpeningFence()
    {
        var failure = Assert.ThrowsExactly<FormatException>(() => Lex("Feature: F\n  \"\"\"\n  open\n"));
        Assert.AreEqual("t.feature(2,3): Unterminated Doc String.", failure.Message);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Load_InvalidBytes_FailWithAndWithoutAByteOrderMark(bool mark)
    {
        string path = Path.GetTempFileName();
        try
        {
            byte[] text = [.. "Feature: "u8, 0xFF, (byte)'x'];
            File.WriteAllBytes(path, mark ? [0xEF, 0xBB, 0xBF, .. text] : text);
            Assert.ThrowsExactly<System.Text.DecoderFallbackException>(() => FeatureSource.Load(path));
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    public void Load_ReadsStrictUtf8AndKeepsOnlyTheFileNameForDiagnostics()
    {
        string folder = Directory.CreateTempSubdirectory("talos-lexer-").FullName;
        try
        {
            string path = Path.Combine(folder, "unicode.feature");
            File.WriteAllText(path, "Feature: Größe", new System.Text.UTF8Encoding(true));
            var source = FeatureSource.Load(path);
            Assert.AreEqual("unicode.feature", source.File);
            Assert.AreEqual("Feature: Größe", source.Text);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
