using System.IO;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Core;
using TalosStep.Gherkin;
using TalosStep.Tests;
using TalosStep.MSTest;

namespace TalosStep.Integration;

/// <summary>
/// Checks how the feature files in <c>support</c> reach MSTest: one class per file, one method per expanded case and one runner per ID.
/// These tests never open an application. They run the XML steps against an in-memory session.
/// </summary>
[TestClass]
public sealed class FeatureSuiteTests
{
    private static string Support => Path.Combine(Fixture.Root, "support");

    private static ScenarioCase[] CasesOf(string file) => FeatureReader.Read(Path.Combine(Support, file)).ToArray();

    private static MethodInfo[] TestMethods(Type type) =>
        type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => m.GetCustomAttribute<TestMethodAttribute>() != null).ToArray();

    private static string[] Categories(MethodInfo method) =>
        method.GetCustomAttributes<TestCategoryAttribute>().SelectMany(a => a.TestCategories).ToArray();

    private static Type[] Suites() =>
        typeof(FeatureSuiteTests).Assembly.GetTypes().Where(t => t.IsSubclassOf(typeof(FeatureSuite))).OrderBy(t => t.Name, StringComparer.Ordinal).ToArray();

    [TestMethod]
    public void Discover_EachFeatureFile_HasItsOwnSuiteWithOneMethodPerExpandedCase()
    {
        var files = Directory.GetFiles(Support, "*.feature").Select(Path.GetFileNameWithoutExtension).Order(StringComparer.Ordinal).ToArray();
        CollectionAssert.AreEqual(files.Select(f => f + "FeatureTests").ToArray(), Suites().Select(t => t.Name).ToArray());
        foreach (var suite in Suites())
        {
            string file = suite.Name[..^"FeatureTests".Length] + ".feature";
            Assert.IsNotNull(suite.GetCustomAttribute<TestClassAttribute>());
            CollectionAssert.AreEquivalent(CasesOf(file).Select(c => c.Id).ToArray(),
                TestMethods(suite).Select(m => Categories(m).Intersect(CasesOf(file).Select(c => c.Id)).Single()).ToArray(), suite.Name);
        }
    }

    [TestMethod]
    public void Discover_EveryCaseIdentifier_BelongsToExactlyOneTestMethodSoNoFluentVariantRunsItAgain()
    {
        var methods = typeof(FeatureSuiteTests).Assembly.GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(m => m.GetCustomAttribute<TestMethodAttribute>(true) != null).ToArray();
        var ids = Directory.GetFiles(Support, "*.feature").SelectMany(f => CasesOf(Path.GetFileName(f))).Select(c => c.Id).ToArray();
        Assert.IsTrue(ids.Length >= 10);
        foreach (string id in ids)
        {
            var owners = methods.Where(m => Categories(m).Contains(id, StringComparer.OrdinalIgnoreCase)).ToArray();
            Assert.AreEqual(1, owners.Length, "Case " + id + " must run in exactly one test method.");
            Assert.IsTrue(owners[0].DeclaringType!.IsSubclassOf(typeof(FeatureSuite)), "Case " + id + " must run through its generated suite.");
        }
    }

    [TestMethod]
    public void Discover_TheXmlSuite_HasFiveIdsOneSmokeCaseAndFourNegativeCases()
    {
        var methods = TestMethods(typeof(XmlValidationFeatureTests));
        Assert.AreEqual(5, methods.Length);
        string[] ids = ["XML-001", "XML-002", "XML-003", "XML-004", "XML-005"];
        CollectionAssert.AreEqual(ids, methods.Select(m => Categories(m).Single(c => c.StartsWith("XML-", StringComparison.Ordinal))).ToArray());
        Assert.AreEqual(1, methods.Count(m => Categories(m).Contains("Smoke")));
        Assert.AreEqual(4, methods.Count(m => Categories(m).Contains("Negative")));
        Assert.AreEqual("Accept a valid XML document", methods[0].GetCustomAttribute<DescriptionAttribute>()!.Description);
        Assert.AreEqual("XML-003 - Reject an unexpected root", methods[2].GetCustomAttribute<DescriptionAttribute>()!.Description);
    }

    private sealed record Execution(RunResult Result, IReadOnlyList<Command> Commands, string Input);

    private static async Task<Execution> RunAsync(ScenarioCase item)
    {
        var session = InMemorySession.Immediate();
        var suite = Talos.Configure().WithSessions(new InMemorySessions(session)).Build();
        var plan = suite.BusinessCase(item.Id);
        var folder = Directory.CreateTempSubdirectory("Talos-xml-");
        try
        {
            string name=item.Id switch
            {
                "XML-001"=>"valid.xml",
                "XML-002"=>"empty-id.xml",
                "XML-003"=>"wrong-root.xml",
                "XML-004"=>"malformed.xml",
                "XML-005"=>"deleted.xml",
                _=>throw new InvalidOperationException("Unknown XML case.")
            };
            string file = Path.Combine(folder.FullName, name);
            await XmlStepDefinitions.Create().Resolve(item)(new XmlContext(item, plan, file), CancellationToken.None);
            string input = File.Exists(file) ? File.ReadAllText(file) : "";
            var result = await plan.TryRunAsync();
            return new(result, session.Seen.ToArray(), input);
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [TestMethod]
    public async Task Run_EveryXmlCase_BindsANegatedSentenceToAQueryThatProvesAbsence()
    {
        foreach (var item in CasesOf("XmlValidation.feature"))
        {
            var run = await RunAsync(item);
            Assert.AreEqual(Outcome.Passed, run.Result.Status, item.Id);
            Assert.AreEqual(1,run.Commands.Count(c=>c.Operation==Operation.Click && c.Selector=="#Validate"),item.Id);
            var negated = run.Commands.Where(c => c.Origin.Text.Contains(" do not ", StringComparison.Ordinal)).ToArray();
            Assert.AreEqual(item.Id == "XML-001" ? 0 : 1, negated.Length, item.Id);
            Assert.IsTrue(negated.All(c => c.Operation == Operation.Missing), item.Id);
            Assert.IsTrue(run.Commands.Where(c => c.Origin.Text.StartsWith("I see", StringComparison.Ordinal))
                .All(c => c.Operation == Operation.Display), item.Id);
        }
    }

    [TestMethod]
    public async Task Bind_XmlBusinessValues_MapsToExactPageStatusAndMessageNames()
    {
        var cases=CasesOf("XmlValidation.feature");
        var invalid=await RunAsync(cases.Single(c=>c.Id=="XML-002"));
        CollectionAssert.AreEqual(new[]{"Rejected","Invalid XML"},invalid.Commands
            .Where(c=>c.Operation==Operation.Display).Select(c=>c.Selector).ToArray());
        var missing=await RunAsync(cases.Single(c=>c.Id=="XML-005"));
        Assert.IsTrue(missing.Commands.Any(c=>c.Operation==Operation.Display && c.Selector=="File not found"));
        Assert.IsTrue(missing.Commands.Any(c=>c.Operation==Operation.Missing && c.Selector=="Invalid XML"));
        Assert.AreEqual(1,missing.Commands.Count(c=>c.Operation==Operation.Click && c.Selector=="#Validate"));
    }

    [TestMethod]
    public async Task Run_TheOutlineCases_ReportTheirOutlineLineExampleRowAndExpandedInputForThatAttemptOnly()
    {
        var cases = CasesOf("XmlValidation.feature");
        var third = cases.Single(c => c.Id == "XML-003");
        var fourth = cases.Single(c => c.Id == "XML-004");
        var first = await RunAsync(third);
        var second = await RunAsync(fourth);
        Assert.AreEqual("XML-003", first.Result.Attempt.CaseId);
        Assert.AreEqual("XML-004", second.Result.Attempt.CaseId);
        Assert.AreEqual("<Other id=\"1\" />", first.Input);
        Assert.AreEqual("<Demo id=\"1\">", second.Input);
        Assert.AreNotEqual(third.Example!.Line, fourth.Example!.Line);
        Assert.AreEqual(third.Origin.Line, fourth.Origin.Line);
        foreach (var (run, item) in new[] { (first, third), (second, fourth) })
        {
            Assert.IsTrue(run.Result.Steps.Count >= 5);
            Assert.IsTrue(run.Result.Steps.All(s => s.Origin.Source == "XmlValidation.feature"));
            Assert.IsTrue(run.Result.Steps.All(s => s.Origin.Row == item.Example!.Line));
            Assert.IsTrue(run.Result.Steps.All(s => s.Origin.TemplateLine == item.Origin.Line));
            Assert.IsTrue(run.Result.Steps.All(s => s.Origin.Line > 0));
        }
    }

    [TestMethod]
    public void Resolve_BeforeAnyWindowOpens_ANonexistentOrAmbiguousStepFailsWithFileAndLine()
    {
        var item = FeatureReader.Parse("Feature: F\nScenario: S\nGiven the XML validator is ready\nWhen I clic the button", "XmlValidation.feature").Single();
        var failure = Assert.ThrowsExactly<FormatException>(() => XmlStepDefinitions.Create().Resolve(item));
        Assert.AreEqual("XmlValidation.feature(4,1): Undefined step.", failure.Message);
        var twice = XmlStepDefinitions.Create().Define("I validate the file", (_, _) => { });
        var duplicate = FeatureReader.Parse("Feature: F\nScenario: S\nWhen I validate the file", "XmlValidation.feature").Single();
        Assert.AreEqual("XmlValidation.feature(3,1): Ambiguous step.", Assert.ThrowsExactly<FormatException>(() => twice.Resolve(duplicate)).Message);
    }
}
