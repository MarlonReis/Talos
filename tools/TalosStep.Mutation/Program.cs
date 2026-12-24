using System.Diagnostics;
using System.Globalization;
using TalosStep.Mutation;

const string usage = "dashboard <report-file> <mutation-summary.json> | inventory|probes|campaign|demo|self-check <output-directory> [limit] [--scope portable|full] [--previous <mutants.json>] [--justification <text-file>] [--resume] [--shard <part>/<parts>] [--join <folder>] | assemblies <output-directory> --root <folder> --modules <names> --tests <test dll> [--except <classes>] [--workers <n>] [--minutes <n>] [--again <mutation-summary.json>] [--shard <part>/<parts>]";
if (args.Length > 2 && args[0] == "assemblies")
{
    Reentrancy.Guard(Environment.GetEnvironmentVariable(Reentrancy.Variable));
    return await new AssemblyCampaign(AssemblyOptions.Parse(args[2..]), Directory.CreateDirectory(Path.GetFullPath(args[1])).FullName).RunAsync();
}
if (args.Length < 2 || args[0] is not ("campaign" or "probes" or "inventory" or "demo" or "self-check" or "dashboard"))
    throw new ArgumentException(usage);
var root = Environment.CurrentDirectory;
if (args[0] == "dashboard")
    return args.Length == 3 ? DashboardReport.Run(Path.GetFullPath(args[1]), args[2], root) : throw new ArgumentException(usage);
var report = Directory.CreateDirectory(Path.GetFullPath(args[1])).FullName;
if (args[0] == "demo") return BoundaryExample.Run(report);
if (args[0] is "probes" or "self-check")
{
    ProbeSelfCheck.Run(report);
    if (args[0] == "self-check") return 0;
}
var options = Options.Parse(args.Skip(2).ToArray());
var production = ProductionManifest.Modules(root);
var scope = MutationScope.Parse(options.Scope, production);
scope.Validate(production);
// A campaign refuses to start inside another campaign, and a desktop campaign needs a disposable desktop.
// Both are known from the arguments and the environment, so they are checked before any module is read or compiled.
if (args[0] == "campaign")
{
    Reentrancy.Guard(Environment.GetEnvironmentVariable(Reentrancy.Variable));
    scope.RequireIsolation(Environment.GetEnvironmentVariable("TALOSSTEP_ISOLATED_AGENT"));
}
var modules = Discovery.Load(root).Where(m => scope.Modules.Contains(m.Name)).ToArray();
var runnerDll = Path.Combine(root, "tools/TalosStep.Build/bin/Release/net10.0/TalosStep.Build.dll");
if (args[0] == "probes")
{
    using var work = new Sandbox(root);
    foreach (var module in modules) BranchProbe.Instrument(module, root, work.PathName, report);
    var probeRunner = new ProcessTrialRunner(root, report, runnerDll, scope, ProcessTrialRunner.ProbeLimit);
    return await probeRunner.RunProbesAsync(work.PathName, report) == 0 ? 0 : 1;
}

// The inventory comes first and does not depend on any test result. Rules are fixed before anything is measured.
// Only changes that still compile are generated. The compiler settings are the real build's, so nothing here is dropped for being hard to kill.
var discovered = modules.SelectMany(m => Discovery.Enumerate(root, m)).ToArray();
var catalog = modules.SelectMany(m => Discovery.Buildable(m, Discovery.Enumerate(root, m), root)).OrderBy(m => m.Id, StringComparer.Ordinal).ToArray();
var unbuildable = discovered.Select(c => c.Id).Except(catalog.Select(c => c.Id)).ToHashSet(StringComparer.Ordinal);
var notGenerated = discovered.Where(c => unbuildable.Contains(c.Id)).OrderBy(c => c.File, StringComparer.Ordinal).ThenBy(c => c.Line).ToArray();
if (notGenerated.Length > 0)
{
    Console.WriteLine($"Dropped {notGenerated.Length} change(s) that do not compile:");
    foreach (var dropped in notGenerated)
        Console.WriteLine($"  {dropped.File}:{dropped.Line} {dropped.Operator} {dropped.Alteration}");
}
// The list is part of the evidence, so a reader can check that nothing was removed for being hard to kill.
Report.Write(report, "not-generated.json", new
{
    catalogVersion = CatalogRules.Version,
    reason = "The change does not compile with the real build's compiler settings, or it adds errors the unchanged module does not have.",
    changes = notGenerated.Select(c => new { id = c.Id, file = c.File, line = c.Line, @operator = c.Operator, module = c.Module, alteration = c.Alteration })
});
if (catalog.Length == 0 || catalog.DistinctBy(c => c.Id).Count() != catalog.Length)
    throw new InvalidDataException("Empty or duplicate mutation inventory.");
