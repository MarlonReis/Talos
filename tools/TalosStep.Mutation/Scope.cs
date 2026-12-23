namespace TalosStep.Mutation;

/// <summary>
/// Which modules a campaign mutates and which test suites it needs. A portable campaign touches no window, no input device
/// and no external process, so it does not need a disposable desktop. A desktop campaign does.
/// </summary>
internal sealed record MutationScope(string Name, string[] Modules, string Suite, bool NeedsIsolatedDesktop)
{
    /// <summary>Modules that target plain .NET and are fully tested by the portable suite.</summary>
    public static readonly string[] PortableModules = ["TalosStep.Core", "TalosStep.Gherkin", "TalosStep.MSTest"];

    public static MutationScope Portable { get; } = new("portable", PortableModules, "core", NeedsIsolatedDesktop: false);

    public static MutationScope Full(IEnumerable<string> everyProductionModule) =>
        new("full", [.. everyProductionModule], "test", NeedsIsolatedDesktop: true);

    public static MutationScope Parse(string? name, IEnumerable<string> everyProductionModule) => name switch
    {
        null or "full" => Full(everyProductionModule),
        "portable" => Portable,
        _ => throw new ArgumentException("Unknown scope. Use portable or full.")
    };

    /// <summary>A portable scope is only valid when every module in it is one of the portable ones. This prevents a quiet widening.</summary>
    public void Validate(IEnumerable<string> production)
    {
        var known = production.ToHashSet(StringComparer.Ordinal);
        if (Modules.Length == 0) throw new InvalidDataException("The scope has no modules.");
        foreach (var module in Modules.Where(m => !known.Contains(m)))
            throw new InvalidDataException("The scope names a module that is not in production.json: " + module);
        if (!NeedsIsolatedDesktop && Modules.Except(PortableModules).Any())
            throw new InvalidDataException("A portable scope cannot include a module that needs the desktop.");
    }

    /// <summary>
    /// The isolation rule. A desktop campaign needs the explicit flag. A portable one never does, because it runs only the portable suite.
    /// </summary>
    public void RequireIsolation(string? flag)
    {
        if (NeedsIsolatedDesktop && flag != "1")
            throw new InvalidOperationException("Use an isolated disposable Windows test desktop for mutation testing.");
    }
}

/// <summary>Stops a mutation campaign from starting inside another one, for example when the runner under test calls the tool again.</summary>
internal static class Reentrancy
{
    /// <summary>Set to 1 in every process a campaign starts. It has one job: to refuse a nested campaign.</summary>
    public const string Variable = "TALOSSTEP_MUTATION_ACTIVE";

    /// <summary>Read by Directory.Build.props. Set to 1 so the repository path is rewritten and binaries are identical across copies.</summary>
    public const string PathMapVariable = "TALOSSTEP_TRIAL";

    public static void Guard(string? current)
    {
        if (current == "1") throw new InvalidOperationException("A mutation campaign cannot start inside a mutation trial.");
    }
}
