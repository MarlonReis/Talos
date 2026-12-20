namespace TalosStep.Mutation;

/// <summary>The seven states a mutant can end in. Only <see cref="Killed"/> counts toward the score.</summary>
internal static class Outcomes
{
    public const string Killed = "Killed";
    public const string Survived = "Survived";
    public const string NoCoverage = "NoCoverage";
    public const string Timeout = "Timeout";
    public const string Invalid = "Invalid";
    public const string InfrastructureError = "InfrastructureError";
    public const string EquivalentSuspected = "EquivalentSuspected";

    public static readonly string[] All = [Killed, Survived, NoCoverage, Timeout, Invalid, InfrastructureError, EquivalentSuspected];
}

/// <summary>What one run of the test suite produced. The classifier works only from these facts.</summary>
internal sealed record SuiteRun(string Status, string[] Tests, string[] Failures, IReadOnlyDictionary<string, string> Digests);

/// <summary>The facts about the original build that every mutant is compared with.</summary>
internal sealed record Baseline(string[] Tests, IReadOnlyDictionary<string, string> Digests);

/// <summary>How a trial's process ended before any test result is read.</summary>
internal static class TrialStatus
{
    // Trial-only states. "Passed" and "Failed" describe one run of the suite and are not mutant outcomes.
    public const string Passed = "Passed";
    public const string Failed = "Failed";
    // The rest are the same states a mutant can end in, so they share one definition and cannot drift apart.
    public const string Timeout = Outcomes.Timeout;
    public const string Invalid = Outcomes.Invalid;
    public const string NoCoverage = Outcomes.NoCoverage;
    public const string InfrastructureError = Outcomes.InfrastructureError;

    /// <summary>
    /// Maps the process result to a trial status. A timeout and a build that did not compile are never failures of the tests.
    /// A module that was not loaded means the changed binary was never exercised.
    /// </summary>
    /// <param name="exitCode">The runner's exit code. -1 is a timeout and 3 is a build that did not compile.</param>
    /// <param name="executed">At least one test ran and every result was either Passed or Failed (nothing skipped, missing or aborted).</param>
    /// <param name="allPassed">Every result passed.</param>
    /// <param name="changed">The trial applied a change. A baseline or control trial has none.</param>
    /// <param name="changedBinaryLoaded">The test process loaded the rebuilt module.</param>
    /// <param name="assertionFailures">How many failures carry an assertion message. A crash or an unrelated exception is not one.</param>
    public static string From(int exitCode, bool executed, bool allPassed, bool changed, bool changedBinaryLoaded, int assertionFailures) =>
        exitCode switch
        {
            -1 => Timeout,
            3 => Invalid,
            _ when !executed => InfrastructureError,
            _ when changed && !changedBinaryLoaded => NoCoverage,
            0 when allPassed => Passed,
            _ when assertionFailures > 0 => Failed,
            _ => InfrastructureError
        };
}

/// <summary>Turns trial facts into one outcome. Pure, so every rule can be tested without running a build.</summary>
internal static class OutcomeClassifier
{
    /// <summary>First decision, before a failure is confirmed.</summary>
    public static string First(SuiteRun run, Baseline baseline, bool lineCoveredByBaseline, string moduleName)
    {
        string outcome = run.Status == TrialStatus.Passed ? Outcomes.Survived : run.Status;
        if (run.Status is not (TrialStatus.Passed or TrialStatus.Failed)) return outcome;
        // The same tests must have run, or the comparison means nothing.
        if (!run.Tests.SequenceEqual(baseline.Tests)) return Outcomes.InfrastructureError;
        string? modified = run.Digests.GetValueOrDefault(moduleName);
        if (!lineCoveredByBaseline || modified == null) return Outcomes.NoCoverage;
        // An identical binary cannot behave differently, so the change did not alter the build.
        if (modified == baseline.Digests[moduleName]) return Outcomes.EquivalentSuspected;
        return outcome;
    }

    /// <summary>
    /// A failure kills only when it repeats, the untouched original passes again, all three runs executed the same tests,
    /// both pairs of builds are identical, and a test that passes on the original is the one that failed.
    /// </summary>
    public static (string Outcome, string? KillingTest) Confirm(SuiteRun first, SuiteRun again, SuiteRun control, Baseline baseline)
    {
        string? killer = first.Failures.Intersect(again.Failures).Intersect(baseline.Tests).FirstOrDefault();
        bool sameTests = new[] { first, again, control }.All(run => run.Tests.SequenceEqual(baseline.Tests));
        bool stable = TrialEvidence.SameBuild(first.Digests, again.Digests) && TrialEvidence.SameBuild(baseline.Digests, control.Digests);
        bool killed = again.Status == TrialStatus.Failed && control.Status == TrialStatus.Passed && sameTests && stable && killer != null;
        return killed ? (Outcomes.Killed, killer) : (Outcomes.InfrastructureError, null);
    }
}

/// <summary>Decides whether a campaign may be approved. Every mutant must be generated, executed and killed.</summary>
internal static class CampaignGate
{
    public sealed record Verdict(bool Passed, string[] Reasons);

    public static Verdict Evaluate(int generated, IReadOnlyCollection<string> outcomes)
    {
        var reasons = new List<string>();
        if (generated <= 0) reasons.Add("The mutation inventory is empty.");
        if (outcomes.Count < generated) reasons.Add($"Only {outcomes.Count} of {generated} mutants were executed.");
        if (outcomes.Count > generated) reasons.Add("More results than generated mutants.");
        foreach (var group in outcomes.Where(o => o != Outcomes.Killed).GroupBy(o => o).OrderBy(g => g.Key, StringComparer.Ordinal))
            reasons.Add($"{group.Count()} mutant(s) ended as {group.Key}.");
        foreach (var unknown in outcomes.Except(Outcomes.All))
            reasons.Add($"Unknown outcome: {unknown}.");
        return new(reasons.Count == 0, [.. reasons]);
    }
}