Report.Write(report, "mutants.json", Report.Inventory(catalog));
var entries = catalog.Select(c => new CatalogEntry(c.Id, c.File, c.Line, c.Operator, c.Module)).ToArray();
CatalogComparison? comparison = null;
if (options.Previous != null)
{
    var (version, before) = CatalogHistory.Read(options.Previous);
    comparison = CatalogHistory.Compare(before, version, entries);
    CatalogHistory.RequireJustification(comparison, options.Justification);
    Console.WriteLine($"Catalog: {comparison.Previous} -> {comparison.Current}. Added {comparison.Added.Length}. Removed {comparison.Removed.Length}. Same rules: {comparison.SameRules}.");
}
if (args[0] == "inventory") return 0;

// A shard runs its part of the inventory and saves it. It gives no verdict. Joining the parts checks them against the whole inventory.
var selected = options.Shard == null ? catalog : options.Shard.Select(catalog);
if (selected.Length == 0) throw new InvalidDataException("This shard has no mutants. Use fewer shards.");
int limit = options.Limit ?? selected.Length;
if (limit < 1) throw new ArgumentOutOfRangeException(nameof(limit));
// A finished or abandoned folder is never reused by accident. A resumed campaign must say so and must match its saved inventory.
var progressFile = Path.Combine(report, "progress.json");
IReadOnlyList<MutantResult>? saved = null;
string inventoryId = Discovery.Hash(string.Join(",", catalog.Select(c => c.Id)));
if (options.Join != null)
{
    saved = Progress.LoadAll(options.Join, inventoryId);
    Console.WriteLine($"Joining {saved.Count} saved result(s).");
}
else if (options.Resume)
{
    saved = Progress.Load(progressFile, inventoryId);
    Console.WriteLine($"Resuming with {saved.Count} saved result(s).");
}
else if (Directory.Exists(Path.Combine(report, "trials"))) throw new InvalidOperationException("Use a fresh campaign directory.");

var runner = new ProcessTrialRunner(root, report, runnerDll, scope, TimeSpan.FromMinutes(12));
var suites = scope.Suite == "core" ? new[] { "Core" } : new[] { "Core", "Windows" };
if (options.Resume) foreach (var stale in new[] { "baseline", ProcessTrialRunner.CoverageKey }) if (Directory.Exists(Path.Combine(report, "trials", stale))) Directory.Delete(Path.Combine(report, "trials", stale), true);
var baselineRun = await runner.RunAsync(null, "baseline", CancellationToken.None);
if (baselineRun.Status != TrialStatus.Passed) throw new InvalidOperationException("The original suite is not clean.");
// Which lines the original suite ran comes from a run without the repository path map. See ProcessTrialRunner.CoverageKey.
var coverageRun = await runner.RunAsync(null, ProcessTrialRunner.CoverageKey, CancellationToken.None);
if (coverageRun.Status != TrialStatus.Passed) throw new InvalidOperationException("The baseline coverage run failed.");
var coverage = new EvidenceCoverage(TrialEvidence.Read(Path.Combine(report, "trials", ProcessTrialRunner.CoverageKey), suites));
// The baseline has already run. Reuse its result rather than running the original a second time.
var campaign = new CampaignRunner(new ReplayBaseline(baselineRun, runner), coverage, TimeProvider.System);
var (baseline, results) = await campaign.RunAsync(selected, limit, CancellationToken.None,
    soFar => Progress.Save(progressFile, inventoryId, soFar), saved);

