using System.Text.Json;

namespace TalosStep.Quality;

public static class Inventory
{
    public static string[] Projects(string root) => new[] { "src", "tools", "tests", "examples" }
        .SelectMany(d => Directory.GetFiles(Path.Combine(root, d), "*.csproj", SearchOption.AllDirectories))
        .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(p => p is "bin" or "obj")).Order().ToArray();

    public static string[] Production(string root)
    {
        var map = JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllBytes(Path.Combine(root, "production.json")))!;
        var names = Projects(root).Select(f => Path.GetFileNameWithoutExtension(f)).Order();
        if (!names.SequenceEqual(map.Keys.Order()) || map.Values.Any(x => x is not ("production" or "test" or "tool" or "example")))
            throw new InvalidDataException("The project manifest does not match the source tree.");
        var modules = map.Where(x => x.Value == "production").Select(x => x.Key).ToArray();
        if (modules.Length == 0 || Directory.GetFiles(Path.Combine(root, "src"), "*.csproj", SearchOption.AllDirectories)
            .Any(p => !modules.Contains(Path.GetFileNameWithoutExtension(p))))
            throw new InvalidDataException("Missing production module.");
        return modules;
    }
}
