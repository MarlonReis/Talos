using System.Text.Json;

namespace TalosStep.Quality;

public static class Inventory
{
    public static string[] Projects(string root) => new[] { "src", "tools", "tests", "examples" }
        .Select(d => Path.Combine(root, d)).Where(Directory.Exists).SelectMany(d => Directory.GetFiles(d, "*.csproj", SearchOption.AllDirectories))
        .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(p => p is "bin" or "obj" or "content")).Order().ToArray();

    public static string[] Production(string root)
    {
        var map = JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllBytes(Path.Combine(root, "production.json")))!;
        var names = Projects(root).Select(f => Path.GetFileNameWithoutExtension(f)).Order();
        if (!names.SequenceEqual(map.Keys.Order()) || map.Values.Any(x => x is not ("production" or "test" or "tool" or "example" or "template")))
            throw new InvalidDataException("The project manifest does not match the source tree.");
        var modules = map.Where(x => x.Value == "production").Select(x => x.Key).ToArray();
        // A template package has project files as content and no assembly, so there is nothing in it to measure.
        var packages = map.Where(x => x.Value is "production" or "template").Select(x => x.Key).ToArray();
        if (modules.Length == 0 || Projects(root)
            .Where(p => p.StartsWith(Path.Combine(root, "src") + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .Any(p => !packages.Contains(Path.GetFileNameWithoutExtension(p))))
            throw new InvalidDataException("Missing production module.");
        return modules;
    }

    /// <summary>
    /// Production modules that the portable suite tests completely by itself. Off Windows the desktop suite cannot run, so only these modules
    /// are held to the coverage gate there. The mutation tool keeps the same list for its portable scope, and a test keeps the two equal.
    /// </summary>
    public static readonly string[] PortableModules = ["TalosStep.Core", "TalosStep.Gherkin", "TalosStep.MSTest"];

    /// <summary>The modules a coverage run must prove: every production module, or the portable ones when only the portable suite ran.</summary>
    public static string[] Gated(string root, bool portable)
    {
        var production = Production(root);
        if (!portable) return production;
        if (PortableModules.Except(production).Any()) throw new InvalidDataException("A portable module is not in production.json.");
        return [.. PortableModules];
    }
}
