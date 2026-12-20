using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Gherkin;

namespace TalosStep.Tests;

[TestClass]
public sealed class GherkinErrorTests
{
    private const string Head = "Feature: F\n";
    private const string Outline = "Feature: F\nScenario Outline: S\nGiven <a>\nExamples:\n";

    private static void Rejects(string text, int line, int column, string cause)
    {
        var failure = Assert.ThrowsExactly<FormatException>(() => FeatureReader.Parse(text, "t.feature"));
        Assert.AreEqual($"t.feature({line},{column}): {cause}", failure.Message);
    }

    [TestMethod]
    [DataRow(Head + "@a b\nScenario: S\nGiven x", 2, 1, "Invalid tag.")]
    [DataRow(Head + "@\nScenario: S\nGiven x", 2, 1, "Invalid tag.")]
    [DataRow(Head + "@ok @\nScenario: S\nGiven x", 2, 1, "Invalid tag.")]
    public void TagsMustStartWithAnAtSignAndHaveAName(string text, int line, int column, string cause) =>
        Rejects(text, line, column, cause);

    [TestMethod]
    [DataRow("Feature: A\nFeature: B", 2, 1)]
    [DataRow("Feature: A\nBusiness Need: B", 2, 1)]
    [DataRow("Ability: A\nFeature: B", 2, 1)]
    public void OnlyOneFeatureIsAllowed(string text, int line, int column) =>
        Rejects(text, line, column, "A document can contain only one feature.");

    [TestMethod]
    [DataRow("Rule: R")]
    [DataRow("Scenario: S")]
    [DataRow("Background:")]
    [DataRow("Examples:")]
    public void EveryDeclarationNeedsAFeatureFirst(string text) => Rejects(text, 1, 1, "Expected a feature.");

    [TestMethod]
    [DataRow(Head + "Scenario: S\nGiven a\nExamples:", 4)]
    [DataRow(Head + "Examples:", 2)]
    [DataRow(Head + "Scenario Outline: S\nGiven a\nRule: R\nExamples:", 5)]
    [DataRow(Head + "Background:\nGiven a\nExamples:", 4)]
    public void ExamplesBelongToAnOutline(string text, int line) =>
        Rejects(text, line, 1, "Examples require a scenario outline.");

    [TestMethod]
    [DataRow(Head + "@t\nGiven a", 3)]
    [DataRow(Head + "@t\n| a |", 3)]
    [DataRow("Given a", 1)]
    [DataRow("loose text", 1)]
    public void ContentMustFollowAFeatureWithoutPendingTags(string text, int line) =>
        Rejects(text, line, 1, "A declaration must follow tags.");

    [TestMethod]
    [DataRow(Head + "Given a", 2)]
    [DataRow(Outline + "| a |\n| 1 |\nWhen b", 7)]
    public void AStepNeedsAnOpenScenarioOrBackground(string text, int line) =>
        Rejects(text, line, 1, "A scenario or background is required.");

    [TestMethod]
    public void ContinuationKeywordsStartInTheGivenPhaseWhenNothingPrecedesThem()
    {
        var only = FeatureReader.Parse(Head + "Scenario: S\nAnd a\nBut b\n* c\nThen d\nAnd e").Single();
        CollectionAssert.AreEqual(new[] { "Given", "Given", "Given", "Then", "Then" }, only.Steps.Select(s => s.Phase).ToArray());
        var background = FeatureReader.Parse(Head + "Background:\n* ready\nScenario: S\nWhen x").Single();
        Assert.AreEqual("Given", background.Steps[0].Phase);
        Assert.AreEqual("When", background.Steps[1].Phase);
    }

    [TestMethod]
    public void ExampleRowsMustMatchTheHeaderWidth() =>
        Rejects(Outline + "| a | b |\n| 1 |", 6, 1, "Inconsistent examples row.");

    [TestMethod]
    [DataRow(Head + "| a |", 2)]
    [DataRow(Head + "Scenario: S\n| a |", 3)]
    [DataRow(Head + "Scenario: S\nGiven a\n```\nx\n```\n| a |", 7)]
    public void ATableNeedsAStepWithoutADocString(string text, int line) => Rejects(text, line, 1, "Unexpected table.");

