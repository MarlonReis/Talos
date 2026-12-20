using System.Collections.Immutable;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Gherkin;

namespace TalosStep.Tests;

[TestClass]
public sealed class GherkinSyntaxTests
{
    private const string Document = """
        # language: en
        @top
        Business Need: Payments
          Pays people on time.
          Never twice.

          Background: Shared setup
            Runs first.
            Given the service is up

          @fast
          Example: Simple
            Given a
              | k | v |
              | 1 | 2 |
            When b
            Then c
              ```text
              body
              ```

          @tablet
          Rule: Rounding
            Applies to amounts.

            Background:
              Given rounding is on

            @r1
            Scenario Template: Row <n>
              Describes the row.
              Given <n>
            @e1
            Scenarios: First block
              Lists numbers.
              | n |
              | 1 |
              | 2 |
            Examples:
              | n |
              | 3 |

          Rule: Empty of rows
            Scenario: Last
              Given x
        """;

    private static FeatureSyntax Tree(string text = Document) => FeaturePipeline.Default.Analyze(new("t.feature", text));

    [TestMethod]
    public void Analyze_ADeclarationWithoutADescription_HasAnEmptyListAndNeverAMissingOne()
    {
        var tree = Tree("Feature: F\nScenario: S\nGiven a");
        Assert.IsFalse(tree.Description.IsDefault);
        Assert.IsFalse(tree.Scenarios[0].Description.IsDefault);
        Assert.IsTrue(tree.Description.IsEmpty);
    }

    [TestMethod]
    public void Analyze_ADocument_ProducesTheTreeInFileOrderWithEveryKeywordKept()
    {
        var feature = Tree();
        Assert.AreEqual("Business Need", feature.Keyword);
        Assert.AreEqual("Payments", feature.Name);
        CollectionAssert.AreEqual(new[] { "top" }, feature.Tags.ToArray());
        CollectionAssert.AreEqual(new[] { "Pays people on time.", "Never twice." }, feature.Description.ToArray());
        Assert.AreEqual(new Location("t.feature", 3, 1), feature.At);

        Assert.AreEqual("Shared setup", feature.Background!.Name);
        CollectionAssert.AreEqual(new[] { "Runs first." }, feature.Background.Description.ToArray());
        Assert.AreEqual("the service is up", feature.Background.Steps.Single().Text);

        var simple = feature.Scenarios.Single();
        Assert.AreEqual("Example", simple.Keyword);
        Assert.IsFalse(simple.IsOutline);
        CollectionAssert.AreEqual(new[] { "fast" }, simple.Tags.ToArray());
        CollectionAssert.AreEqual(new[] { "Given", "When", "Then" }, simple.Steps.Select(s => s.Keyword).ToArray());
        Assert.IsTrue(simple.Examples.IsEmpty);

        Assert.AreEqual(2, feature.Rules.Length);
        var rounding = feature.Rules[0];
        CollectionAssert.AreEqual(new[] { "tablet" }, rounding.Tags.ToArray());
        CollectionAssert.AreEqual(new[] { "Applies to amounts." }, rounding.Description.ToArray());
        Assert.AreEqual("rounding is on", rounding.Background!.Steps.Single().Text);
        Assert.IsNull(feature.Rules[1].Background);
        Assert.AreEqual("Last", feature.Rules[1].Scenarios.Single().Name);
    }

    [TestMethod]
    public void Analyze_AnOutline_KeepsEachExamplesBlockWithItsOwnTagsDescriptionAndRows()
    {
        var outline = Tree().Rules[0].Scenarios.Single();
        Assert.IsTrue(outline.IsOutline);
        Assert.AreEqual("Scenario Template", outline.Keyword);
        CollectionAssert.AreEqual(new[] { "Describes the row." }, outline.Description.ToArray());
        Assert.AreEqual(2, outline.Examples.Length);
        var first = outline.Examples[0];
        Assert.AreEqual("Scenarios", first.Keyword);
        Assert.AreEqual("First block", first.Name);
        CollectionAssert.AreEqual(new[] { "e1" }, first.Tags.ToArray());
        CollectionAssert.AreEqual(new[] { "Lists numbers." }, first.Description.ToArray());
        Assert.AreEqual(3, first.Rows.Length);
        Assert.AreEqual(0, outline.Examples[1].Tags.Length);
        Assert.AreEqual("3", outline.Examples[1].Rows[1].Cells.Single());
        Assert.IsTrue(first.Rows[1].At.Line > first.At.Line);
    }

