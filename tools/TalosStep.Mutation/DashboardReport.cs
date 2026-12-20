using System.Text.Json;
using System.Text.Json.Nodes;

namespace TalosStep.Mutation;

/// <summary>
/// Writes a campaign summary in the public mutation testing report schema, version 2, which the Stryker dashboard reads.
/// It only changes the format. The campaign, its rules and its verdict stay the same, so no mutant is added, removed or reclassified.
/// </summary>
internal static class DashboardReport
{
    /// <summary>
    /// The schema has no state for a suspected equivalent mutant, so it is reported as one that survived and says why.
    /// A timeout counts as detected in the schema but not in this project, so the dashboard score can be higher than the badge.
    /// </summary>
    public static string Status(string outcome) => outcome switch
    {
        Outcomes.Killed => "Killed",
        Outcomes.Survived or Outcomes.EquivalentSuspected => "Survived",
        Outcomes.NoCoverage => "NoCoverage",
        Outcomes.Timeout => "Timeout",
        Outcomes.Invalid => "CompileError",
        Outcomes.InfrastructureError => "RuntimeError",
        _ => throw new InvalidDataException("Unknown mutant outcome: " + outcome)
    };

    /// <param name="summary">The content of mutation-summary.json.</param>
    /// <param name="readSource">Reads a source file by its path relative to the repository.</param>
    public static JsonObject Build(string summary, Func<string, string> readSource)
    {
        using var document = JsonDocument.Parse(summary);
        var root = document.RootElement;
        if (root.GetProperty("partial").GetBoolean())
            throw new InvalidDataException("The campaign is partial. Only a complete campaign is published.");
        var files = new JsonObject();
        foreach (var result in root.GetProperty("results").EnumerateArray())
        {
            string path = result.GetProperty("sourceFile").GetString()!;
            if (files[path] is not JsonObject file)
            {
                file = new JsonObject { ["language"] = "cs", ["source"] = readSource(path), ["mutants"] = new JsonArray() };
                files[path] = file;
            }
            string[] lines = file["source"]!.GetValue<string>().Split('\n');
            int line = result.GetProperty("line").GetInt32();
            if (line < 1 || line > lines.Length) throw new InvalidDataException($"{path} has no line {line}.");
            string outcome = result.GetProperty("outcome").GetString()!;
            string description = result.GetProperty("alteration").GetString()!;
            if (outcome == Outcomes.EquivalentSuspected) description += " (suspected equivalent)";
            var mutant = new JsonObject
            {
                ["id"] = result.GetProperty("mutantId").GetString(),
                ["mutatorName"] = result.GetProperty("operatorName").GetString(),
                ["replacement"] = description,
                ["description"] = description,
                ["status"] = Status(outcome),
                ["statusReason"] = outcome,
                ["duration"] = result.GetProperty("durationMs").GetInt64(),
                // The campaign records the line, not the column, so the whole line is marked.
                ["location"] = new JsonObject
                {
                    ["start"] = new JsonObject { ["line"] = line, ["column"] = 1 },
                    ["end"] = new JsonObject { ["line"] = line, ["column"] = lines[line - 1].TrimEnd('\r').Length + 1 }
                }
            };
            if (result.TryGetProperty("killingTest", out var killer) && killer.ValueKind == JsonValueKind.String)
                mutant["killedBy"] = new JsonArray(killer.GetString());
            ((JsonArray)file["mutants"]!).Add(mutant);
        }
        return new JsonObject
        {
            ["schemaVersion"] = "2",
            ["thresholds"] = new JsonObject { ["high"] = 100, ["low"] = 90 },
            ["projectRoot"] = ".",
            ["framework"] = new JsonObject { ["name"] = "TalosStep.Mutation" },
            ["files"] = files
        };
    }

    public static int Run(string output, string summary, string root)
    {
        var report = Build(File.ReadAllText(summary), path => File.ReadAllText(Path.Combine(root, path)));
        File.WriteAllText(output, report.ToJsonString(new JsonSerializerOptions { WriteIndented = false }));
        return 0;
    }
}
