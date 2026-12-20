using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace TalosStep.Mutation;

/// <summary>
/// An isolated sample, not part of the framework. It shows the full cycle on a tiny validator: a boundary mutant first survives because
/// no test checks the boundary, then a boundary test is added and the same mutant is killed and confirmed. It uses the real campaign
/// logic, so what it prints is what the framework campaign would decide.
/// </summary>
internal static class BoundaryExample
{
    private const string Code = "public static class Rule { public static bool Accept(int attemptNumber) => attemptNumber > 0; }";

    private sealed record Check(string Name, int Input, bool Expected);

    public static int Run(string folder)
    {
        var withoutBoundary = new[] { new Check("AcceptsOne", 1, true), new Check("RejectsNegative", -3, false) };
        var withBoundary = withoutBoundary.Append(new Check("RejectsZero", 0, false)).ToArray();
        var before = Campaign(withoutBoundary);
        var after = Campaign(withBoundary);
        var survived = before.Boundary.Outcome == Outcomes.Survived;
        var killed = after.Boundary.Outcome == Outcomes.Killed && after.Boundary.KillingTest == "RejectsZero";
        Console.WriteLine($"Without a boundary test: {before.Boundary.Alteration} -> {before.Boundary.Outcome}");
        Console.WriteLine($"With the boundary test:  {after.Boundary.Alteration} -> {after.Boundary.Outcome} by {after.Boundary.KillingTest}");
        Console.WriteLine($"Campaign passes without the test: {before.Passed}. With the test: {after.Passed}.");
        File.WriteAllText(Path.Combine(folder, "boundary-demo.json"), JsonSerializer.Serialize(new
        {
            scope = "Synthetic example only",
            survivesWithoutBoundaryTest = survived,
            killedWithBoundaryTest = killed,
            killingTest = after.Boundary.KillingTest,
            campaignPassesWithoutTheTest = before.Passed,
            campaignPassesWithTheTest = after.Passed
        }, Report.Json));
        return survived && killed && !before.Passed ? 0 : 1;
    }

    private sealed record Outcome(MutantResult Boundary, bool Passed);

    private static Outcome Campaign(Check[] checks)
    {
        var changes = Discover();
        var (_, results) = new CampaignRunner(new SampleRunner(checks), new AllLines(), TimeProvider.System)
            .RunAsync(changes, changes.Length, CancellationToken.None).GetAwaiter().GetResult();
        var boundary = results.Single(r => r.Alteration == "> -> >=");
        return new(boundary, CampaignGate.Evaluate(changes.Length, results.Select(r => r.Outcome).ToArray()).Passed);
    }

    private sealed class AllLines : IBaselineCoverage { public bool Covers(Change change) => true; }

    private static Change[] Discover()
    {
        string root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "talos-sample"));
        var tree = CSharpSyntaxTree.ParseText(Code, path: Path.Combine(root, "src", "Sample", "Rule.cs"));
        var compilation = CSharpCompilation.Create("Sample", [tree], References(), new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        return Discovery.Enumerate(root, new Unit("Sample", Path.Combine(root, "src", "Sample"), compilation)).ToArray();
    }

    private static IEnumerable<MetadataReference> References() =>
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(p => (MetadataReference)MetadataReference.CreateFromFile(p));

    /// <summary>Compiles the validator for each mutant and runs the checks against the compiled code.</summary>
    private sealed class SampleRunner(Check[] checks) : ITrialRunner
    {
        public Task<SuiteRun> RunAsync(Change? change, string key, CancellationToken token)
        {
            string code = change == null ? Code : change.Apply(Code);
            var accept = Load(code);
            var failures = checks.Where(c => accept(c.Input) != c.Expected).Select(c => c.Name).ToArray();
            return Task.FromResult(new SuiteRun(failures.Length == 0 ? TrialStatus.Passed : TrialStatus.Failed,
                checks.Select(c => c.Name).Order().ToArray(), failures, new Dictionary<string, string> { ["Sample"] = Discovery.Hash(code) }));
        }

        private static Func<int, bool> Load(string code)
        {
            var compilation = CSharpCompilation.Create("Rule" + Guid.NewGuid().ToString("N"), [CSharpSyntaxTree.ParseText(code)], References(),
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            using var stream = new MemoryStream();
            if (!compilation.Emit(stream).Success) throw new InvalidOperationException("The sample mutant did not compile.");
            stream.Position = 0;
            var method = new AssemblyLoadContext(null, true).LoadFromStream(stream).GetType("Rule")!
                .GetMethod("Accept", BindingFlags.Public | BindingFlags.Static)!;
            return input => (bool)method.Invoke(null, [input])!;
        }
    }
}
