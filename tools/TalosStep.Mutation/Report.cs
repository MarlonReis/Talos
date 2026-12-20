using System.Text.Json;

namespace TalosStep.Mutation;

/// <summary>Everything a reader needs to reproduce or question a campaign: what ran, with which rules and tools, on which binaries.</summary>
internal sealed record CampaignContext(string Revision, string Sdk, string Configuration, string Scope, string[] Modules, string Suite,
    int BaselineTests, IReadOnlyDictionary<string, string> BinaryDigests);

internal static class Report
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static object Summary(IReadOnlyList<Change> catalog, IReadOnlyList<MutantResult> results, CampaignContext context,
        CatalogComparison? comparison, bool partial)
    {
        var verdict = CampaignGate.Evaluate(catalog.Count, results.Select(r => r.Outcome).ToArray());
        return new
        {
            catalogVersion = CatalogRules.Version,
            generated = catalog.Count,
            executed = results.Count,
            killed = results.Count(r => r.Outcome == Outcomes.Killed),
            passed = verdict.Passed && !partial,
            partial,
            reasons = verdict.Reasons,
            context,
            rules = CatalogRules.Rules,
            operators = catalog.GroupBy(c => c.Operator).OrderBy(g => g.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count()),
            modules = catalog.GroupBy(c => c.Module).OrderBy(g => g.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count()),
            outcomes = Outcomes.All.ToDictionary(o => o, o => results.Count(r => r.Outcome == o)),
            comparison,
            results
        };
    }

    /// <summary>The inventory written before any measurement, with the rules it was built under.</summary>
    public static object Inventory(IReadOnlyList<Change> catalog) => new
    {
        catalogVersion = CatalogRules.Version,
        rules = CatalogRules.Rules,
        mutants = catalog.Select(c => new { id = c.Id, file = c.File, line = c.Line, @operator = c.Operator, module = c.Module, alteration = c.Alteration })
    };

    public static void Write(string folder, string name, object value) =>
        File.WriteAllText(Path.Combine(folder, name), JsonSerializer.Serialize(value, Json));
}
