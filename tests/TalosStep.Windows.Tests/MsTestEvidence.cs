using System.IO;
using System.Text;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TalosStep.Core;

namespace TalosStep.Integration;

/// <summary>
/// The MSTest adapter for evidence. It runs after the attempt and its cleanup are finished and attaches only files that exist, that the manifest lists,
/// that sit directly in the attempt folder and whose content has the shape of their extension. A truncated PNG, a video that is not an MP4 and a path
/// that leaves the folder are never attached.
/// </summary>
internal static class MsTestEvidence
{
    private static readonly byte[] _pngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    internal static IReadOnlyList<string> Attach(TestContext context, RunResult result)
    {
        var valid = ValidFiles(result);
        foreach (string path in valid) context.AddResultFile(path);
        return valid;
    }

    internal static IReadOnlyList<string> ValidFiles(RunResult result)
    {
        if (result.Manifest is not string manifest || !File.Exists(manifest) || !IsValid(manifest)) return [];
        string folder = Path.GetFullPath(Path.GetDirectoryName(manifest)!);
        using var document = JsonDocument.Parse(File.ReadAllBytes(manifest));
        var listed = document.RootElement.TryGetProperty("files", out var files) && files.ValueKind == JsonValueKind.Array
            ? files.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.String).Select(item => item.GetString()!)
            : Enumerable.Empty<string>();
        var valid = new List<string> { manifest };
        foreach (string name in listed.Distinct(StringComparer.Ordinal))
        {
            string full = Path.GetFullPath(Path.Combine(folder, name));
            if (string.Equals(Path.GetDirectoryName(full), folder, StringComparison.OrdinalIgnoreCase) && !valid.Contains(full) && File.Exists(full) && IsValid(full))
                valid.Add(full);
        }
        return valid;
    }

    internal static bool IsValid(string path)
    {
        var bytes = File.ReadAllBytes(path);
        return Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".png" => bytes.Length > _pngSignature.Length && bytes.AsSpan(0, _pngSignature.Length).SequenceEqual(_pngSignature),
            ".mp4" => bytes.Length > 12 && Encoding.ASCII.GetString(bytes, 4, 4) == "ftyp",
            ".json" => Parses(bytes),
            ".jsonl" => Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries).All(line => Parses(Encoding.UTF8.GetBytes(line))),
            _ => false
        };
    }

    private static bool Parses(byte[] bytes)
    {
        try
        {
            using var document = JsonDocument.Parse(bytes);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
