using System.Collections.Immutable;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Gherkin;

namespace TalosStep.Tests;

[TestClass]
public sealed class GherkinExpansionTests
{
    private static ImmutableArray<ScenarioCase> Cases(string text, string file = "t.feature") => FeatureReader.Parse(text, file);

    [TestMethod]
    public void Expand_AnExampleRow_ReplacesEachPlaceholderOnceInTitleTextTableAndDocString()
    {
        var row = Cases("""
            Feature: F
            Scenario Outline: <a> and <b>
              Given <a> then <b>
                | <a> | <b> |
              And the file
                ```xml
                <root>
                  <a>
                </root>
                ```
              Examples:
                | a   | b |
                | <b> | x |
            """).Single();
        Assert.AreEqual("<b> and x", row.Title);
        Assert.AreEqual("<b> then x", row.Steps[0].Text);
        CollectionAssert.AreEqual(new[] { "<b>", "x" }, row.Steps[0].Table[0].ToArray());
        Assert.AreEqual("<root>\n  <b>\n</root>", row.Steps[1].Document!.Text);
    }

    [TestMethod]
    public void Expand_ColumnNamesWithUnicodeLettersAndSeparators_AreSubstituted()
    {
        var row = Cases("Feature: F\nScenario Outline: S\nGiven <名前> <a.b> <c-d> <e_f>\nExamples:\n| 名前 | a.b | c-d | e_f |\n| ß | 1 | 2 | 3 |").Single();
        Assert.AreEqual("ß 1 2 3", row.Steps[0].Text);
    }

    [TestMethod]
    public void Expand_AScenarioThatIsNotAnOutline_IsNeverSubstituted()
    {
        var row = Cases("Feature: F\nScenario: Keep <literal>\nGiven <a> stays\n  | <b> |").Single();
        Assert.AreEqual("Keep <literal>", row.Title);
        Assert.AreEqual("<a> stays", row.Steps[0].Text);
        Assert.AreEqual("<b>", row.Steps[0].Table[0][0]);
        Assert.IsNull(row.Example);
        Assert.IsNull(row.Rule);
    }

    [TestMethod]
    public void Expand_TwoExamplesBlocks_ProduceOneCasePerRowWithTheTagsOfTheirOwnBlock()
    {
        var rows = Cases("""
            @f
            Feature: F
            @r
            Rule: R
            @s @shared
            Scenario Outline: S
              Given <a>
            @e1 @shared
            Examples: One
              | a |
              | 1 |
              | 2 |
            @e2
            Examples: Two
              | a |
              | 3 |
            """);
        Assert.AreEqual(3, rows.Length);
        CollectionAssert.AreEqual(new[] { "f", "r", "s", "shared", "e1" }, rows[0].Tags.ToArray());
        CollectionAssert.AreEqual(rows[0].Tags.ToArray(), rows[1].Tags.ToArray());
        CollectionAssert.AreEqual(new[] { "f", "r", "s", "shared", "e2" }, rows[2].Tags.ToArray());
        Assert.AreEqual("R", rows[2].Rule);
        Assert.AreEqual("F", rows[2].Feature);
    }

    [TestMethod]
    public void Expand_EachCase_RecordsTheTemplateLineAndTheDataRowLine()
    {
        var rows = Cases("Feature: F\n\nScenario Outline: S\n  Given <a>\n  Examples:\n    | a |\n    | 1 |\n\n    | 2 |");
        Assert.AreEqual(new Location("t.feature", 3, 1), rows[0].Origin);
        Assert.AreEqual(new Location("t.feature", 7, 5), rows[0].Example);
        Assert.AreEqual(9, rows[1].Example!.Line);
        Assert.AreEqual(new Location("t.feature", 4, 3), rows[1].Steps[0].Origin);
    }

    [TestMethod]
    public void Expand_Backgrounds_RunFeatureThenRuleBeforeEveryCaseOfThatRuleOnly()
    {
        var cases = Cases("""
            Feature: F
            Background:
              Given feature one
              And feature two
            Scenario: Outside
              When outside
            Rule: A
              Background:
                Given rule a
              Scenario: In A
                And in a
              Scenario Outline: Row <n>
                When row <n>
                Examples:
                  | n |
                  | 1 |
            Rule: B
              Scenario: In B
                Then in b
            """);
        string[] Texts(string id) => cases.Single(c => c.Title == id).Steps.Select(s => s.Text).ToArray();
        CollectionAssert.AreEqual(new[] { "feature one", "feature two", "outside" }, Texts("Outside"));
        CollectionAssert.AreEqual(new[] { "feature one", "feature two", "rule a", "in a" }, Texts("In A"));
        CollectionAssert.AreEqual(new[] { "feature one", "feature two", "rule a", "row 1" }, Texts("Row 1"));
        CollectionAssert.AreEqual(new[] { "feature one", "feature two", "in b" }, Texts("In B"));
    }

