using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace TalosStep.Quality;

/// <summary>What was measured in one module. <paramref name="IsGated"/> is false for a module that only publishes its numbers.</summary>
public sealed record ModuleCoverage(string Module, bool IsGated, string Status, int Lines, int CoveredLines, int Branches, int CoveredBranches, string[] Gaps, string[] Excluded);

/// <summary>
/// The coverage gate of a folder with its own project manifest, such as <c>ide/</c>. It reads Cobertura reports.
/// A "production" module needs covered = total. A "measured" module publishes its real numbers and its gaps, and a run without it says "Pending".
/// </summary>
public static class ModuleGate
{
    public const string Passed = "Passed";
    public const string Failed = "Failed";
    public const string Measured = "Measured";
    public const string Pending = "Pending";

    private static readonly string[] Kinds = ["production", "measured", "test", "tool"];
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    /// <summary>Reads the manifest and compares it with the projects on disk. A project outside the manifest, or a manifest line without a project, fails.</summary>
    public static IReadOnlyDictionary<string, string> Manifest(string root, string manifest)
    {
        var map = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllBytes(manifest))!;
        string[] projects = [.. Inventory.Projects(root).Select(file => Path.GetFileNameWithoutExtension(file)!).Order(StringComparer.Ordinal)];
        string[] outside = [.. projects.Except(map.Keys).Concat(map.Keys.Except(projects))];
        if (outside.Length > 0) throw new InvalidDataException("The project manifest does not match the source tree: " + string.Join(", ", outside));
        if (map.Values.Except(Kinds).Any()) throw new InvalidDataException("Unknown kind of project in the manifest.");
        string source = Path.Combine(Path.GetFullPath(root), "src") + Path.DirectorySeparatorChar;
        string[] hidden = [.. Inventory.Projects(root).Where(file => file.StartsWith(source, StringComparison.Ordinal))
            .Select(file => Path.GetFileNameWithoutExtension(file)!).Where(name => map[name] is not ("production" or "measured"))];
        if (hidden.Length > 0) throw new InvalidDataException("A project of src is not measured: " + string.Join(", ", hidden));
        return map;
    }

    /// <summary>Writes <c>module-coverage.json</c> to <paramref name="run"/> and says whether every production module is complete.</summary>
    public static bool Analyze(string root, string manifest, string run)
    {
        var map = Manifest(root, manifest);
        string marker = Path.Combine(run, "run.started");
        if (!File.Exists(marker)) throw CoverageDiagnostics.Failure(CoverageDiagnostics.StartMarkerMissing, "Run start marker is missing.");
        string[] reports = [.. Directory.GetFiles(run, "*.cobertura.xml", SearchOption.AllDirectories).Order(StringComparer.Ordinal)];
        if (reports.Length == 0) throw CoverageDiagnostics.Failure(CoverageDiagnostics.ReportMissing, "Coverage report is missing.");
        foreach (string report in reports.Where(file => File.GetLastWriteTimeUtc(file) < File.GetLastWriteTimeUtc(marker)))
            throw CoverageDiagnostics.Failure(CoverageDiagnostics.ReportStale, "Coverage report is older than the run: " + Path.GetFileName(report));
        var packages = reports.SelectMany(file => XDocument.Load(file).Descendants("package")).ToLookup(
            package => ((string?)package.Attribute("name") ?? "").Replace(".dll", "", StringComparison.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);
        ModuleCoverage[] modules = [.. map.Where(item => item.Value is "production" or "measured")
            .Select(item => Measure(root, item.Key, item.Value == "production", [.. packages[item.Key]]))];
        bool pass = modules.All(module => module.Status != Failed);
        File.WriteAllText(Path.Combine(run, "module-coverage.json"), JsonSerializer.Serialize(new { pass, modules }, Json));
        return pass;
    }

    private static ModuleCoverage Measure(string root, string name, bool gated, XElement[] packages)
    {
        // The same line can be in two reports, or in a method and in its lambda. Only identical decisions are joined, and never added.
        var lines = new SortedDictionary<(string File, int Line), (bool Hit, int Covered, int Total)>();
        var closed = new Dictionary<(string Class, string File, int Line), bool>();
        foreach (var type in packages.SelectMany(package => package.Descendants("class")))
        {
            string file = Relative(root, (string?)type.Attribute("filename") ?? "");
            foreach (var line in type.Elements("lines").Elements("line"))
            {
                int number = (int)line.Attribute("number")!;
                bool hit = (int)line.Attribute("hits")! > 0;
                (int covered, int total) = Decisions((string?)line.Attribute("condition-coverage"));
                var before = lines.GetValueOrDefault((file, number));
                bool better = total > before.Total || (total == before.Total && covered > before.Covered);
                lines[(file, number)] = (hit || before.Hit, better ? covered : before.Covered, better ? total : before.Total);
                var key = ((string?)type.Attribute("name") ?? "", file, number);
                closed[key] = hit || closed.GetValueOrDefault(key);
            }
        }

        string[] gaps = [.. lines.Where(line => !line.Value.Hit || line.Value.Covered < line.Value.Total)
            .Select(line => $"{line.Key.File}:{line.Key.Line} " + (line.Value.Hit ? $"branches {line.Value.Covered}/{line.Value.Total}" : "not executed"))
            // A lambda that never ran shares its line with code that did run.
            .Concat(closed.Where(item => !item.Value && lines[(item.Key.File, item.Key.Line)].Hit).Select(item => $"{item.Key.File}:{item.Key.Line} not executed inside {item.Key.Class}"))
            .Order(StringComparer.Ordinal)];
        int hits = lines.Values.Count(line => line.Hit), branches = lines.Values.Sum(line => line.Total), taken = lines.Values.Sum(line => line.Covered);
        string status = lines.Count == 0 ? (gated ? Failed : Pending) : !gated ? Measured : gaps.Length == 0 ? Passed : Failed;
        return new(name, gated, status, lines.Count, hits, branches, taken, gaps, Exclusions(root, name));
    }

    /// <summary>Lists each attribute that takes code out of the measurement, so a reader sees what the numbers do not include.</summary>
    private static string[] Exclusions(string root, string name)
    {
        string folder = Path.Combine(root, "src", name);
        return [.. Directory.GetFiles(folder, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"))
            .SelectMany(file => File.ReadLines(file).Select((text, index) => (text, index))
                .Where(line => line.text.Contains("[ExcludeFromCodeCoverage", StringComparison.Ordinal)).Select(line => $"{Relative(root, file)}:{line.index + 1}"))
            .Order(StringComparer.Ordinal)];
    }

    private static string Relative(string root, string file) =>
        Path.IsPathRooted(file) ? Path.GetRelativePath(root, file).Replace('\\', '/') : file.Replace('\\', '/');

    private static (int Covered, int Total) Decisions(string? text)
    {
        var match = Regex.Match(text ?? "", @"\((\d+)/(\d+)\)$", RegexOptions.CultureInvariant);
        return match.Success ? (Number(match.Groups[1]), Number(match.Groups[2])) : (0, 0);
        static int Number(Group group) => int.Parse(group.Value, NumberStyles.None, CultureInfo.InvariantCulture);
    }
}
