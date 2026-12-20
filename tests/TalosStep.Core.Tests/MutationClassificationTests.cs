using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Mutation;

namespace TalosStep.Tests;

[TestClass]
public sealed class MutationClassificationTests
{
    private static readonly string[] Tests = ["A", "B", "C"];
    private const string Module = "TalosStep.Core";

    private static Dictionary<string, string> Build(string digest) => new() { [Module] = digest };
    private static string Hash(char c) => new(c, 64);

    private static Baseline Original => new(Tests, Build(Hash('a')));

    private static SuiteRun Run(string status, string[]? tests = null, string[]? failures = null, string? digest = null) =>
        new(status, tests ?? Tests, failures ?? [], Build(digest ?? Hash('b')));

    // ---- Trial status from the process result --------------------------------------------------------------

    [TestMethod]
    [DataRow(-1, true, true, true, true, 0, "Timeout")]
    [DataRow(3, true, true, true, true, 0, "Invalid")]
    [DataRow(0, false, false, true, true, 0, "InfrastructureError")]
    [DataRow(0, true, true, true, false, 0, "NoCoverage")]
    [DataRow(0, true, true, true, true, 0, "Passed")]
    [DataRow(2, true, false, true, true, 1, "Failed")]
    [DataRow(2, true, false, true, true, 0, "InfrastructureError")]
    [DataRow(1, true, true, true, true, 0, "InfrastructureError")]
    public void From_ForEachProcessResult_ReturnsTheExpectedStatus(int exit, bool executed, bool allPassed, bool changed, bool loaded, int assertions, string expected) =>
        Assert.AreEqual(expected, TrialStatus.From(exit, executed, allPassed, changed, loaded, assertions));

    [TestMethod]
    public void From_ForTheUnchangedOriginal_NeverReportsNoCoverage()
    {
        Assert.AreEqual("Passed", TrialStatus.From(0, true, true, changed: false, changedBinaryLoaded: false, 0));
        Assert.AreEqual("NoCoverage", TrialStatus.From(0, true, true, changed: true, changedBinaryLoaded: false, 0));
    }

    [TestMethod]
    public void From_ForATimeoutOrAnInvalidBuild_WinsOverAnyTestResult()
    {
        Assert.AreEqual("Timeout", TrialStatus.From(-1, true, false, true, true, 5), "A hang is never a kill, even if tests had already failed.");
        Assert.AreEqual("Invalid", TrialStatus.From(3, true, false, true, true, 5), "A build that does not compile is never a kill.");
    }

    [TestMethod]
    public void From_ForACrashWithoutAnAssertion_IsInfrastructureNotAKill() =>
        Assert.AreEqual("InfrastructureError", TrialStatus.From(2, true, false, true, true, assertionFailures: 0));

    [TestMethod]
    public void Outcomes_AreExactlyTheSevenStatesTheCampaignReports() =>
        CollectionAssert.AreEquivalent(new[] { "Killed", "Survived", "NoCoverage", "Timeout", "Invalid", "InfrastructureError", "EquivalentSuspected" }, Outcomes.All);

    [TestMethod]
    public void TrialStatus_OnlyAddsPassedAndFailedToTheOutcomeNames()
    {
        // A trial status that is not Passed or Failed must already be a valid mutant outcome, or the campaign would emit an unknown state.
        foreach (var status in new[] { TrialStatus.Timeout, TrialStatus.Invalid, TrialStatus.NoCoverage, TrialStatus.InfrastructureError })
            CollectionAssert.Contains(Outcomes.All, status);
        CollectionAssert.DoesNotContain(Outcomes.All, TrialStatus.Passed);
        CollectionAssert.DoesNotContain(Outcomes.All, TrialStatus.Failed);
    }

    // ---- First decision -----------------------------------------------------------------------------------------

    [TestMethod]
    public void First_WhenEveryTestPassesOnTheMutant_Survives() =>
        Assert.AreEqual(Outcomes.Survived, OutcomeClassifier.First(Run("Passed"), Original, true, Module));

    [TestMethod]
    public void First_WhenATestFails_AwaitsConfirmation() =>
        Assert.AreEqual("Failed", OutcomeClassifier.First(Run("Failed", failures: ["A"]), Original, true, Module));

    [TestMethod]
    [DataRow("Timeout")]
    [DataRow("Invalid")]
    [DataRow("InfrastructureError")]
    [DataRow("NoCoverage")]
    public void First_ForATrialThatDidNotFinishCleanly_KeepsItsOwnState(string status) =>
        Assert.AreEqual(status, OutcomeClassifier.First(Run(status), Original, true, Module));

