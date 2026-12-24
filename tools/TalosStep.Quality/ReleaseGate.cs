using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TalosStep.Quality;

/// <summary>One check that a person does by hand. <paramref name="Source"/> is the identity of the sources that were checked.</summary>
public sealed record ReleaseCheck(string Id, string Title, string Status, string? Source, string? Version, string? Date);

/// <summary>
/// Decides whether a release may be published. A rehearsal always lists what is missing and never publishes.
/// A check counts only for the sources it was made with, so a later change makes it pending again.
/// </summary>
public static class ReleaseGate
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// The identity of the sources: a hash over the names and the texts of all files of the given folders. Line endings do not count,
    /// so it is the same on every system. The record of a check is outside these folders, so writing it does not change the identity.
    /// </summary>
    public static string SourceId(IEnumerable<string> folders)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (string folder in folders)
        {
            string parent = Path.GetDirectoryName(Path.GetFullPath(folder))!;
            var files = Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Select(file => (File: file, Name: Path.GetRelativePath(parent, file).Replace('\\', '/')))
                .Where(item => !item.Name.Split('/').Any(part => part is "bin" or "obj" or ".vs" or "TestResults" or ".DS_Store") && !item.Name.EndsWith(".user", StringComparison.Ordinal))
                .OrderBy(item => item.Name, StringComparer.Ordinal);
            foreach (var (file, name) in files)
            {
                byte[] content = [.. File.ReadAllBytes(file).Where(value => value != (byte)'\r')];
                hash.AppendData(Encoding.UTF8.GetBytes($"{name}\n{content.Length}\n"));
                hash.AppendData(content);
            }
        }

        return Convert.ToHexString(hash.GetHashAndReset())[..16];
    }

    /// <summary>Returns every reason that blocks a publication. An empty list allows it.</summary>
    public static IReadOnlyList<string> Blockers(string checks, string source)
    {
        var all = JsonSerializer.Deserialize<ReleaseCheck[]>(File.ReadAllBytes(checks), Json)!;
        if (all.Length == 0) return ["There is no required check."];
        return [.. all.GroupBy(check => check.Id).Where(group => group.Count() > 1).Select(group => "Repeated check: " + group.Key),
            .. all.Select(check => Reason(check, source)).OfType<string>()];
    }

    private static string? Reason(ReleaseCheck check, string source) => check switch
    {
        { Status: not "Passed" } => $"{check.Id} is {check.Status}: {check.Title}",
        { Source: var made } when made != source => $"{check.Id} was made with other sources: {check.Title}",
        { Version: null or "" } or { Date: null or "" } => $"{check.Id} has no version or date: {check.Title}",
        _ => null
    };
}
