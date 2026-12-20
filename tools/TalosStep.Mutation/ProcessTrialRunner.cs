using System.Diagnostics;
using System.Xml.Linq;

namespace TalosStep.Mutation;

/// <summary>
/// Runs one trial in its own throwaway copy of the repository and in its own process. The original working tree is never written.
/// A trial ends at a time limit, so a hang can never look like a pass.
/// </summary>
internal sealed class ProcessTrialRunner(string root, string report, string runnerDll, MutationScope scope, TimeSpan limit) : ITrialRunner
{
    public async Task<SuiteRun> RunAsync(Change? change, string key, CancellationToken token)
    {
        // Line coverage needs the collector to recognise the sources, which a rewritten source path prevents. It is measured in its own run
        // of the untouched original, so the binaries compared for equivalence still all come from builds with the same path map.
        if (key == CoverageKey) return await RunCoverageAsync(key, token).ConfigureAwait(false);
        using var work = new Sandbox(root);
        string target = Directory.CreateDirectory(Path.Combine(report, "trials", key)).FullName;
        if (change != null)
        {
            string file = Path.Combine(work.PathName, change.File);
            File.WriteAllText(file, change.Apply(File.ReadAllText(file)));
        }
        // The path map is on here, so the collector would write a report without modules. Source coverage has its own run.
        int code = await StartAsync(work.PathName, target, baseline: false, token).ConfigureAwait(false);
        var cases = Directory.GetFiles(target, "*.trx", SearchOption.AllDirectories).SelectMany(file =>
            XDocument.Load(file).Descendants().Where(n => n.Name.LocalName == "UnitTestResult")).ToArray();
        var tests = cases.Select(e => e.Attribute("testName")!.Value).Order().ToArray();
        // Only an assertion failure can kill. A crash or an unrelated exception says nothing about the tests.
        var failed = cases.Where(e => (string?)e.Attribute("outcome") == "Failed")
            .Where(e => e.Descendants().Any(c => c.Name.LocalName == "Message" && c.Value.Contains("Assert", StringComparison.Ordinal)))
            .Select(e => e.Attribute("testName")!.Value).ToArray();
        bool executed = tests.Length > 0 && cases.All(e => (string?)e.Attribute("outcome") is "Passed" or "Failed");
        bool loaded = change == null || File.Exists(Path.Combine(target, "loaded-" + change.Module));
        string status = TrialStatus.From(code, executed, cases.All(e => (string?)e.Attribute("outcome") == "Passed"),
            change != null, loaded, failed.Length);
        return new(status, tests, failed, TrialEvidence.Digests(target));
    }

    /// <summary>
    /// The time allowed for the one instrumented run that collects decision outcomes. It runs every suite once, so it needs far more than the limit
    /// of a single mutant. When it was the same 12 minutes, a growing test suite killed it and no branch inventory was written.
    /// </summary>
    public static readonly TimeSpan ProbeLimit = TimeSpan.FromHours(1);

    /// <summary>The folder name of the separate run that only measures which lines the original suite executes.</summary>
    public const string CoverageKey = "baseline-coverage";

    private async Task<SuiteRun> RunCoverageAsync(string key, CancellationToken token)
    {
        using var work = new Sandbox(root);
        string target = Directory.CreateDirectory(Path.Combine(report, "trials", key)).FullName;
        int code = await StartAsync(work.PathName, target, baseline: true, token, probes: false, pathMap: false).ConfigureAwait(false);
        if (code != 0) return new(TrialStatus.InfrastructureError, [], [], new Dictionary<string, string>());
        return new(TrialStatus.Passed, [], [], new Dictionary<string, string>());
    }

    /// <summary>Runs the instrumented copy once to collect which decision outcomes the suite takes.</summary>
    public async Task<int> RunProbesAsync(string directory, string output)
    {
        using var cancel = new CancellationTokenSource();
        return await StartAsync(directory, output, baseline: false, cancel.Token, probes: true).ConfigureAwait(false);
    }

    private async Task<int> StartAsync(string directory, string output, bool baseline, CancellationToken token, bool probes = false, bool pathMap = true)
    {
        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = directory, UseShellExecute = false };
        foreach (string item in new[] { runnerDll, scope.Suite == "core" ? "trial-core" : "trial", output }) start.ArgumentList.Add(item);
        // Two separate switches. The first always blocks a nested campaign. The second is the repository path map, which the coverage run turns off.
        start.Environment[Reentrancy.Variable] = "1";
        start.Environment[Reentrancy.PathMapVariable] = pathMap ? "1" : "0";
        start.Environment["TALOSSTEP_BASELINE_COVERAGE"] = baseline ? "1" : "0";
        if (probes) start.Environment["TALOSSTEP_PROBES"] = output;
        using var process = Process.Start(start)!;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(limit);
        try
        {
            await process.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
            return process.ExitCode;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            process.Kill(true);
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            return -1;
        }
    }
}

/// <summary>A private copy of the repository without build output, results or version-control data.</summary>
internal sealed class Sandbox : IDisposable
{
    public string PathName { get; } = Directory.CreateTempSubdirectory("TalosStep-").FullName;

    public Sandbox(string root)
    {
        foreach (string file in Directory.EnumerateFiles(root, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
        {
            string rel = Path.GetRelativePath(root, file);
            if (rel.Split(Path.DirectorySeparatorChar).Any(x => x is "bin" or "obj" or "artifacts" or "TestResults" or ".git" or ".vs")) continue;
            string path = Path.Combine(PathName, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.Copy(file, path);
        }
    }

    public void Dispose() => Directory.Delete(PathName, true);
}

/// <summary>Source lines the original suite executed, read from the baseline run's coverage report.</summary>
internal sealed class EvidenceCoverage(TrialEvidence evidence) : IBaselineCoverage
{
    public bool Covers(Change change) => evidence.Covers(change);
}