    [TestMethod]
    public void First_WhenADifferentSetOfTestsRan_IsInfrastructureError()
    {
        Assert.AreEqual(Outcomes.InfrastructureError, OutcomeClassifier.First(Run("Passed", tests: ["A", "B"]), Original, true, Module));
        Assert.AreEqual(Outcomes.InfrastructureError, OutcomeClassifier.First(Run("Failed", tests: ["A", "B", "C", "D"]), Original, true, Module));
    }

    [TestMethod]
    public void First_WhenTheBaselineNeverRanTheLine_IsNoCoverage() =>
        Assert.AreEqual(Outcomes.NoCoverage, OutcomeClassifier.First(Run("Passed"), Original, lineCoveredByBaseline: false, Module));

    [TestMethod]
    public void First_WhenTheRebuiltModuleIsNotRecorded_IsNoCoverage() =>
        Assert.AreEqual(Outcomes.NoCoverage, OutcomeClassifier.First(new("Passed", Tests, [], new Dictionary<string, string>()), Original, true, Module));

    [TestMethod]
    public void First_WhenTheBinaryIsIdenticalToTheOriginal_IsEquivalentSuspected() =>
        Assert.AreEqual(Outcomes.EquivalentSuspected, OutcomeClassifier.First(Run("Failed", digest: Hash('a')), Original, true, Module));

    // ---- Confirmation -----------------------------------------------------------------------------------------

    [TestMethod]
    public void Confirm_WhenTheFailureRepeatsAndTheOriginalPassesAgain_Kills()
    {
        var first = Run("Failed", failures: ["B"]);
        var (outcome, killer) = OutcomeClassifier.Confirm(first, Run("Failed", failures: ["B"]), new SuiteRun("Passed", Tests, [], Build(Hash('a'))), Original);
        Assert.AreEqual(Outcomes.Killed, outcome);
        Assert.AreEqual("B", killer);
    }

    [TestMethod]
    public void Confirm_WhenTheSecondRunPasses_TheFailureWasIntermittentAndDoesNotKill()
    {
        var (outcome, killer) = OutcomeClassifier.Confirm(Run("Failed", failures: ["B"]), Run("Passed"), new SuiteRun("Passed", Tests, [], Build(Hash('a'))), Original);
        Assert.AreEqual(Outcomes.InfrastructureError, outcome);
        Assert.IsNull(killer);
    }

    [TestMethod]
    public void Confirm_WhenTheUntouchedOriginalFailsToo_TheChangeIsNotTheCause()
    {
        var (outcome, _) = OutcomeClassifier.Confirm(Run("Failed", failures: ["B"]), Run("Failed", failures: ["B"]),
            new SuiteRun("Failed", Tests, ["B"], Build(Hash('a'))), Original);
        Assert.AreEqual(Outcomes.InfrastructureError, outcome);
    }

    [TestMethod]
    public void Confirm_WhenTheTwoRunsFailDifferentTests_NoSingleTestKilledIt()
    {
        var (outcome, killer) = OutcomeClassifier.Confirm(Run("Failed", failures: ["A"]), Run("Failed", failures: ["B"]),
            new SuiteRun("Passed", Tests, [], Build(Hash('a'))), Original);
        Assert.AreEqual(Outcomes.InfrastructureError, outcome);
        Assert.IsNull(killer);
    }

    [TestMethod]
    public void Confirm_WhenTheFailingTestIsNotOneThatPassesOnTheOriginal_DoesNotKill()
    {
        var (outcome, _) = OutcomeClassifier.Confirm(Run("Failed", failures: ["Z"]), Run("Failed", failures: ["Z"]),
            new SuiteRun("Passed", Tests, [], Build(Hash('a'))), Original);
        Assert.AreEqual(Outcomes.InfrastructureError, outcome, "A test that did not exist in the baseline proves nothing.");
    }

    [TestMethod]
    public void Confirm_WhenAnyRunExecutedADifferentSetOfTests_DoesNotKill()
    {
        var control = new SuiteRun("Passed", Tests, [], Build(Hash('a')));
        Assert.AreEqual(Outcomes.InfrastructureError, OutcomeClassifier.Confirm(Run("Failed", failures: ["B"]),
            Run("Failed", tests: ["A", "B"], failures: ["B"]), control, Original).Outcome);
        Assert.AreEqual(Outcomes.InfrastructureError, OutcomeClassifier.Confirm(Run("Failed", failures: ["B"]), Run("Failed", failures: ["B"]),
            new SuiteRun("Passed", ["A"], [], Build(Hash('a'))), Original).Outcome);
        Assert.AreEqual(Outcomes.InfrastructureError, OutcomeClassifier.Confirm(Run("Failed", tests: ["A"], failures: ["A"]), Run("Failed", failures: ["B"]), control, Original).Outcome);
    }

