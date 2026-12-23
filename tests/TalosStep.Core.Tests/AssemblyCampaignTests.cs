using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Mutation;

namespace TalosStep.Tests;

/// <summary>The parts of the fast campaign that need no process. The campaign itself runs with the tests of the extension.</summary>
[TestClass]
public sealed class AssemblyCampaignTests
{
    [TestMethod]
    public void Options_AreReadWithTheirDefaults()
    {
        var options = AssemblyOptions.Parse(["--root", "/r", "--modules", "A,B", "--tests", "/r/t.dll"]);
        CollectionAssert.AreEqual(new[] { "A", "B" }, options.Modules);
        Assert.AreEqual((2, 0, 0), (options.Workers, options.Minutes, options.Except.Length));
        options = AssemblyOptions.Parse(["--root", "/r", "--modules", "A", "--tests", "t.dll", "--workers", "4", "--minutes", "9", "--except", "Slow"]);
        Assert.AreEqual((4, 9, "Slow"), (options.Workers, options.Minutes, options.Except.Single()));
    }

    [TestMethod]
    [DataRow("--root")]
    [DataRow("--root /r")]
    [DataRow("--root /r --root /s")]
    [DataRow("--other 1")]
    [DataRow("--root /r --modules A --tests t --workers 0")]
    [DataRow("--root /r --modules A --tests t --minutes x")]
    public void Options_ThatAreWrong_Throw(string text) => Assert.ThrowsExactly<ArgumentException>(() => AssemblyOptions.Parse(text.Split(' ')));

    [TestMethod]
    public void Survivors_AreTriedAgain()
    {
        string summary = """{"results":[{"mutantId":"1","outcome":"Survived"},{"mutantId":"2","outcome":"Timeout"},{"mutantId":"3","outcome":"NoCoverage"},{"mutantId":"4","outcome":"InfrastructureError"}]}""";
        CollectionAssert.AreEquivalent(new[] { "1", "3", "4" }, AssemblyCampaign.Undecided(summary).ToArray());
        Assert.IsTrue(Path.IsPathFullyQualified(AssemblyOptions.Parse(["--root", "/r", "--modules", "A", "--tests", "t.dll", "--again", "s.json"]).Again!));
        Assert.AreEqual(new Shard(2, 8), AssemblyOptions.Parse(["--root", "/r", "--modules", "A", "--tests", "t.dll", "--shard", "2/8"]).Shard);
    }

    [TestMethod]
    public void Results_KeepTheClassAndTheReason()
    {
        var tests = Workspace.Read(XDocument.Parse("""
            <TestRun><Results>
              <UnitTestResult testId="1" testName="Reads (1,2)" outcome="Failed" duration="00:00:01.5"><Output><ErrorInfo><Message>Assert failed</Message></ErrorInfo></Output></UnitTestResult>
              <UnitTestResult testId="2" testName="Ends" outcome="Failed"><Output><ErrorInfo><Message>Null</Message></ErrorInfo></Output></UnitTestResult>
            </Results><TestDefinitions>
              <UnitTest id="1"><TestMethod className="N.First, Assembly" /></UnitTest><UnitTest id="2"><TestMethod className="N.Second" /></UnitTest>
            </TestDefinitions></TestRun>
            """));

        Assert.AreEqual(new TestOutcome("N.First", "Reads (1,2)", "Failed", true, 1.5), tests[0]);
        Assert.AreEqual(new TestOutcome("N.Second", "Ends", "Failed", false, 0), tests[1]);
        Assert.AreEqual("FullyQualifiedName~N.First.Reads", Workspace.One(tests[0]));
        Assert.AreEqual("ClassName=A|ClassName=B", Workspace.Of(["A", "B"]));
        Assert.AreEqual("FullyQualifiedName!~A&FullyQualifiedName!~B", Workspace.Without(["A", "B"]));
    }
}