    [TestMethod]
    public void Expand_Phases_ContinueInsideOneListAndRestartInGivenForTheNextList()
    {
        var steps = Cases("Feature: F\nBackground:\nThen ready\nRule: R\nBackground:\n* rule\nScenario: S\nAnd mine\nWhen go\nBut stop\n* more").Single().Steps;
        CollectionAssert.AreEqual(new[] { "Then", "Given", "Given", "When", "When", "When" }, steps.Select(s => s.Phase).ToArray());
        CollectionAssert.AreEqual(new[] { "Then", "*", "And", "When", "But", "*" }, steps.Select(s => s.Keyword).ToArray());
    }

    [TestMethod]
    public void Expand_UnicodeValuesInTablesAndTitles_ArePreservedWithEnglishDescriptions()
    {
        var rows = Cases("""
            # language: en
            @Unicode
            Feature: Names are stored as typed
              The descriptions are English and the data is not.

              Scenario Outline: <caseId> - store <name>
                Given the following names
                  | name   | note        |
                  | <name> | a\|b \\ c   |
                When I store "<name>"
                Examples: Several scripts
                  | caseId | name         |
                  | U-1    | Zoë Ångström |
                  | U-2    | 東京 😀      |
                  | U-3    | مرحبا        |
            """);
        CollectionAssert.AreEqual(new[] { "U-1", "U-2", "U-3" }, rows.Select(r => r.Id).ToArray());
        Assert.AreEqual("U-2 - store 東京 😀", rows[1].Title);
        Assert.AreEqual("東京 😀", rows[1].Steps[0].Table[1][0]);
        Assert.AreEqual(@"a|b \ c", rows[1].Steps[0].Table[1][1]);
        Assert.AreEqual("I store \"مرحبا\"", rows[2].Steps[1].Text);
    }

    [TestMethod]
    public void Expand_ACaseIdFromATagAndOneFromAColumn_CannotRepeatEvenWithADifferentCase()
    {
        var failure = Assert.ThrowsExactly<FormatException>(() => Cases(
            "Feature: F\n@X-1\nScenario: A\nGiven a\nScenario Outline: B\nGiven <a>\nExamples:\n| caseId | a |\n| x-1 | 1 |", "t.feature"));
        Assert.AreEqual("t.feature(9,1): Blank or duplicate case ID.", failure.Message);
    }

    [TestMethod]
    public void Expand_ACaseIdColumn_WinsOverATagAndATagWinsOverTheDerivedName()
    {
        var rows = Cases("Feature: F\n@T-1\nScenario Outline: A\nGiven <a>\nExamples:\n| caseId | a |\n| C-1 | 1 |\n" +
            "@T-2 @other\nScenario: B\nGiven b\nScenario: C\nGiven c", "named.feature");
        CollectionAssert.AreEqual(new[] { "C-1", "T-2", "named-11-0" }, rows.Select(r => r.Id).ToArray());
    }

    [TestMethod]
    public void Expand_ATagThatIsNotACaseId_IsOnlyAGroupingLabel()
    {
        var row = Cases("Feature: F\n@123 @-1 @A-B @A-1x\nScenario: S\nGiven a", "plain.feature").Single();
        Assert.AreEqual("plain-3-0", row.Id);
        CollectionAssert.AreEqual(new[] { "123", "-1", "A-B", "A-1x" }, row.Tags.ToArray());
    }

    [TestMethod]
    public void Expand_AMissingColumnInABackground_NamesTheBackgroundStep()
    {
        var failure = Assert.ThrowsExactly<FormatException>(() => Cases(
            "Feature: F\nBackground:\nGiven <ghost>\nScenario Outline: S\nGiven <a>\nExamples:\n| a |\n| 1 |", "t.feature"));
        Assert.AreEqual("t.feature(3,1): Missing example column ghost.", failure.Message);
    }