    [TestMethod]
    public void Confirm_WhenTheMutantBuildDiffersBetweenRuns_DoesNotKill()
    {
        var control = new SuiteRun("Passed", Tests, [], Build(Hash('a')));
        var (outcome, _) = OutcomeClassifier.Confirm(Run("Failed", failures: ["B"], digest: Hash('b')), Run("Failed", failures: ["B"], digest: Hash('c')), control, Original);
        Assert.AreEqual(Outcomes.InfrastructureError, outcome, "Two different binaries are two different experiments.");
    }

    [TestMethod]
    public void Confirm_WhenTheControlBuildIsNotTheOriginal_DoesNotKill()
    {
        var (outcome, _) = OutcomeClassifier.Confirm(Run("Failed", failures: ["B"]), Run("Failed", failures: ["B"]),
            new SuiteRun("Passed", Tests, [], Build(Hash('d'))), Original);
        Assert.AreEqual(Outcomes.InfrastructureError, outcome, "The control must be the original binary.");
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("abc")]
    public void SameBuild_WithAnInvalidOrEmptyDigest_IsFalse(string digest)
    {
        var left = new Dictionary<string, string> { [Module] = digest };
        Assert.IsFalse(TrialEvidence.SameBuild(left, left));
        Assert.IsFalse(TrialEvidence.SameBuild(new Dictionary<string, string>(), new Dictionary<string, string>()));
        Assert.IsFalse(TrialEvidence.SameBuild(Build(Hash('a')), new Dictionary<string, string> { [Module] = Hash('a'), ["Other"] = Hash('a') }));
        Assert.IsTrue(TrialEvidence.SameBuild(Build(Hash('a')), Build(Hash('a'))));
    }

    // ---- The approval gate -----------------------------------------------------------------------------------

    [TestMethod]
    public void Evaluate_WhenEveryGeneratedMutantIsKilled_Passes()
    {
        var verdict = CampaignGate.Evaluate(3, [Outcomes.Killed, Outcomes.Killed, Outcomes.Killed]);
        Assert.IsTrue(verdict.Passed);
        Assert.AreEqual(0, verdict.Reasons.Length);
    }

    [TestMethod]
    public void Evaluate_WithAnEmptyInventory_Fails()
    {
        var verdict = CampaignGate.Evaluate(0, []);
        Assert.IsFalse(verdict.Passed);
        CollectionAssert.Contains(verdict.Reasons, "The mutation inventory is empty.");
    }

    [TestMethod]
    public void Evaluate_WhenOnlySomeMutantsRan_FailsAndSaysHowMany()
    {
        var verdict = CampaignGate.Evaluate(10, Enumerable.Repeat(Outcomes.Killed, 9).ToArray());
        Assert.IsFalse(verdict.Passed);
        CollectionAssert.Contains(verdict.Reasons, "Only 9 of 10 mutants were executed.");
    }

    [TestMethod]
    public void Evaluate_WithMoreResultsThanMutants_Fails() =>
        Assert.IsFalse(CampaignGate.Evaluate(1, [Outcomes.Killed, Outcomes.Killed]).Passed);

    [TestMethod]
    [DataRow("Survived")]
    [DataRow("NoCoverage")]
    [DataRow("Timeout")]
    [DataRow("Invalid")]
    [DataRow("InfrastructureError")]
    [DataRow("EquivalentSuspected")]
    public void Evaluate_WhenOneMutantIsInAnyOtherState_FailsAndNamesTheState(string state)
    {
        var verdict = CampaignGate.Evaluate(3, [Outcomes.Killed, Outcomes.Killed, state]);
        Assert.IsFalse(verdict.Passed);
        CollectionAssert.Contains(verdict.Reasons, $"1 mutant(s) ended as {state}.");
    }

    [TestMethod]
    public void Evaluate_WithAnUnknownState_Fails()
    {
        var verdict = CampaignGate.Evaluate(1, ["Skipped"]);
        Assert.IsFalse(verdict.Passed);
        CollectionAssert.Contains(verdict.Reasons, "Unknown outcome: Skipped.");
    }

    [TestMethod]
    public void Evaluate_ListsEveryBlockingStateOnce()
    {
        var verdict = CampaignGate.Evaluate(5, [Outcomes.Killed, Outcomes.Survived, Outcomes.Survived, Outcomes.Timeout, Outcomes.NoCoverage]);
        CollectionAssert.AreEqual(new[] { "1 mutant(s) ended as NoCoverage.", "2 mutant(s) ended as Survived.", "1 mutant(s) ended as Timeout." }, verdict.Reasons);
    }
}
