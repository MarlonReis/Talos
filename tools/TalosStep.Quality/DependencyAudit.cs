using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;

namespace TalosStep.Quality;

public static class DependencyAudit
{
    private const string _source = "https://api.nuget.org/v3/index.json";
    private sealed record Receipt(string Authors, string Origin, string ContentHash, string ArchiveSha512, bool Verified);

    public static void Check(string name, string authors, IEnumerable<string> allowed)
    {
        if (!allowed.Contains(name, StringComparer.OrdinalIgnoreCase) || !HasMicrosoftAuthor(authors))
            throw new InvalidDataException($"Unapproved dependency: {name}");
    }

    // One publisher name contains a comma, so the whole text is compared before it is split into separate authors.
    private static bool HasMicrosoftAuthor(string authors) =>
        IsMicrosoft(authors.Trim()) || authors.Split(',', ';').Any(author => IsMicrosoft(author.Trim()));

    private static bool IsMicrosoft(string author) =>
        author is "Microsoft" or "Microsoft Corporation" or "Microsoft Open Technologies, Inc.";

    /// <summary>A package must come from the one declared feed. Any other origin, or none, fails the audit.</summary>
    public static string CheckOrigin(string? origin, string key) =>
        origin == _source ? origin : throw new InvalidDataException("Unexpected origin for " + key);

    public static void CheckHashes(string metadata, string assets, string locked)
    {
        if (string.IsNullOrWhiteSpace(metadata) || metadata!=assets || metadata!=locked ||
            Convert.FromBase64String(metadata).Length!=64)
            throw new InvalidDataException("NuGet content hash mismatch.");
    }

    public static void Verify(string root, string output)
    {
        string[] approved = JsonSerializer.Deserialize<string[]>(File.ReadAllText(Path.Combine(root, "docs/dependencies.json")))!;
        var records = new Dictionary<string, Receipt>(StringComparer.OrdinalIgnoreCase);
        var sources = XDocument.Load(Path.Combine(root,"NuGet.Config")).Descendants("packageSources").Elements("add").ToArray();
        if(sources.Length!=1 || (string?)sources[0].Attribute("value")!=_source)
            throw new InvalidDataException("Unexpected package source.");
        foreach (var project in Inventory.Projects(root))
        {
            string dir = Path.GetDirectoryName(project)!;
            string path = Path.Combine(dir, "obj/project.assets.json");
            using var lockFile = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(dir,"packages.lock.json")));
            using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
            var assets = doc.RootElement;
            var folders = assets.GetProperty("packageFolders").EnumerateObject().Select(p=>p.Name).ToArray();
            var sdk = (string?)XDocument.Load(project).Root?.Attribute("Sdk") ?? "";
            if (sdk.StartsWith("MSTest.Sdk/",StringComparison.Ordinal))
            {
                string relative=sdk.ToLowerInvariant();
                if (!records.ContainsKey(sdk)) records.Add(sdk, Inspect(Locate(folders,relative),sdk,approved));
            }
            else if(sdk!="Microsoft.NET.Sdk") throw new InvalidDataException("Unknown project SDK.");
            foreach (var framework in assets.GetProperty("project").GetProperty("frameworks").EnumerateObject())
            {
                if (!framework.Value.TryGetProperty("downloadDependencies", out var downloads)) continue;
                foreach (var download in downloads.EnumerateArray())
                {
                    string name = download.GetProperty("name").GetString()!;
                    string range = download.GetProperty("version").GetString()!;
                    var bounds = range.Trim('[', ']').Split(',', StringSplitOptions.TrimEntries);
                    if (!range.StartsWith('[') || !range.EndsWith(']') ||
                        bounds.Length != 2 || bounds[0] != bounds[1] || !Version.TryParse(bounds[0], out _))
                        throw new InvalidDataException("Expected an exact SDK download version for " + name);
                    string key = name + "/" + bounds[0];
                    if (!records.ContainsKey(key))
                        records.Add(key, Inspect(Locate(folders, key.ToLowerInvariant()), key, approved));
                }
            }
            var dependencies=lockFile.RootElement.GetProperty("dependencies").EnumerateObject()
                .SelectMany(group=>group.Value.EnumerateObject()).ToArray();
            foreach (var entry in assets.GetProperty("libraries").EnumerateObject())
            {
                var item = entry.Value;
                if (item.GetProperty("type").GetString() != "package") continue;
                var parts = entry.Name.Split('/');
                var hashes = dependencies.Where(d=>d.Name.Equals(parts[0],StringComparison.OrdinalIgnoreCase) &&
                        d.Value.TryGetProperty("resolved",out var version) && version.GetString()==parts[1])
                    .Select(d=>d.Value.GetProperty("contentHash").GetString()!).Distinct().ToArray();
                if(hashes.Length!=1) throw new InvalidDataException("Package missing or inconsistent in lock: "+entry.Name);
                if(!records.TryGetValue(entry.Name,out var receipt))
                {
                    string folder = Locate(folders,item.GetProperty("path").GetString()!);
                    receipt=Inspect(folder,entry.Name,approved);
                    records.Add(entry.Name,receipt);
                }
                CheckHashes(receipt.ContentHash,item.GetProperty("sha512").GetString()!,hashes[0]);
            }
        }
        if (records.Count == 0) throw new InvalidDataException("No package inventory.");
        File.WriteAllText(output, JsonSerializer.Serialize(records,new JsonSerializerOptions {WriteIndented=true}));
    }

    private static string Locate(string[] bases,string relative)
    {
        if(Path.IsPathRooted(relative) || relative.Replace('\\','/').Split('/').Contains(".."))
            throw new InvalidDataException("Invalid cache path.");
        return bases.Select(p=>Path.Combine(p,relative)).First(Directory.Exists);
    }

    private static Receipt Inspect(string folder,string key,string[] approved)
    {
        using var metadata = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(folder,".nupkg.metadata")));
        var origin=CheckOrigin(metadata.RootElement.GetProperty("source").GetString(),key);
        var content=metadata.RootElement.GetProperty("contentHash").GetString()!;
        CheckHashes(content,content,content);
        string archive=Directory.GetFiles(folder,"*.nupkg").Single();
        using var input=File.OpenRead(archive);
        var digest=Convert.ToBase64String(SHA512.HashData(input));
        input.Position=0;
        using var zip=new ZipArchive(input,ZipArchiveMode.Read);
        using var stream=zip.Entries.Single(e=>e.FullName.IndexOf('/')<0 && e.Name.EndsWith(".nuspec",StringComparison.OrdinalIgnoreCase)).Open();
        var spec=XDocument.Load(stream).Descendants().Single(e=>e.Name.LocalName=="metadata");
        string Read(string name)=>spec.Elements().Single(e=>e.Name.LocalName==name).Value;
        string id=Read("id"), authors=Read("authors");
        if(!key.Equals(id+"/"+Read("version"),StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Unexpected archive identity: "+key);
        Check(id,authors,approved);
        if(zip.GetEntry(".signature.p7s")==null) throw new InvalidDataException("Unsigned package: "+key);
        var start = new ProcessStartInfo("dotnet") {UseShellExecute=false};
        foreach (var argument in new[]{"nuget","verify",archive,"--all"}) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("NuGet verifier unavailable.");
        if(!process.WaitForExit(120000))
        {
            process.Kill(true);
            throw new TimeoutException("NuGet verification timed out.");
        }
        if(process.ExitCode!=0) throw new InvalidDataException("Package signature check failed: "+key);
        return new(authors,origin,content,digest,true);
    }
}
