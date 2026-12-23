using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace TalosStep.Quality;

/// <summary>
/// Opens the generated extension package and compares it with <c>vsix.json</c> and <c>docs/dependencies.json</c> of the extension folder.
/// It reads the archive in memory. Nothing is extracted and nothing is loaded.
/// </summary>
public static class VsixAudit
{
    private sealed record Contents(string Identity, string Publisher, string VersionRange, string[] Architectures, string[] Required);
    private sealed record Component(string Folder, string[] Assemblies);

    private static readonly XNamespace Schema = "http://schemas.microsoft.com/developer/vsx-schema/2011";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Folders of a developer or of a build machine. The names stay inside a binary that was not built with mapped paths.</summary>
    private static readonly string[] LocalPaths = ["/Users/", "/home/", "/private/", ":\\Users\\", ":\\a\\", ":/Users/", ":/a/"];

    /// <summary>Returns every problem. An empty list approves the package.</summary>
    public static IReadOnlyList<string> Check(string package, string root)
    {
        var expected = JsonSerializer.Deserialize<Contents>(File.ReadAllBytes(Path.Combine(root, "vsix.json")), Json)!;
        using var dependencies = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root, "docs", "dependencies.json")));
        var packaged = dependencies.RootElement.GetProperty("packaged").Deserialize<Component[]>(Json)!;
        string version = XDocument.Load(Path.Combine(root, "Directory.Build.props")).Descendants("Version").Single().Value;
        var problems = new List<string>();
        using var archive = ZipFile.OpenRead(package);
        // Some tools write the part names as in a URI.
        var entries = archive.Entries.Where(entry => entry.Name.Length > 0).ToLookup(entry => Uri.UnescapeDataString(entry.FullName).Replace('\\', '/'), StringComparer.OrdinalIgnoreCase);
        problems.AddRange(entries.Where(group => group.Count() > 1).Select(group => "Repeated file: " + group.Key));
        problems.AddRange(entries.Where(group => group.Key.Split('/').Contains("..") || group.Key.StartsWith('/')).Select(group => "Path outside the package: " + group.Key));
        problems.AddRange(expected.Required.Where(name => !entries.Contains(name)).Select(name => "Missing file: " + name));
        problems.AddRange(entries.Select(group => group.Key)
            .Where(name => Path.GetExtension(name).ToLowerInvariant() is ".pdb" or ".mdb" or ".user" or ".binlog" or ".cache").Select(name => "Debug or local file: " + name));
        if (entries["extension.vsixmanifest"].FirstOrDefault() is { } manifest)
        {
            using var stream = manifest.Open();
            CheckManifest(XDocument.Load(stream), expected, version, entries.Select(group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase), problems);
        }

        foreach (var group in entries)
        {
            string folder = group.Key.Contains('/') ? group.Key[..group.Key.IndexOf('/')] : "";
            string file = Path.GetFileName(group.Key);
            bool binary = Path.GetExtension(file).ToLowerInvariant() is ".dll" or ".exe";
            string name = Path.GetFileNameWithoutExtension(file);
            if (name.EndsWith(".resources", StringComparison.OrdinalIgnoreCase)) name = Path.GetFileNameWithoutExtension(name);
            if (binary && !packaged.Any(item => item.Folder == folder && item.Assemblies.Contains(name, StringComparer.OrdinalIgnoreCase)))
                problems.Add("Component outside docs/dependencies.json: " + group.Key);
            // The files of other owners keep the paths of their own build machines.
            bool own = binary ? name.StartsWith("TalosStep", StringComparison.OrdinalIgnoreCase) : Path.GetExtension(file) is ".json" or ".xml" or ".pkgdef" or ".vsixmanifest" or ".txt" or ".tmLanguage";
            if (own && LocalPath(Read(group.First())) is { } path) problems.Add($"Local path {path} in {group.Key}");
        }

        return problems;
    }

    private static void CheckManifest(XDocument manifest, Contents expected, string version, HashSet<string> files, List<string> problems)
    {
        var metadata = manifest.Root!.Element(Schema + "Metadata")!;
        var identity = metadata.Element(Schema + "Identity")!;
        Same("identity", expected.Identity, (string?)identity.Attribute("Id"));
        Same("publisher", expected.Publisher, (string?)identity.Attribute("Publisher"));
        Same("version", version, (string?)identity.Attribute("Version"));
        foreach (string name in new[] { "License", "Icon" })
        {
            string? file = metadata.Element(Schema + name)?.Value;
            if (file == null || !files.Contains(file)) problems.Add($"The manifest names no {name} file of the package.");
        }

        var targets = manifest.Descendants(Schema + "InstallationTarget").ToArray();
        if (targets.Length == 0 || targets.Any(target => ((string?)target.Attribute("Version"))?.Replace(" ", "", StringComparison.Ordinal) != expected.VersionRange))
            problems.Add("Unexpected range of Visual Studio versions.");
        Same("architectures", string.Join(",", expected.Architectures.Order(StringComparer.Ordinal)),
            string.Join(",", targets.Select(target => target.Element(Schema + "ProductArchitecture")?.Value).Distinct().Order(StringComparer.Ordinal)));

        void Same(string what, string wanted, string? found)
        {
            if (wanted != found) problems.Add($"Unexpected {what}: {found ?? "none"} instead of {wanted}.");
        }
    }

    private static byte[] Read(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    private static string? LocalPath(byte[] content) =>
        LocalPaths.FirstOrDefault(path => content.AsSpan().IndexOf(Encoding.UTF8.GetBytes(path)) >= 0 || content.AsSpan().IndexOf(Encoding.Unicode.GetBytes(path)) >= 0);
}
