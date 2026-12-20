using System.Globalization;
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

    /// <summary>Reads the saved file of every shard below a folder. Each one must belong to this inventory.</summary>
    public static IReadOnlyList<MutantResult> LoadAll(string folder, string inventoryId)
    {
        string[] files = Directory.Exists(folder) ? Directory.GetFiles(folder, "progress.json", SearchOption.AllDirectories) : [];
        if (files.Length == 0) throw new InvalidDataException("There is no saved progress to join in this folder.");
        return [.. files.Order(StringComparer.Ordinal).SelectMany(file => Load(file, inventoryId))];
    }
}

/// <summary>
/// One part of a campaign that runs on several machines. The parts split the whole inventory: every mutant belongs to exactly one.
/// </summary>
internal sealed record Shard(int Part, int Parts)
{
    public static Shard Parse(string text)
    {
        string[] numbers = text.Split('/');
        if (numbers.Length != 2
            || !int.TryParse(numbers[0], NumberStyles.None, CultureInfo.InvariantCulture, out int part)
            || !int.TryParse(numbers[1], NumberStyles.None, CultureInfo.InvariantCulture, out int parts)
            || part < 1 || part > parts)
            throw new ArgumentException("Use --shard <part>/<parts>, for example 1/12.");
        return new(part, parts);
    }

    /// <summary>Takes every mutant whose position belongs to this part, so slow modules spread over all the parts.</summary>
    public Change[] Select(IReadOnlyList<Change> catalog) => [.. catalog.Where((_, index) => index % Parts == Part - 1)];
}