    [TestMethod]
    public void Analyze_AStepArgument_IsEitherADataTableWithPositionsOrADocString()
    {
        var steps = Tree().Scenarios.Single().Steps;
        Assert.IsNull(steps[0].Document);
        Assert.AreEqual(2, steps[0].Table.Length);
        Assert.AreEqual("v", steps[0].Table[0].Cells[1]);
        Assert.AreEqual(steps[0].At.Line + 2, steps[0].Table[1].At.Line);
        Assert.AreEqual(0, steps[1].Table.Length);
        Assert.AreEqual("body", steps[2].Document!.Text);
        Assert.AreEqual("text", steps[2].Document!.ContentType);
        Assert.AreEqual(0, steps[2].Table.Length);
    }

    [TestMethod]
    public void Analyze_AnEmptyDocumentPartsAreEmptyNotNull()
    {
        var feature = Tree("Feature: F\nScenario: S\nGiven a");
        Assert.IsNull(feature.Background);
        Assert.AreEqual(0, feature.Description.Length);
        Assert.AreEqual(0, feature.Rules.Length);
        Assert.AreEqual(0, feature.Tags.Length);
        Assert.AreEqual(0, feature.Scenarios.Single().Description.Length);
    }

    [TestMethod]
    [DataRow("Feature: F\nRule: R\nFeature: G", 3)]
    [DataRow("Feature: F\nScenario: S\nGiven a\nRule: R\nBusiness Need: G", 5)]
    public void Analyze_AFeatureInsideARule_IsRejected(string text, int line)
    {
        var failure = Assert.ThrowsExactly<FormatException>(() => Tree(text));
        Assert.AreEqual($"t.feature({line},1): A document can contain only one feature.", failure.Message);
    }

    [TestMethod]
    [DataRow("Feature: F\nRule: R\nScenario: S\nGiven a\n@dangling", 5)]
    [DataRow("Feature: F\nRule: R\nScenario: S\nGiven a\nRule: Q\n@dangling", 6)]
    public void Analyze_TagsAtTheEndOfARule_AreIncomplete(string text, int line)
    {
        var failure = Assert.ThrowsExactly<FormatException>(() => Tree(text));
        Assert.AreEqual($"t.feature({line},1): Incomplete feature document.", failure.Message);
    }

    [TestMethod]
    [DataRow("Feature: F\nRule: R\nGiven a", 3, "A scenario or background is required.")]
    [DataRow("Feature: F\nRule: R\n| a |", 3, "Unexpected table.")]
    [DataRow("Feature: F\nRule: R\nWhen", 3, "Unexpected content.")]
    [DataRow("Feature: F\nRule: R\nSome text\nGiven: no", 4, "Unexpected content.")]
    [DataRow("Feature: F\nScenario: S\nGiven a\n@t\nWhen b", 5, "A declaration must follow tags.")]
    [DataRow("Feature: F\nRule: R\nExamples:", 3, "Examples require a scenario outline.")]
    public void Analyze_ContentOutsideAnyDeclaration_NamesTheLineAndTheCause(string text, int line, string cause)
    {
        var failure = Assert.ThrowsExactly<FormatException>(() => Tree(text));
        Assert.AreEqual($"t.feature({line},1): {cause}", failure.Message);
    }

