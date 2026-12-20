using System.Text;
using System.Xml.Linq;

namespace TalosStep.Tests;

/// <summary>Writes a tiny repository and a native-format coverage report so the verifier can be tested with exact numbers.</summary>
internal sealed class SyntheticCoverage : IDisposable
{
    public DirectoryInfo Root { get; } = Directory.CreateTempSubdirectory("TalosStep-synthetic-");
    public string Path(string name) => System.IO.Path.Combine(Root.FullName, name);

    public SyntheticCoverage(params string[] modules)
    {
        foreach (var folder in new[] { "src", "tests", "tools", "examples" }) Directory.CreateDirectory(Path(folder));
        var manifest = new StringBuilder("{");
        manifest.Append(string.Join(",", modules.Select(m => $"\"{m}\":\"production\"")));
        manifest.Append('}');
        File.WriteAllText(Path("production.json"), manifest.ToString());
        foreach (var module in modules) File.WriteAllText(Path("src/" + module + ".csproj"), "<Project />");
        File.WriteAllText(Path("run.started"), "start");
        // The marker is older than every file written after it.
        File.SetLastWriteTimeUtc(Path("run.started"), DateTime.UtcNow.AddMinutes(-5));
    }

    /// <summary>One module element with <paramref name="lines"/> single-line ranges, of which <paramref name="covered"/> are covered.</summary>
    public static XElement Module(string name, int lines, int covered, string id = "build-1", int methods = 1)
    {
        var functions = new XElement("functions");
        int perMethod = lines / methods;
        int line = 1;
        for (int m = 0; m < methods; m++)
        {
            int count = m == methods - 1 ? lines - perMethod * (methods - 1) : perMethod;
            var ranges = new XElement("ranges");
            int hit = 0;
            for (int i = 0; i < count; i++, line++)
            {
                bool isCovered = line <= covered;
                if (isCovered) hit++;
                ranges.Add(new XElement("range", new XAttribute("source_id", "0"), new XAttribute("start_line", line),
                    new XAttribute("end_line", line), new XAttribute("covered", isCovered ? "yes" : "no")));
            }
            functions.Add(new XElement("function", new XAttribute("token", "0x" + (m + 1).ToString("x")), new XAttribute("name", "M" + m),
                new XAttribute("namespace", "Sample"), new XAttribute("type_name", "T"),
                new XAttribute("blocks_covered", hit), new XAttribute("blocks_not_covered", count - hit), ranges));
        }
        return new XElement("module", new XAttribute("id", id), new XAttribute("name", name + ".dll"),
            new XElement("source_files", new XElement("source_file", new XAttribute("id", "0"), new XAttribute("path", name + ".cs"))), functions);
    }

    /// <summary>
    /// A module with one source line made of two ranges, like a line with a condition. The first range runs and the second does not,
    /// which the native report calls a partially covered line.
    /// </summary>
    public static XElement ModuleWithPartialLine(string name, int fullLines)
    {
        var module = Module(name, fullLines, fullLines);
        var function = module.Descendants("function").First();
        int line = fullLines + 1;
        var ranges = function.Element("ranges")!;
        foreach (var (column, covered) in new[] { (5, "yes"), (30, "no") })
            ranges.Add(new XElement("range", new XAttribute("source_id", "0"), new XAttribute("start_line", line), new XAttribute("end_line", line),
                new XAttribute("start_column", column), new XAttribute("end_column", column + 10), new XAttribute("covered", covered)));
        function.SetAttributeValue("blocks_covered", fullLines + 1);
        function.SetAttributeValue("blocks_not_covered", 1);
        return module;
    }

    public void WriteReport(string file, params XElement[] modules) =>
        new XDocument(new XElement("results", modules)).Save(Path(file));

    public void WriteDecisions(string module, string[] expected, string[] hits)
    {
        File.WriteAllLines(Path(module + ".branches"), expected);
        File.WriteAllLines(Path(module + ".1.hits"), hits);
    }

    public void Dispose() => Root.Delete(true);
}