    [TestMethod]
    public void AStepTableMustKeepOneWidth() =>
        Rejects(Head + "Scenario: S\nGiven a\n| a | b |\n| x |", 5, 1, "Inconsistent step table.");

    [TestMethod]
    [DataRow(Head + "\"\"\"\nx\n\"\"\"", 2)]
    [DataRow(Head + "Scenario: S\n\"\"\"\nx\n\"\"\"", 3)]
    [DataRow(Outline + "\"\"\"\nx\n\"\"\"", 5)]
    [DataRow(Head + "Scenario: S\nGiven a\n\"\"\"\nx\n\"\"\"\n\"\"\"\ny\n\"\"\"", 7)]
    [DataRow(Head + "Scenario: S\nGiven a\n| a |\n```\nx\n```", 5)]
    public void ADocStringNeedsOneOpenStepWithoutOtherArguments(string text, int line) =>
        Rejects(text, line, 1, "Unexpected Doc String.");

    [TestMethod]
    public void AnUnterminatedDocStringReportsWhereItStarted() =>
        Rejects(Head + "Scenario: S\nGiven a\n  ```text\n  open", 4, 3, "Unterminated Doc String.");

    [TestMethod]
    public void DocStringsKeepIndentationEscapesAndOptionalTypes()
    {
        var plain = FeatureReader.Parse(Head + "Scenario: S\nGiven a\n  \"\"\"\n  one\n    two\n\n  \\\"\"\"\n  \"\"\"").Single();
        var document = plain.Steps[0].Document!;
        Assert.AreEqual("one\n  two\n\n\"\"\"", document.Text);
        Assert.IsNull(document.ContentType);
        var typed = FeatureReader.Parse(Head + "Scenario: S\nGiven a\n```  json \n{ }\n```").Single().Steps[0].Document!;
        Assert.AreEqual("{ }", typed.Text);
        Assert.AreEqual("json", typed.ContentType);
        var shallow = FeatureReader.Parse(Head + "Scenario: S\nGiven a\n    \"\"\"\n  left\n    \"\"\"").Single().Steps[0].Document!;
        Assert.AreEqual("left", shallow.Text.TrimStart());
    }

    [TestMethod]
    [DataRow(Head + "Scenario: S\nGiven a\nloose text", 4, 1)]
    [DataRow(Head + "  Given: x", 2, 3)]
    [DataRow(Head + "Scenario: S\nGiven a\n| a |\nloose", 5, 1)]
    [DataRow(Head + "Scenario: S\n  When", 3, 3)]
    public void LooseTextIsOnlyADescriptionRightAfterAHeader(string text, int line, int column) =>
        Rejects(text, line, column, "Unexpected content.");

    [TestMethod]
    public void DescriptionsAreAllowedAfterHeadersAndTagsReopenNothing()
    {
        var cases = FeatureReader.Parse(Head + "  A free text description\nRule: R\n  More text\nScenario: S\n  Text again\nGiven a");
        Assert.AreEqual(1, cases.Length);
        Assert.AreEqual("R", cases[0].Rule);
    }

    [TestMethod]
    [DataRow("", 1)]
    [DataRow("\n\n", 3)]
    [DataRow("Feature: F", 1)]
    [DataRow(Head + "Rule: R", 2)]
    [DataRow(Head + "Scenario: S\nGiven a\n@dangling", 4)]
    public void IncompleteDocumentsReportTheLastLine(string text, int line) =>
        Rejects(text, line, 1, "Incomplete feature document.");

    [TestMethod]
    public void AScenarioNeedsItsOwnSteps() =>
        Rejects(Head + "Background:\nGiven a\nScenario: S", 4, 1, "Scenario has no steps.");

    [TestMethod]
    public void AnOutlineNeedsExamples() =>
        Rejects(Head + "Scenario Outline: S\nGiven a", 2, 1, "Outline has no examples.");

    [TestMethod]
    [DataRow(Outline + "| a |", 4)]
    [DataRow(Outline, 4)]
    public void ExamplesNeedAHeaderAndAtLeastOneRow(string text, int line) =>
        Rejects(text, line, 1, "Examples require headers and data.");

