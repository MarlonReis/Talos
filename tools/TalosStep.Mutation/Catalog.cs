using System.Text.Json;

namespace TalosStep.Mutation;

/// <summary>
/// The operator rules in force, fixed before any measurement. A change to the applicable operators or to the
/// way an ID is built must raise <see cref="Version"/>, so two reports are only compared when their rules are the same.
/// </summary>
internal static class CatalogRules
{
    public const int Version = 4;

    public static readonly string[] Operators = ["ReplaceOperator", "FlipBoolean", "ChangeConstant", "NegateCondition", "DefaultReturn", "RemoveCall"];

    /// <summary>One line per rule. This text is what a reviewer reads, and a test keeps it in step with the code.</summary>
    public static readonly string[] Rules =
    [
        "ReplaceOperator: comparison, equality, logical and arithmetic operators on bool, int, long and double expressions are swapped for their counterpart.",
        "FlipBoolean: a true or false literal becomes the other literal.",
        "ChangeConstant: the integers 0, 1, 2, 10, 30, 120 and 200 used in a comparison or argument change. Zero becomes 1 and the others become 0.",
        "NegateCondition: the condition of an if statement is negated when it declares no variable.",
        "DefaultReturn: a returned value-type expression becomes default, unless it is already the constant default, because that change gives an identical program.",
        "RemoveCall: a void call to an observable method is removed. Observable means Emit, CheckDependencies, ThrowIfCancellationRequested, Validate, Close, Invoke, Add or SetValue.",
        "Identity: the ID is the first 24 hex characters of SHA-256 over file, position, operator, original text and replacement."
    ];
}

/// <summary>One change as written to the inventory. The ID is stable for the same file, position, operator and alteration.</summary>
internal sealed record CatalogEntry(string Id, string File, int Line, string Operator, string Module);

/// <summary>The result of comparing this catalog with the previous revision's.</summary>
internal sealed record CatalogComparison(int Previous, int Current, string[] Added, string[] Removed, bool SameRules)
{
    public bool Reduced => Current < Previous;
    public bool Changed => Added.Length != 0 || Removed.Length != 0;
}

internal static class CatalogHistory
{
    /// <summary>Compares by ID. Entries are keyed by ID because it is stable across runs for unchanged code.</summary>
    public static CatalogComparison Compare(IReadOnlyCollection<CatalogEntry> previous, int previousVersion, IReadOnlyCollection<CatalogEntry> current)
    {
        var before = previous.Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
        var now = current.Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
        return new(before.Count, now.Count, [.. now.Except(before).Order(StringComparer.Ordinal)],
            [.. before.Except(now).Order(StringComparer.Ordinal)], previousVersion == CatalogRules.Version);
    }

    public static (int Version, CatalogEntry[] Entries) Read(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        // Catalog version 2 was a bare array. It has no module field, so the module is the project folder in the file path.
        bool legacy = document.RootElement.ValueKind == JsonValueKind.Array;
        int version = legacy ? LegacyVersion : document.RootElement.GetProperty("catalogVersion").GetInt32();
        var rows = legacy ? document.RootElement : document.RootElement.GetProperty("mutants");
        var entries = rows.EnumerateArray()
            .Select(m => new CatalogEntry(m.GetProperty("id").GetString()!, m.GetProperty("file").GetString()!, m.GetProperty("line").GetInt32(),
                m.GetProperty("operator").GetString()!, legacy ? ModuleOf(m.GetProperty("file").GetString()!) : m.GetProperty("module").GetString()!)).ToArray();
        return (version, entries);
    }

    /// <summary>The version of the catalog that was written as a bare array.</summary>
    public const int LegacyVersion = 2;

    private static string ModuleOf(string file) => file.Split('/', '\\') is ["src", var module, ..] ? module : "";

    /// <summary>
    /// A shrinking catalog is accepted only with a written reason. Silence is not allowed, because a smaller catalog is the easiest
    /// way to reach a perfect score.
    /// </summary>
    public static void RequireJustification(CatalogComparison comparison, string? justification)
    {
        if (comparison.Reduced && string.IsNullOrWhiteSpace(justification))
            throw new InvalidDataException(
                $"The catalog shrank from {comparison.Previous} to {comparison.Current} mutants. State the reason in the justification file.");
    }
}
