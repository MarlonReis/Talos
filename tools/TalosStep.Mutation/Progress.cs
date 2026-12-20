using System.Text.Json;

namespace TalosStep.Mutation;

/// <summary>
/// Saves a long campaign after every mutant so an interruption does not lose hours of work. Saved results are only reused for the
/// exact same inventory. A file written for another inventory is refused, never merged.
/// </summary>
internal static class Progress
{
    private sealed record Saved(int CatalogVersion, string InventoryId, MutantResult[] Results);

    public static void Save(string path, string inventoryId, IReadOnlyList<MutantResult> results)
    {
        // Write to a temporary file and replace, so a crash in the middle never leaves a half-written file.
        string temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(new Saved(CatalogRules.Version, inventoryId, [.. results]), Report.Json));
        File.Move(temporary, path, overwrite: true);
    }

    public static IReadOnlyList<MutantResult> Load(string path, string inventoryId)
    {
        if (!File.Exists(path)) throw new InvalidDataException("There is no saved progress to resume in this folder.");
        var saved = JsonSerializer.Deserialize<Saved>(File.ReadAllText(path), Report.Json) ?? throw new InvalidDataException("The saved progress is empty.");
        if (saved.CatalogVersion != CatalogRules.Version)
            throw new InvalidDataException("The saved progress was made with other operator rules and cannot be resumed.");
        if (saved.InventoryId != inventoryId)
            throw new InvalidDataException("The saved progress belongs to a different inventory and cannot be resumed.");
        return saved.Results;
    }
}
