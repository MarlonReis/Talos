using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace TalosStep.Mutation;

/// <summary>The arguments of an assembly campaign. <paramref name="Tests"/> is the built test application, <paramref name="Except"/> names test classes that measure time, and <paramref name="Again"/> is the summary of a campaign whose survivors are tried again. <paramref name="Shard"/> is the part of a campaign that runs on several machines.</summary>
internal sealed record AssemblyOptions(string Root, string[] Modules, string Tests, string[] Except, int Workers, int Minutes, string? Again = null, Shard? Shard = null)
{
    public static AssemblyOptions Parse(string[] args)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        if (args.Length % 2 != 0) throw new ArgumentException("Every option needs a value.");
        for (int i = 0; i < args.Length; i += 2)
        {
            if (args[i] is not ("--root" or "--modules" or "--tests" or "--except" or "--workers" or "--minutes" or "--again" or "--shard") || !values.TryAdd(args[i], args[i + 1]))
                throw new ArgumentException("Unexpected argument: " + args[i]);
        }

        return new(Path.GetFullPath(Needed("--root")), Needed("--modules").Split(','), Path.GetFullPath(Needed("--tests")),
            values.TryGetValue("--except", out string? except) ? except.Split(',') : [], Number("--workers", 2), Number("--minutes", 0), values.TryGetValue("--again", out string? again) ? Path.GetFullPath(again) : null,
            values.TryGetValue("--shard", out string? shard) ? Mutation.Shard.Parse(shard) : null);

        string Needed(string name) => values.TryGetValue(name, out string? value) ? value : throw new ArgumentException("Missing value for " + name);
        int Number(string name, int other) => !values.TryGetValue(name, out string? text) ? other
            : int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number > 0 ? number : throw new ArgumentException("Invalid value for " + name);
    }
}

/// <summary>One test of a results file.</summary>
internal sealed record TestOutcome(string Class, string Name, string Outcome, bool IsAssertion, double Seconds);

/// <summary>
/// The campaign of a folder with its own test application, such as <c>ide/</c>. Each change is compiled in memory and only its assembly is replaced in a
/// private copy of the built tests, so a mutant takes seconds. Three rules differ from the official campaign and are part of the report:
/// only the test classes that ran the changed line are run, a run ends at its first failure, and any repeated test failure kills, also one without an assertion.
/// The failing test must fail again on the change and pass on the original.
/// </summary>
internal sealed class AssemblyCampaign(AssemblyOptions options, string report)
{
    public static readonly string[] Rules =
    [
        "Only the test classes that executed the changed line in the baseline run. The other ones cannot see the change.",
        "A run ends at its first failure.",
        "A mutant is killed when one test fails on it twice and passes alone on the original, checked once for each test. The failure can be an exception.",
        "A change that does not compile is Invalid. A change that gives the same assembly is EquivalentSuspected."
    ];

    private readonly Dictionary<string, double> _seconds = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, bool> _controls = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<(string File, int Line)>> _lines = new(StringComparer.Ordinal);