    [TestMethod]
    [DataRow(Outline + "| a | a |\n| 1 | 2 |")]
    [DataRow(Outline + "| a |  |\n| 1 | 2 |")]
    [DataRow(Outline + "|  |\n| 1 |")]
    public void ExampleColumnsNeedUniqueNames(string text) => Rejects(text, 4, 1, "Blank or duplicate example name.");

    [TestMethod]
    [DataRow(Outline + "| caseId | a |\n| X-1 | 1 |\n| x-1 | 2 |", 7)]
    [DataRow(Outline + "| caseId | a |\n|  | 1 |", 6)]
    [DataRow(Outline + "| caseId | a |\n|    | 1 |", 6)]
    public void ExampleRowsNeedDistinctNonBlankIds(string text, int line) =>
        Rejects(text, line, 1, "Blank or duplicate case ID.");

    [TestMethod]
    public void TwoScenariosCannotShareATag() =>
        Rejects(Head + "@X-1\nScenario: A\nGiven a\n@x-1\nScenario: B\nGiven b", 6, 1, "Blank or duplicate case ID.");

    [TestMethod]
    public void UntaggedCasesGetStableIdsFromFileAndLines()
    {
        var plain = FeatureReader.Parse(Head + "Scenario: S\nGiven a", "my.feature").Single();
        Assert.AreEqual("my-2-0", plain.Id);
        var rows = FeatureReader.Parse(Outline + "| a |\n| 1 |\n| 2 |", "my.feature");
        CollectionAssert.AreEqual(new[] { "my-2-6", "my-2-7" }, rows.Select(r => r.Id).ToArray());
    }

    [TestMethod]
    public void AnUnknownPlaceholderNamesTheMissingColumn()
    {
        var failure = Assert.ThrowsExactly<FormatException>(() =>
            FeatureReader.Parse("Feature: F\nScenario Outline: S\nGiven <missing> value\nExamples:\n| a |\n| 1 |", "t.feature"));
        Assert.AreEqual("t.feature(3,1): Missing example column missing.", failure.Message);
    }

    [TestMethod]
    public void OnlyXmlDocStringsKeepMarkupThatLooksLikeAPlaceholder()
    {
        const string source = "Feature: F\nScenario Outline: S\nGiven <a>\n```xml\n<item>\n</item>\n```\nExamples:\n| a |\n| 1 |";
        var xml = Expect.Succeeds(() => FeatureReader.Parse(source)).Single();
        Assert.AreEqual("1", xml.Steps[0].Text);
        Assert.AreEqual("<item>\n</item>", xml.Steps[0].Document!.Text);
        var failure = Assert.ThrowsExactly<FormatException>(() => FeatureReader.Parse(source.Replace("```xml", "```text"), "t.feature"));
        Assert.AreEqual("t.feature(3,1): Missing example column item.", failure.Message);
    }

    [TestMethod]
    [DataRow("Scenario Outline: A <b>bold</b> title\nGiven <a>\n", 2)]
    [DataRow("Scenario Outline: S\nGiven <a> and <b>bold</b>\n", 3)]
    [DataRow("Scenario Outline: S\nGiven <a>\n| <b>bold</b> |\n", 3)]
    public void MarkupOutsideAnXmlDocStringIsAlwaysAPlaceholder(string scenario, int line)
    {
        var failure = Assert.ThrowsExactly<FormatException>(() => FeatureReader.Parse("Feature: F\n" + scenario + "Examples:\n| a |\n| 1 |", "t.feature"));
        Assert.AreEqual($"t.feature({line},1): Missing example column b.", failure.Message);
    }

