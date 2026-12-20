using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Gherkin;

namespace TalosStep.Tests;

[TestClass]
public sealed class GherkinTests
{
    [TestMethod]
    public void ExpandXmlWithTraceableArguments()
    {
        var cases=FeatureReader.Read(Path.Combine(AppContext.BaseDirectory,"Features","XmlValidation.feature"));
        Assert.AreEqual(5,cases.Length);
        Assert.AreEqual(1,cases.Count(x=>x.Tags.Contains("Smoke")));
        Assert.AreEqual(4,cases.Count(x=>x.Tags.Contains("Negative")));
        Assert.AreEqual(2,cases.Select(x=>x.Rule).Distinct().Count());
        Assert.AreEqual(5,cases.Count(x=>x.Steps[0].Text=="the XML validator is ready"));
        var invalid=cases.Single(x=>x.Id=="XML-004");
        Assert.AreEqual("<Demo id=\"1\">",invalid.Steps[1].Document?.Text);
        Assert.AreEqual("xml",invalid.Steps[1].Document?.ContentType);
        Assert.AreEqual(3,invalid.Steps[3].Table.Length);
        Assert.IsNotNull(invalid.Example);
        Assert.AreEqual("Then",invalid.Steps[^1].Phase);
        Assert.AreEqual("Given",cases[^1].Steps[2].Phase);
    }

    [TestMethod]
    public void AliasBackgroundEscapesAndMultipleExamples()
    {
        var cases=FeatureReader.Parse("""
            # language: en
            Ability: Order
            Background:
              Given a machine
            Rule: A new session
              Background:
                Given a fresh run
              Scenario Template: Row <id>
                When I send "<id>"
                Then I read
                  | a\|b | c\nd | e\\f |
                Scenarios:
                  | id |
                  | Δ |
                Examples:
                  | id |
                  | ß |
            """);
        Assert.AreEqual(2,cases.Length);
        Assert.AreEqual("Row Δ",cases[0].Title);
        Assert.AreEqual("a fresh run",cases[0].Steps[1].Text);
        Assert.AreEqual("a|b",cases[1].Steps[^1].Table[0][0]);
        Assert.AreEqual("c\nd",cases[1].Steps[^1].Table[0][1]);
        Assert.AreEqual(@"e\f",cases[1].Steps[^1].Table[0][2]);
    }

    [TestMethod]
    [DataRow("# language: fr\nFeature: X")]
    [DataRow("Feature: X\nScenario: Y\nGiven a\n| a | b |\n| x |")]
    [DataRow("Feature: X\nScenario: Y\nGiven a\n\"\"\"")]
    [DataRow("Feature: X\nScenario Outline: <missing>\nGiven a\nExamples:\n| test |\n| 1 |")]
    [DataRow("Feature: X\nScenario: X\nGiven: incorrect syntax")]
    public void RejectMalformedSource(string feature) =>
        Assert.ThrowsExactly<FormatException>(()=>FeatureReader.Parse(feature));

    [TestMethod]
    public async Task ResolveBeforeExecutingAnyCallback()
    {
        var item=FeatureReader.Parse("Business Need: X\nExample: Y\nGiven a number 42").Single();
        var list=new List<int>();
        var bindings=new Bindings<List<int>>();
        Assert.ThrowsExactly<FormatException>(()=>bindings.Resolve(item));
        bindings.Define(@"a number (\d+)",(m,_)=>int.Parse(m.Groups[1].Value,System.Globalization.CultureInfo.InvariantCulture),
            (context,value,_)=>{ context.Add(value); return Task.CompletedTask;});
        var execute=bindings.Resolve(item);
        Assert.AreEqual(0,list.Count);
        await execute(list,default);
        Assert.AreEqual(42,list.Single());
        bindings.Define("a number 42",(_,_)=>Assert.Fail("Ambiguous steps cannot run."));
        Assert.ThrowsExactly<FormatException>(()=>bindings.Resolve(item));
    }
    [TestMethod]
    public void PreserveLiteralXmlUnicodeAndExampleProvenance()
    {
        var rows=FeatureReader.Parse("""
            # language: en
            @System
            Feature: Files
              Here the file name and content use different character sets.
              @Business
              Rule: Read the file once
                @Outline
                Scenario Outline: Open <name>
                  Given the following file
                    ```xml
                    <Document>
                      <name>
                    </Document>
                    ```
                  When I use <name>
                  Then I see
                    | name   |
                    | <name> |
                  @Data
                  Examples:
                    | caseId | name |
                    | X-001  | 東京 |
            ""","unicode.feature");
        var row=rows.Single();
        Assert.AreEqual("X-001",row.Id);
        Assert.AreEqual("<Document>\n  東京\n</Document>",row.Steps[0].Document?.Text);
        Assert.AreEqual("東京",row.Steps[^1].Table[1][0]);
        Assert.AreEqual("Open 東京",row.Title);
        Assert.AreEqual("unicode.feature",row.Origin.File);
        Assert.IsTrue(row.Example!.Line>row.Origin.Line);
        Assert.AreEqual("System,Business,Outline,Data",string.Join(",",row.Tags));
    }

    [TestMethod]
    [DataRow("Feature: F\n@X-001\nScenario: A\nGiven a\n@X-001\nScenario: B\nGiven b")]
    [DataRow("Feature: F\nScenario: A\nGiven a\n```text\nopen")]
    [DataRow("Feature: F\nScenario: A\nGiven a\n| header |\n| two | cells |")]
    [DataRow("Feature: F\nScenario: A\nGiven")]
    [DataRow("Feature: F\nBackground:\nGiven a\nBackground:\nGiven b\nScenario: A\nWhen c")]
    public void InvalidFeaturesIncludeTheSourceLocation(string text)
    {
        var failure=Assert.ThrowsExactly<FormatException>(()=>FeatureReader.Parse(text,"bad.feature"));
        Assert.IsTrue(failure.Message.StartsWith("bad.feature(",StringComparison.Ordinal));
    }
}