    public async Task<int> RunAsync()
    {
        Unit[] modules = [.. Discovery.Load(options.Root, options.Modules)];
        if (modules.Length != options.Modules.Length) throw new InvalidDataException("A module of the campaign was not found.");
        Change[] catalog = [.. modules.SelectMany(module => Discovery.Enumerate(options.Root, module)).DistinctBy(change => change.Id).OrderBy(change => change.Id, StringComparer.Ordinal)];
        if (options.Again != null)
        {
            var wanted = Undecided(File.ReadAllText(options.Again));
            catalog = [.. catalog.Where(change => wanted.Contains(change.Id))];
            Console.WriteLine($"Trying {catalog.Length} of {wanted.Count} mutants again. The source of the other ones changed.");
        }

        if (options.Shard != null) catalog = options.Shard.Select(catalog);
        if (catalog.Length == 0) throw new InvalidDataException("The mutation inventory is empty.");
        Report.Write(report, "mutants.json", Report.Inventory(catalog));
        string progress = Path.Combine(report, "progress.json");
        string inventory = Discovery.Hash(string.Join(",", catalog.Select(change => change.Id)));
        List<MutantResult> results = File.Exists(progress) ? [.. Progress.Load(progress, inventory)] : [];

        Workspace[] spaces = [.. Enumerable.Range(0, options.Workers).Select(number => new Workspace(options.Tests, Path.Combine(report, "work", number.ToString(CultureInfo.InvariantCulture))))];
        await BaselineAsync(spaces).ConfigureAwait(false);
        var originals = modules.ToDictionary(module => module.Name, module => Emit(module.Model) ?? throw new InvalidDataException("The original does not compile: " + module.Name));
        HashSet<string> done = [.. results.Select(result => result.MutantId)];
        var queue = new ConcurrentQueue<Change>(catalog.Where(change => !done.Contains(change.Id)));
        var clock = Stopwatch.StartNew();
        await Task.WhenAll(spaces.Select(space => Task.Run(async () =>
        {
            while ((options.Minutes == 0 || clock.Elapsed.TotalMinutes < options.Minutes) && queue.TryDequeue(out Change? change))
            {
                var module = modules.Single(item => item.Name == change.Module);
                var result = await TryAsync(space, module, change, originals[module.Name]).ConfigureAwait(false);
                lock (results)
                {
                    results.Add(result);
                    Progress.Save(progress, inventory, results);
                    if (results.Count % 50 == 0) Console.WriteLine($"{results.Count} of {catalog.Length}: {Count(results)}");
                }
            }
        }))).ConfigureAwait(false);
        foreach (var space in spaces) space.Dispose();
        bool partial = results.Count < catalog.Length;
        var perModule = catalog.GroupBy(change => change.Module).ToDictionary(group => group.Key, group =>
        {
            var part = results.Where(result => result.SourceFile.Split('/')[1] == group.Key).ToArray();
            return new { generated = group.Count(), executed = part.Length, outcomes = Outcomes.All.ToDictionary(name => name, name => part.Count(result => result.Outcome == name)) };
        });
        Report.Write(report, "mutation-summary.json", new
        {
            catalogVersion = CatalogRules.Version, generated = catalog.Length, executed = results.Count, partial, rules = CatalogRules.Rules.Concat(Rules), except = options.Except, modules = perModule,
            results = results.Where(result => result.Outcome != Outcomes.Killed).OrderBy(result => result.SourceFile, StringComparer.Ordinal).ThenBy(result => result.Line)
        });
        Console.WriteLine($"Mutants: generated {catalog.Length}, executed {results.Count}, {Count(results)}.");
        return !partial && results.All(result => result.Outcome is Outcomes.Killed or Outcomes.Invalid or Outcomes.EquivalentSuspected) ? 0 : 1;
    }

    /// <summary>The mutants of a summary that no test decided: the survivors, the ones without a test and the ones with an infrastructure error.</summary>
    internal static HashSet<string> Undecided(string summary)
    {
        using var document = System.Text.Json.JsonDocument.Parse(summary);
        return [.. document.RootElement.GetProperty("results").EnumerateArray()
            .Where(result => result.GetProperty("outcome").GetString() is Outcomes.Survived or Outcomes.NoCoverage or Outcomes.InfrastructureError)
            .Select(result => result.GetProperty("mutantId").GetString()!)];
    }

    private static string Count(IEnumerable<MutantResult> results) => string.Join(", ", results.GroupBy(result => result.Outcome).OrderBy(group => group.Key).Select(group => $"{group.Key} {group.Count()}"));

    /// <summary>Runs the original once for the times and once for each class for the lines it executes.</summary>
    private async Task BaselineAsync(Workspace[] spaces)
    {
        var (all, _) = await spaces[0].RunAsync(Workspace.Without(options.Except), TimeSpan.FromMinutes(10), stop: false).ConfigureAwait(false);
        if (all.Length == 0 || all.Any(test => test.Outcome == "Failed"))
            throw new InvalidOperationException("The original suite is not clean: " + string.Join(", ", all.Where(test => test.Outcome == "Failed").Select(test => test.Name)));
        foreach (var group in all.GroupBy(test => test.Class)) _seconds[group.Key] = group.Sum(test => test.Seconds);
        var classes = new ConcurrentQueue<string>(_seconds.Keys);
        await Task.WhenAll(spaces.Select(space => Task.Run(async () =>
        {
            while (classes.TryDequeue(out string? name))
            {
                var lines = await space.CoverAsync(name, options.Root, options.Modules).ConfigureAwait(false);
                lock (_lines) _lines[name] = lines;
            }

            space.Restore();
        }))).ConfigureAwait(false);
        Console.WriteLine($"Baseline: {all.Length} tests in {_seconds.Count} classes, {_seconds.Values.Sum():0} s.");
    }

