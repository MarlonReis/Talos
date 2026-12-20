namespace TalosStep.Mutation;

/// <summary>Runs the test suite once, on the original sources or with one change applied. Real runs use processes. Tests use a fake.</summary>
internal interface ITrialRunner
{
    /// <param name="change">The change to apply in a private copy, or null to run the untouched original.</param>
    /// <param name="key">A unique name for the evidence folder of this run.</param>
    Task<SuiteRun> RunAsync(Change? change, string key, CancellationToken token);
}

/// <summary>Tells the campaign which source lines the original suite really executed.</summary>
internal interface IBaselineCoverage
{
    bool Covers(Change change);
}

internal sealed record MutantResult(string MutantId, string SourceFile, int Line, string OperatorName, string Outcome, string? KillingTest,
    long DurationMs, string Alteration, string OriginalSha256, string? MutantSha256, bool BaselineLineHit, string EvidenceDirectory);

/// <summary>
/// Runs every change, classifies it and confirms each failure. It owns no process, file or clock of its own, so every rule
/// can be tested with a fake runner. Nothing here removes or skips a mutant. Each generated change gets exactly one result.
/// </summary>
internal sealed class CampaignRunner(ITrialRunner runner, IBaselineCoverage coverage, TimeProvider clock)
{
    /// <param name="onResult">Called after every mutant, so a long campaign can save its progress and survive an interruption.</param>
    /// <param name="done">Results from an earlier, interrupted run of the same inventory. Those mutants are not run again.</param>
    public async Task<(Baseline Baseline, List<MutantResult> Results)> RunAsync(IReadOnlyList<Change> changes, int limit, CancellationToken token,
        Action<IReadOnlyList<MutantResult>>? onResult = null, IReadOnlyList<MutantResult>? done = null)
    {
        if (changes.Count == 0) throw new InvalidDataException("The mutation inventory is empty.");
        if (limit < 1) throw new ArgumentOutOfRangeException(nameof(limit));
        var first = await runner.RunAsync(null, "baseline", token).ConfigureAwait(false);
        if (first.Status != TrialStatus.Passed) throw new InvalidOperationException("The original suite is not clean.");
        var baseline = new Baseline(first.Tests, first.Digests);
        foreach (var module in changes.Select(c => c.Module).Distinct())
            if (!baseline.Digests.ContainsKey(module)) throw new InvalidOperationException("Baseline module missing.");
        var results = new List<MutantResult>(done ?? []);
        // A resumed result is trusted only when it names a mutant of this exact inventory. Anything else would hide a gap.
        var known = changes.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        if (results.Any(r => !known.Contains(r.MutantId)) || results.Select(r => r.MutantId).Distinct(StringComparer.Ordinal).Count() != results.Count)
            throw new InvalidDataException("The saved results do not belong to this inventory.");
        var finished = results.Select(r => r.MutantId).ToHashSet(StringComparer.Ordinal);
        foreach (var change in changes.Take(limit).Where(c => !finished.Contains(c.Id)))
        {
            token.ThrowIfCancellationRequested();
            long start = clock.GetTimestamp();
            var run = await runner.RunAsync(change, change.Id, token).ConfigureAwait(false);
            bool hit = coverage.Covers(change);
            string outcome = OutcomeClassifier.First(run, baseline, hit, change.Module);
            string? killer = null;
            if (outcome == TrialStatus.Failed)
            {
                var again = await runner.RunAsync(change, change.Id + "-confirm", token).ConfigureAwait(false);
                var control = await runner.RunAsync(null, change.Id + "-control", token).ConfigureAwait(false);
                (outcome, killer) = OutcomeClassifier.Confirm(run, again, control, baseline);
            }
            results.Add(new(change.Id, change.File, change.Line, change.Operator, outcome, killer,
                (long)clock.GetElapsedTime(start).TotalMilliseconds, change.Alteration, baseline.Digests[change.Module],
                run.Digests.GetValueOrDefault(change.Module), hit, "trials/" + change.Id));
            onResult?.Invoke(results);
        }
        return (baseline, results);
    }
}
