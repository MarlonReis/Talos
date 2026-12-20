using System.Xml.Linq;

namespace TalosStep.Mutation;

internal sealed class TrialEvidence
{
    private readonly Dictionary<string,List<(int Start,int End)>> _lines=new(StringComparer.OrdinalIgnoreCase);

    /// <param name="suites">The suites the baseline had to run. A portable campaign reads only Core.</param>
    public static TrialEvidence Read(string trialRoot, params string[] suites)
    {
        var map = new TrialEvidence();
        foreach (string suite in suites.Length == 0 ? new[]{"Core","Windows"} : suites)
        {
            var report=Path.Combine(trialRoot,suite,suite+".coverage.xml");
            if (!File.Exists(report)) throw new InvalidDataException("Missing baseline source coverage.");
            foreach (var module in XDocument.Load(report).Descendants("module"))
            {
                var files=module.Descendants("source_file")
                    .ToDictionary(n=>(string)n.Attribute("id")!, n=>((string)n.Attribute("path")!).Replace('\\','/'));
                foreach(var range in module.Descendants("range"))
                {
                    if ((string?)range.Attribute("covered") is not ("yes" or "true" or "1")) continue;
                    string path=files[(string)range.Attribute("source_id")!];
                    int start=(int)range.Attribute("start_line")!, end=(int)range.Attribute("end_line")!;
                    if(start<1 || end<start) throw new InvalidDataException("Invalid baseline source range.");
                    if (!map._lines.TryGetValue(path,out var ranges)) map._lines.Add(path,ranges=[]);
                    ranges.Add((start,end));
                }
            }
        }
        if(map._lines.Count==0) throw new InvalidDataException("Empty mutation baseline coverage.");
        return map;
    }

    /// <summary>True when the baseline executed the line that holds this change. A line outside every executed range was never run by the tests.</summary>
    public bool Covers(Change change) => _lines.Any(file=>
        (file.Key.Equals(change.File,StringComparison.OrdinalIgnoreCase) ||
         file.Key.EndsWith("/"+change.File,StringComparison.OrdinalIgnoreCase)) &&
        file.Value.Any(range=>range.Start<=change.Line && change.Line<=range.End));

    public static IReadOnlyDictionary<string,string> Digests(string directory) =>
        Directory.GetFiles(directory,"loaded-*",SearchOption.TopDirectoryOnly)
            .ToDictionary(f=>Path.GetFileName(f)["loaded-".Length..],f=>File.ReadAllText(f).Trim());

    public static bool SameBuild(IReadOnlyDictionary<string,string> left,IReadOnlyDictionary<string,string> right) =>
        left.Count>0 && left.Count==right.Count &&
        left.All(pair=>pair.Value.Length==64 && right.TryGetValue(pair.Key,out var digest) && pair.Value==digest);
}