    private async Task<MutantResult> TryAsync(Workspace space, Unit module, Change change, byte[] original)
    {
        long start = Stopwatch.GetTimestamp();
        string[] classes = [.. _lines.Where(item => item.Value.Contains((change.File, change.Line))).Select(item => item.Key).OrderBy(name => _seconds[name])];
        var (outcome, killer) = await ClassifyAsync().ConfigureAwait(false);
        return new(change.Id, change.File, change.Line, change.Operator, outcome, killer, (long)Stopwatch.GetElapsedTime(start).TotalMilliseconds, change.Alteration, "", null, classes.Length > 0, "");

        async Task<(string, string?)> ClassifyAsync()
        {
            if (classes.Length == 0) return (Outcomes.NoCoverage, null);
            var tree = module.Model.SyntaxTrees.Single(item => Path.GetRelativePath(options.Root, item.FilePath).Replace('\\', '/') == change.File);
            byte[]? binary = Emit(module.Model.ReplaceSyntaxTree(tree, tree.WithChangedText(Microsoft.CodeAnalysis.Text.SourceText.From(change.Apply(tree.GetText().ToString()), tree.Encoding))));
            if (binary == null) return (Outcomes.Invalid, null);
            if (binary.AsSpan().SequenceEqual(original)) return (Outcomes.EquivalentSuspected, null);
            try
            {
                space.Replace(module.Name, binary);
                // The quick classes find most of the changes, so the slow ones wait.
                int quick = 0;
                for (double sum = 0; quick < classes.Length && (quick == 0 || sum + _seconds[classes[quick]] < 3); quick++) sum += _seconds[classes[quick]];
                foreach (string[] part in new[] { classes[..quick], classes[quick..] }.Where(part => part.Length > 0))
                {
                    var limit = TimeSpan.FromSeconds(12 + (4 * part.Sum(name => _seconds[name])));
                    var (tests, ended) = await space.RunAsync(Workspace.Of(part), limit, stop: true).ConfigureAwait(false);
                    if (tests.FirstOrDefault(test => test.Outcome == "Failed") is { } failure)
                    {
                        string one = Workspace.One(failure);
                        bool again = (await space.RunAsync(one, limit, stop: true).ConfigureAwait(false)).Tests.Any(test => test.Outcome == "Failed");
                        space.Restore();
                        if (!_controls.TryGetValue(one, out bool control))
                        {
                            control = (await space.RunAsync(one, limit, stop: true).ConfigureAwait(false)).Tests is { Length: > 0 } clean && clean.All(test => test.Outcome != "Failed");
                            _controls[one] = control;
                        }

                        return again && control ? (Outcomes.Killed, failure.Class + "." + failure.Name + (failure.IsAssertion ? "" : " (exception)")) : (Outcomes.InfrastructureError, failure.Name);
                    }

                    if (!ended) return (Outcomes.Timeout, null);
                    if (tests.Length == 0) return (Outcomes.InfrastructureError, null);
                }

                return (Outcomes.Survived, null);
            }
            finally { space.Restore(); }
        }
    }

    private static byte[]? Emit(Compilation model)
    {
        using var stream = new MemoryStream();
        return model.Emit(stream).Success ? stream.ToArray() : null;
    }
}

/// <summary>A private copy of the built test application of one worker.</summary>
internal sealed class Workspace : IDisposable
{
    private readonly string _source, _folder, _application;
    private readonly HashSet<string> _replaced = new(StringComparer.Ordinal);

    public Workspace(string tests, string folder)
    {
        (_source, _folder, _application) = (Path.GetDirectoryName(tests)!, folder, Path.GetFileName(tests));
        Copy();
        Directory.CreateDirectory(Path.Combine(_folder, "TestResults"));
    }

    public static string Of(IEnumerable<string> classes) => string.Join("|", classes.Select(name => "ClassName=" + name));
    public static string Without(IEnumerable<string> classes) => string.Join("&", classes.Select(name => "FullyQualifiedName!~" + name));
    public static string One(TestOutcome test) => $"FullyQualifiedName~{test.Class}.{new string([.. test.Name.TakeWhile(letter => letter is not ' ' and not '(')])}";