if (options.Shard != null)
{
    Console.WriteLine($"Shard {options.Shard.Part} of {options.Shard.Parts}: {results.Count} of {selected.Length} mutants have a result. Join the shards to get the verdict.");
    return results.Count == selected.Length ? 0 : 1;
}

var context = new CampaignContext(Environment.GetEnvironmentVariable("BUILD_SOURCEVERSION") ?? "local",
    System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription, "Release", scope.Name, scope.Modules, scope.Suite,
    baseline.Tests.Length, baseline.Digests);
bool partial = results.Count < catalog.Length;
Report.Write(report, "mutation-summary.json", Report.Summary(catalog, results, context, comparison, partial));
var verdict = CampaignGate.Evaluate(catalog.Length, results.Select(r => r.Outcome).ToArray());
Console.WriteLine($"Mutants: generated {catalog.Length}, executed {results.Count}, killed {results.Count(r => r.Outcome == Outcomes.Killed)}.");
foreach (string reason in verdict.Reasons) Console.WriteLine(reason);
return verdict.Passed && !partial ? 0 : 1;

/// <summary>Reads the versioned manifest the coverage check also uses. Reading it again keeps the two tools independent.</summary>
internal static class ProductionManifest
{
    public static string[] Modules(string root)
    {
        var map = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllBytes(Path.Combine(root, "production.json")))!;
        var modules = map.Where(x => x.Value == "production").Select(x => x.Key).Order(StringComparer.Ordinal).ToArray();
        if (modules.Length == 0) throw new InvalidDataException("The manifest lists no production module.");
        return modules;
    }
}

/// <summary>Command line options after the report folder. A bare number is the limit.</summary>
internal sealed record Options(int? Limit, string? Scope, string? Previous, string? Justification, bool Resume = false,
    Shard? Shard = null, string? Join = null)
{
    public static Options Parse(string[] args)
    {
        int? limit = null;
        string? scope = null, previous = null, justification = null;
        bool resume = false;
        Shard? shard = null;
        string? join = null;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--scope": scope = Next(args, ref i); break;
                case "--previous": previous = Next(args, ref i); break;
                case "--justification": justification = File.ReadAllText(Next(args, ref i)); break;
                case "--resume": resume = true; break;
                case "--shard": shard = Shard.Parse(Next(args, ref i)); break;
                case "--join": join = Next(args, ref i); break;
                default:
                    if (!int.TryParse(args[i], NumberStyles.None, CultureInfo.InvariantCulture, out int value))
                        throw new ArgumentException("Unexpected argument: " + args[i]);
                    limit = value;
                    break;
            }
        }
        if (join != null && (shard != null || resume))
            throw new ArgumentException("--join reads finished shards. Do not combine it with --shard or --resume.");
        return new(limit, scope, previous, justification, resume, shard, join);
    }

    private static string Next(string[] args, ref int index) =>
        ++index < args.Length ? args[index] : throw new ArgumentException("Missing value for " + args[index - 1]);
}

/// <summary>Returns the baseline that was already measured, and forwards every other trial to the real runner.</summary>
internal sealed class ReplayBaseline(SuiteRun baseline, ITrialRunner inner) : ITrialRunner
{
    private bool _served;

    public Task<SuiteRun> RunAsync(Change? change, string key, CancellationToken token)
    {
        if (!_served && change == null && key == "baseline")
        {
            _served = true;
            return Task.FromResult(baseline);
        }
        return inner.RunAsync(change, key, token);
    }
}