    [TestMethod]
    public void Expand_TheAcceptanceScenarioOfTheDocumentValidation_ProducesOneNegativeCase()
    {
        var row = Cases("""
            # language: en
            @Desktop
            Feature: Document validation
              Background:
                Given the validator is ready
              Rule: A document identifier is required
                @Negative
                Scenario Outline: <caseId> - Reject <problem>
                  Given I have the following XML file
                    ```xml
                    <content>
                    ```
                  When I validate the file
                  Then I see the following validation result
                    | field   | value       |
                    | status  | rejected    |
                    | message | invalid XML |
                  But I do not see a success message
                  Examples: Missing identifiers
                    | caseId  | problem     | content        |
                    | XML-002 | an empty id | <Demo id="" /> |
            """).Single();
        Assert.AreEqual("XML-002", row.Id);
        Assert.AreEqual("XML-002 - Reject an empty id", row.Title);
        Assert.AreEqual("A document identifier is required", row.Rule);
        CollectionAssert.AreEqual(new[] { "Desktop", "Negative" }, row.Tags.ToArray());
        CollectionAssert.AreEqual(new[] { "Given", "Given", "When", "Then", "Then" }, row.Steps.Select(s => s.Phase).ToArray());
        Assert.AreEqual("<Demo id=\"\" />", row.Steps[1].Document!.Text);
        Assert.AreEqual("xml", row.Steps[1].Document!.ContentType);
        Assert.AreEqual(3, row.Steps[3].Table.Length);
        Assert.AreEqual("But", row.Steps[4].Keyword);
    }

    private sealed class Recorder(List<string> calls) : ILexer, IFeatureParser, ISyntaxValidator, ICaseExpander
    {
        public ImmutableArray<Token> Tokenize(FeatureSource source)
        {
            calls.Add("lex");
            return new FeatureLexer().Tokenize(source);
        }

        public FeatureSyntax Parse(ImmutableArray<Token> tokens)
        {
            calls.Add("parse");
            return new FeatureParser().Parse(tokens);
        }

        public void Validate(FeatureSyntax feature)
        {
            calls.Add("validate");
            new SyntaxValidator().Validate(feature);
        }

        public ImmutableArray<ScenarioCase> Expand(FeatureSyntax feature)
        {
            calls.Add("expand");
            return new CaseExpander().Expand(feature);
        }
    }

    [TestMethod]
    public void Pipeline_InjectedStages_RunInOrderAndGiveTheSameCasesAsTheDefaults()
    {
        List<string> calls = [];
        var stage = new Recorder(calls);
        var pipeline = new FeaturePipeline(stage, stage, stage, stage);
        const string text = "Feature: F\nScenario Outline: S\nGiven <a>\nExamples:\n| a |\n| 1 |\n| 2 |";
        var injected = pipeline.Read(new("t.feature", text));
        CollectionAssert.AreEqual(new[] { "lex", "parse", "validate", "expand" }, calls);
        CollectionAssert.AreEqual(injected.Select(c => c.Id).ToArray(), Cases(text).Select(c => c.Id).ToArray());
        CollectionAssert.AreEqual(injected.Select(c => c.Steps[0].Text).ToArray(), Cases(text).Select(c => c.Steps[0].Text).ToArray());
    }

    [TestMethod]
    public void Analyze_Only_StopsBeforeExpansion()
    {
        List<string> calls = [];
        var stage = new Recorder(calls);
        new FeaturePipeline(stage, stage, stage, stage).Analyze(new("t.feature", "Feature: F\nScenario: S\nGiven a"));
        CollectionAssert.AreEqual(new[] { "lex", "parse", "validate" }, calls);
    }

    private sealed class FixedExpander : ICaseExpander
    {
        public ImmutableArray<ScenarioCase> Expand(FeatureSyntax feature) =>
            [new("X-1", feature.Name, null, "fixed", feature.At, null, [], [])];
    }

    [TestMethod]
    public void Pipeline_AnotherExpander_ReplacesTheExpansionWithoutTouchingTheOtherStages()
    {
        var pipeline = new FeaturePipeline(new FeatureLexer(), new FeatureParser(), new SyntaxValidator(), new FixedExpander());
        var only = pipeline.Read(new("t.feature", "Feature: Name\nScenario: S\nGiven a")).Single();
        Assert.AreEqual("X-1", only.Id);
        Assert.AreEqual("Name", only.Feature);
    }

    [TestMethod]
    public void Pipeline_ABrokenDocument_FailsInTheFirstStageThatCanSeeTheProblem()
    {
        List<string> calls = [];
        var stage = new Recorder(calls);
        var pipeline = new FeaturePipeline(stage, stage, stage, stage);
        Assert.ThrowsExactly<FormatException>(() => pipeline.Read(new("t.feature", "Feature: F\nScenario: S")));
        CollectionAssert.AreEqual(new[] { "lex", "parse", "validate" }, calls);
    }
}