    [TestMethod]
    public void UnknownEscapesInCellsAreKeptLiterally()
    {
        var table = FeatureReader.Parse(Head + "Scenario: S\nGiven a\n| a\\x | \\ | b\\\\c |").Single().Steps[0].Table;
        Assert.AreEqual(@"a\x", table[0][0]);
        Assert.AreEqual(@"\", table[0][1]);
        Assert.AreEqual(@"b\c", table[0][2]);
    }

    [TestMethod]
    [DataRow("| a", 4)]
    [DataRow("| a | b", 4)]
    [DataRow("|", 4)]
    [DataRow("| a |x", 4)]
    [DataRow("| a \\", 4)]
    public void TableRowsMustEndWithAPipe(string row, int line) =>
        Rejects(Head + "Scenario: S\nGiven a\n" + row, line, 1, "Incomplete table row.");

    [TestMethod]
    [DataRow(Head + "# language: en", 2)]
    [DataRow("\n# language: en\nFeature: F", 2)]
    [DataRow("# a comment\n# language: en\nFeature: F", 2)]
    [DataRow("Feature: F\n# language: fr", 2)]
    public void TheLanguageDirectiveMustBeTheFirstLine(string text, int line) =>
        Rejects(text, line, 1, "The language directive must be the first line of the file.");

    [TestMethod]
    [DataRow("# language:\nFeature: F")]
    [DataRow("#language:   \nFeature: F")]
    public void TheLanguageDirectiveNeedsADialectCode(string text) =>
        Rejects(text, 1, 1, "The language directive needs a dialect code. Use '# language: en'.");

    [TestMethod]
    [DataRow("#language: en-GB\nFeature: F", "en-GB")]
    [DataRow("# language: fr\nFeature: F", "fr")]
    [DataRow("# language: de\nFeature: Größe", "de")]
    [DataRow("# language: en extra\nFeature: F", "en extra")]
    [DataRow("# language: EN\nFeature: F", "EN")]
    public void AnotherDialectIsRejectedWithItsCode(string text, string code) =>
        Rejects(text, 1, 1, $"Unsupported dialect '{code}'. Only 'en' is supported.");

    [TestMethod]
    [DataRow("#language:en\nFeature: F\nScenario: S\nGiven a")]
    [DataRow("# language : en  \nFeature: F\nScenario: S\nGiven a")]
    [DataRow("\uFEFF# language: en\nFeature: F\nScenario: S\nGiven a")]
    [DataRow("# a plain comment\nFeature: F\nScenario: S\nGiven a")]
    public void EnglishDeclarationsAndOrdinaryCommentsAreAccepted(string text) =>
        Assert.AreEqual(1, FeatureReader.Parse(text).Length);

    [TestMethod]
    [DataRow(Head + "@t\nBackground:", 3)]
    [DataRow(Head + "Scenario: S\nGiven a\nBackground:\nGiven b", 4)]
    [DataRow(Head + "Rule: R\nBackground:\nGiven a\nBackground:\nGiven b", 5)]
    [DataRow(Head + "Rule: R\nScenario: S\nGiven a\nBackground:\nGiven b", 5)]
    public void ABackgroundMustComeFirstAndOnlyOncePerScope(string text, int line) =>
        Rejects(text, line, 1, "Misplaced or duplicate background.");

    [TestMethod]
    public void EachRuleCanHaveItsOwnBackgroundAfterAnEarlierRule()
    {
        var cases = FeatureReader.Parse(Head + "Background:\nGiven base\nRule: A\nBackground:\nGiven a\nScenario: S1\nWhen x\n" +
            "Rule: B\nBackground:\nGiven b\nScenario: S2\nWhen y");
        CollectionAssert.AreEqual(new[] { "base", "a", "x" }, cases[0].Steps.Select(s => s.Text).ToArray());
        CollectionAssert.AreEqual(new[] { "base", "b", "y" }, cases[1].Steps.Select(s => s.Text).ToArray());
    }

    [TestMethod]
    public void TagsFromFeatureRuleScenarioAndExamplesAreMergedWithoutRepeats()
    {
        var row = FeatureReader.Parse("@f @shared\nFeature: F\n@r\nRule: R\n@s @shared\nScenario Outline: S\nGiven <a>\n@e\nExamples:\n| a |\n| 1 |").Single();
        CollectionAssert.AreEqual(new[] { "f", "shared", "r", "s", "e" }, row.Tags.ToArray());
    }

    [TestMethod]
    public void FilesMustBeValidUtf8()
    {
        string path = Path.Combine(Path.GetTempPath(), "talos-" + Guid.NewGuid().ToString("N") + ".feature");
        try
        {
            File.WriteAllBytes(path, [0x46, 0x65, 0xFF, 0xFE]);
            Assert.ThrowsExactly<System.Text.DecoderFallbackException>(() => FeatureReader.Read(path));
            File.WriteAllText(path, "Feature: F\nScenario: S\nGiven a");
            Assert.AreEqual(Path.GetFileNameWithoutExtension(path) + "-2-0", FeatureReader.Read(path).Single().Id);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