    public void Replace(string module, byte[] binary)
    {
        File.WriteAllBytes(Path.Combine(_folder, module + ".dll"), binary);
        _replaced.Add(module);
    }

    /// <summary>Puts the original assemblies back.</summary>
    public void Restore()
    {
        foreach (string module in _replaced) File.Copy(Path.Combine(_source, module + ".dll"), Path.Combine(_folder, module + ".dll"), true);
        _replaced.Clear();
    }

    public async Task<(TestOutcome[] Tests, bool Ended)> RunAsync(string filter, TimeSpan limit, bool stop)
    {
        string file = Path.Combine(_folder, "TestResults", "trial.trx");
        File.Delete(file);
        var (ended, _) = await StartAsync(limit, ["--report-trx", "--report-trx-filename", "trial.trx", .. stop ? ["--maximum-failed-tests", "1"] : Array.Empty<string>(), .. filter.Length == 0 ? Array.Empty<string>() : ["--filter", filter]]).ConfigureAwait(false);
        return (File.Exists(file) ? Read(XDocument.Load(file)) : [], ended);
    }

    /// <summary>The lines of the modules that one test class executes. The collector rewrites the assemblies, so the originals come back after the run.</summary>
    public async Task<HashSet<(string File, int Line)>> CoverAsync(string name, string root, string[] modules)
    {
        string file = Path.Combine(_folder, "TestResults", "trial.cobertura.xml");
        File.Delete(file);
        await StartAsync(TimeSpan.FromMinutes(5), ["--coverage", "--coverage-output-format", "cobertura", "--coverage-output", file, "--filter", "ClassName=" + name]).ConfigureAwait(false);
        if (!File.Exists(file)) throw new InvalidDataException("Missing baseline source coverage of " + name);
        foreach (string module in modules) _replaced.Add(module);
        return [.. XDocument.Load(file).Descendants("class").SelectMany(type => type.Elements("lines").Elements("line").Where(line => (int)line.Attribute("hits")! > 0)
            .Select(line => (Path.GetRelativePath(root, Path.GetFullPath((string)type.Attribute("filename")!, root)).Replace('\\', '/'), (int)line.Attribute("number")!)))];
    }

    public void Dispose() => Directory.Delete(_folder, true);

    public static TestOutcome[] Read(XDocument results)
    {
        var classes = results.Descendants().Where(node => node.Name.LocalName == "UnitTest")
            .ToDictionary(node => (string)node.Attribute("id")!, node => (string)node.Elements().Single(item => item.Name.LocalName == "TestMethod").Attribute("className")!);
        return [.. results.Descendants().Where(node => node.Name.LocalName == "UnitTestResult").Select(node => new TestOutcome(
            classes[(string)node.Attribute("testId")!].Split(',')[0], (string)node.Attribute("testName")!, (string)node.Attribute("outcome")!,
            node.Descendants().Any(item => item.Name.LocalName == "Message" && item.Value.Contains("Assert", StringComparison.Ordinal)),
            TimeSpan.TryParse((string?)node.Attribute("duration"), CultureInfo.InvariantCulture, out var time) ? time.TotalSeconds : 0))];
    }

    private async Task<(bool Ended, int Code)> StartAsync(TimeSpan limit, IEnumerable<string> arguments)
    {
        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = _folder, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add(Path.Combine(_folder, _application));
        foreach (string argument in arguments.Concat(["--results-directory", Path.Combine(_folder, "TestResults")])) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        process.OutputDataReceived += (_, _) => { };
        process.ErrorDataReceived += (_, _) => { };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        using var deadline = new CancellationTokenSource(limit);
        try { await process.WaitForExitAsync(deadline.Token).ConfigureAwait(false); }
        catch (OperationCanceledException)
        {
            process.Kill(true);
            await process.WaitForExitAsync().ConfigureAwait(false);
            return (false, -1);
        }

        return (true, process.ExitCode);
    }

    private void Copy()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
        foreach (string file in Directory.EnumerateFiles(_source, "*", SearchOption.AllDirectories).Where(file => !file.Split(Path.DirectorySeparatorChar).Contains("TestResults")))
        {
            string target = Path.Combine(_folder, Path.GetRelativePath(_source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }
}
