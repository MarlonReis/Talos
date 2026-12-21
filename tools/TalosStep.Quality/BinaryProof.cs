using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;

namespace TalosStep.Quality;

public sealed record BinaryProof(string Module, Guid ModuleId, string AssemblySha256, string SymbolsSha256)
{
    private static string Digest(string file)
    {
        using var input = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(input));
    }

    public static BinaryProof Inspect(string path)
    {
        var symbols = Path.ChangeExtension(path, ".pdb");
        using var stream = File.OpenRead(path);
        using var image = new PEReader(stream);
        var metadata = image.GetMetadataReader();
        string module = metadata.GetString(metadata.GetAssemblyDefinition().Name);
        Guid id = metadata.GetGuid(metadata.GetModuleDefinition().Mvid);
        if (module != Path.GetFileNameWithoutExtension(path) || id == Guid.Empty)
            throw new InvalidDataException("Unexpected assembly identity.");
        var entry = image.ReadDebugDirectory().Single(d => d.Type == DebugDirectoryEntryType.CodeView);
        var codeView = image.ReadCodeViewDebugDirectoryData(entry);
        using var input = File.OpenRead(symbols);
        using var pdb = MetadataReaderProvider.FromPortablePdbStream(input);
        var header = pdb.GetMetadataReader().DebugMetadataHeader ??
            throw new InvalidDataException("Missing portable PDB header.");
        var identity = new BlobContentId(header.Id);
        if (identity.Guid != codeView.Guid || identity.Stamp != entry.Stamp)
            throw new InvalidDataException("Debug symbols do not match " + module);
        return new(module, id, Digest(path), Digest(symbols));
    }

    public static void VerifyLoaded(string root, string run, bool portable = false)
    {
        var verified = new List<BinaryProof>();
        foreach (var name in Inventory.Gated(root, portable))
        {
            var path = Directory.GetFiles(Path.Combine(root, "src", name, "bin", "Release"), name + ".dll",
                SearchOption.AllDirectories).Single(p => !p.Split(Path.DirectorySeparatorChar).Contains("ref"));
            var proof = Inspect(path);
            string receipt = Path.Combine(run, "loaded-" + name);
            if (!File.Exists(receipt) || File.ReadAllText(receipt) != proof.AssemblySha256 ||
                File.GetLastWriteTimeUtc(receipt) < File.GetLastWriteTimeUtc(Path.Combine(run, "run.started")))
                throw new InvalidDataException("Missing, stale or mismatched test binary for " + name);
            verified.Add(proof);
        }
        File.WriteAllText(Path.Combine(run, "binary-proof.json"),
            JsonSerializer.Serialize(verified, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented=true }));
    }
}