    [TestMethod]
    public void Analyze_ADescriptionAfterARow_IsNotADescription()
    {
        var failure = Assert.ThrowsExactly<FormatException>(() =>
            Tree("Feature: F\nScenario Outline: S\nGiven <a>\nExamples:\n| a |\n| 1 |\ntrailing text"));
        Assert.AreEqual("t.feature(7,1): Unexpected content.", failure.Message);
    }

    [TestMethod]
    public void Analyze_ABackgroundAfterARuleStarts_BelongsToThatRuleOnly()
    {
        var feature = Tree("Feature: F\nRule: A\nScenario: S1\nGiven a\nRule: B\nBackground:\nGiven b\nScenario: S2\nGiven c");
        Assert.IsNull(feature.Background);
        Assert.IsNull(feature.Rules[0].Background);
        Assert.AreEqual("b", feature.Rules[1].Background!.Steps.Single().Text);
    }

    [TestMethod]
    public void Analyze_AFeatureWithOnlyEmptyRules_IsIncomplete()
    {
        var failure = Assert.ThrowsExactly<FormatException>(() => Tree("Feature: F\nRule: A\nRule: B"));
        Assert.AreEqual("t.feature(3,1): Incomplete feature document.", failure.Message);
    }

    [TestMethod]
    public void Parse_TokensBuiltByHand_ProduceATreeWithoutTheLexer()
    {
        var at = new Location("hand.feature", 1, 1);
        ImmutableArray<Token> tokens =
        [
            Make(TokenKind.Feature, "Feature", "Manual"),
            Make(TokenKind.Scenario, "Scenario", "One"),
            Make(TokenKind.Step, "Given", "a thing"),
            Make(TokenKind.EndOfFile, "", "")
        ];
        var tree = new FeatureParser().Parse(tokens);
        Assert.AreEqual("Manual", tree.Name);
        Assert.AreEqual("a thing", tree.Scenarios.Single().Steps.Single().Text);

        Token Make(TokenKind kind, string keyword, string text) => new(kind, at, keyword, text, [], null);
    }

    [TestMethod]
    [DataRow("Feature: F\nScenario: S\nGiven a", false)]
    [DataRow("Feature: F\nScenario Outline: S\nGiven <a>\nExamples:\n| a |\n| 1 |", true)]
    public void IsOutline_FollowsTheKeyword(string text, bool expected) =>
        Assert.AreEqual(expected, Tree(text).Scenarios.Single().IsOutline);

    [TestMethod]
    [DataRow("Feature: F\nScenario: S", 2, "Scenario has no steps.")]
    [DataRow("Feature: F\nRule: R\nScenario: S", 3, "Scenario has no steps.")]
    [DataRow("Feature: F\nScenario Outline: S\nExamples:\n| a |\n| 1 |", 2, "Scenario has no steps.")]
    [DataRow("Feature: F\nScenario Outline: S\nGiven a", 2, "Outline has no examples.")]
    [DataRow("Feature: F\nScenario Outline: S\nGiven <a>\nExamples:", 4, "Examples require headers and data.")]
    [DataRow("Feature: F\nScenario Outline: S\nGiven <a>\nExamples:\n| a |\n| 1 |\nExamples:\n| a |", 7, "Examples require headers and data.")]
    [DataRow("Feature: F\nScenario Outline: S\nGiven <a>\nExamples:\n| a | a |\n| 1 | 2 |", 4, "Blank or duplicate example name.")]
    public void Validate_StructuralRules_AreCheckedAfterParsingAndBeforeAnyExpansion(string text, int line, string cause)
    {
        var failure = Assert.ThrowsExactly<FormatException>(() => FeatureReader.Parse(text, "t.feature"));
        Assert.AreEqual($"t.feature({line},1): {cause}", failure.Message);
    }

    [TestMethod]
    public void Validate_AValidTree_ReturnsNormally()
    {
        new SyntaxValidator().Validate(Tree());
        new SyntaxValidator().Validate(Tree("Feature: F\nRule: R\nScenario: S\nGiven a"));
    }
}
