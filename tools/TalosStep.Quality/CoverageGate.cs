using System.Globalization;
using System.Text.Json;
using System.Xml.Linq;

namespace TalosStep.Quality;

/// <summary>One measured count. <paramref name="Inventory"/> is how many items the build inventory lists for the same metric.</summary>
public sealed record Metric(string Module, string Name, long Covered, long Total, long Inventory = -1)
{
    /// <summary>A metric with no inventory information is treated as having items, so an empty measurement cannot pass by accident.</summary>
    public string Status => MetricStatus.Decide(Covered, Total, Inventory < 0 ? Math.Max(Total, 1) : Inventory);
    public bool Passed => Status != MetricStatus.Failed;
    public long Missing => Total - Covered;
}

public static class CoverageGate
{
    public static bool MatchesModule(string value, string module)
    {
        string file = Path.GetFileName(value.Replace('\\','/'));
        if (file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) file = file[..^4];
        return file.Equals(module, StringComparison.OrdinalIgnoreCase);
    }

    public static bool Complete(IEnumerable<Metric> metrics, IEnumerable<string> required)
    {
        var rows = metrics.ToArray();
        string[] expected = required.Distinct().ToArray();
        // A module with every metric NotApplicable measured nothing at all, so it cannot satisfy the gate.
        return expected.Length != 0 && rows.Length == expected.Length * 4 &&
            expected.All(m => new[] { "lines", "methods", "blocks", "branches" }
                .All(kind => rows.Count(r => r.Module == m && r.Name == kind && r.Passed) == 1) &&
                rows.Any(r => r.Module == m && r.Status == MetricStatus.Passed));
    }

    // Native XML reports can carry cumulative block counts but no block identities.
    // Accept a complete run per method. Never sum overlapping block counts.
    public static bool Analyze(string root, string run, bool portable = false)
    {
        var modules = Inventory.Gated(root, portable);
        var reports = Directory.EnumerateFiles(run, "*.coverage.xml", SearchOption.AllDirectories).ToArray();
        if (reports.Length == 0) throw CoverageDiagnostics.Failure(CoverageDiagnostics.ReportMissing, "Coverage report is missing.");
        string marker = Path.Combine(run, "run.started");
        if (!File.Exists(marker)) throw CoverageDiagnostics.Failure(CoverageDiagnostics.StartMarkerMissing, "Run start marker is missing.");
        var stamp = File.GetLastWriteTimeUtc(marker);
        var nodes = reports.SelectMany(file =>
        {
            if (File.GetLastWriteTimeUtc(file) < stamp)
                throw CoverageDiagnostics.Failure(CoverageDiagnostics.ReportStale, "Coverage report is older than the run: " + Path.GetFileName(file));
            return LoadModules(file);
        }).ToList();
        var totals = new List<Metric>();
        var gaps = new List<string>();
        foreach (var module in modules)
        {
            var matches = nodes.Where(m => MatchesModule((string?)m.Attribute("name") ?? "", module)).ToList();
            if (matches.Count == 0) { gaps.Add(module + ": " + CoverageDiagnostics.Describe(CoverageDiagnostics.ModuleMissing, "missing module")); continue; }
            var signatures = matches.Select(m => (string?)m.Attribute("id") ?? (string?)m.Attribute("module_id")).Distinct().ToArray();
            if (signatures.Length != 1 || string.IsNullOrWhiteSpace(signatures[0])) gaps.Add(module + ": uncertain binary identity");
            var lines = new Dictionary<string,bool>();
            var methods = new Dictionary<string,(int Hit,int Total)>();
            foreach (var item in matches)
            {
                var paths = item.Descendants("source_file").ToDictionary(x => Attr(x,"id"), x => Attr(x,"path"));
                foreach (var method in item.Descendants("function"))
                {
                    int hit = Number(method, "blocks_covered"), missed = Number(method, "blocks_not_covered");
                    if (hit + missed == 0) continue;
                    string id = string.Join("|", new[] {"token","namespace","type_name","name"}
                        .Select(k => (string?)method.Attribute(k) ?? "")).Trim('|');
                    if (id.Length == 0) throw new InvalidDataException("Missing method identity.");
                    if (methods.TryGetValue(id, out var previous) && previous.Total != hit + missed)
                        throw new InvalidDataException("Incompatible block inventories.");
                    methods[id] = (Math.Max(previous.Hit, hit), hit + missed);
                    foreach (var r in method.Descendants("range"))
                    {
                        var source = paths[Attr(r,"source_id")];
                        int first = Number(r,"start_line"), last = Number(r,"end_line");
                        if (first < 1 || last < first || last - first > 100000) throw new InvalidDataException("Invalid source range.");
                        for (int line=first; line<=last; line++)
                        {
                            string key = $"{source}:{line}|{first}-{last}:{(string?)r.Attribute("start_column")}-{(string?)r.Attribute("end_column")}";
                            lines[key] = lines.GetValueOrDefault(key) || Attr(r,"covered") is "yes" or "true" or "1";
                        }
                    }
                }
            }
            var byLine = lines.GroupBy(x => x.Key.Split('|')[0]).ToList();
            gaps.AddRange(byLine.Where(g => g.Any(x => !x.Value)).Select(g => $"{module}: {g.Key}"));
            gaps.AddRange(methods.Where(x => x.Value.Hit != x.Value.Total).Select(x => $"{module}: {x.Key}"));
            // The report lists every executable function, so these totals are their own inventory.
            totals.Add(new(module,"lines",byLine.Count(g => g.All(x => x.Value)),byLine.Count,byLine.Count));
            totals.Add(new(module,"methods",methods.Count(x => x.Value.Hit > 0),methods.Count,methods.Count));
            totals.Add(new(module,"blocks",methods.Sum(x => (long)x.Value.Hit),methods.Sum(x => (long)x.Value.Total),methods.Sum(x => (long)x.Value.Total)));
            var decisions = Path.Combine(run, module + ".branches");
            if (!File.Exists(decisions)) { gaps.Add(module + ": branch inventory missing"); continue; }
            var expected = File.ReadAllLines(decisions).ToHashSet();
            var hits = Directory.GetFiles(run,module + ".*.hits")
                .Where(file => int.TryParse(Path.GetFileNameWithoutExtension(file)[(module.Length + 1)..], out _))
                .ToArray();
            if (File.GetLastWriteTimeUtc(decisions) < stamp || hits.Any(f => File.GetLastWriteTimeUtc(f) < stamp))
                gaps.Add(module + ": stale branch results");
            if (expected.Any(e => e.Contains(":unsupported", StringComparison.Ordinal)))
                gaps.Add(module + ": incomplete probe inventory");
            var actual = hits.SelectMany(File.ReadAllLines).ToHashSet();
            foreach (string gap in expected.Except(actual)) gaps.Add(module + ": " + gap);
            if (actual.Except(expected).Any()) gaps.Add(module + ": branch identity mismatch");
            totals.Add(new(module,"branches",actual.Intersect(expected).Count(),expected.Count,expected.Count));
        }
        bool pass = gaps.Count == 0 && Complete(totals, modules);
        var metrics = totals.Select(r => new { module=r.Module, metric=r.Name, covered=r.Covered, total=r.Total,
            missing=r.Missing, status=r.Status });
        File.WriteAllText(Path.Combine(run,"coverage-summary.json"),JsonSerializer.Serialize(
            new { pass, metrics, gaps, requirements=Requirements(run) }, new JsonSerializerOptions { WriteIndented=true }));
        return pass;
    }

    /// <summary>
    /// Adds the requirement fraction to a summary that already exists. The requirement report is written at the end of a run,
    /// after the coverage summary, so the fraction can only be attached afterwards. Code coverage and its verdict are left untouched.
    /// </summary>
    public static void AttachRequirements(string run)
    {
        string summaryPath = Path.Combine(run, "coverage-summary.json");
        if (!File.Exists(summaryPath)) throw CoverageDiagnostics.Failure(CoverageDiagnostics.ReportMissing, "Coverage summary is missing.");
        var summary = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllBytes(summaryPath))!.AsObject();
        summary["requirements"] = System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(Requirements(run)));
        File.WriteAllText(summaryPath, summary.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>
    /// Measures requirements apart from code. A requirement counts as tested when every check it maps to has a passing result.
    /// Without a requirement report the result says <c>measured: false</c>, so the summary never claims a number it did not measure.
    /// </summary>
    internal static object Requirements(string run)
    {
        string report = Path.Combine(run, "requirements.json");
        if (!File.Exists(report)) return new { measured = false, applicable = 0, tested = 0, missing = 0 };
        using var document = JsonDocument.Parse(File.ReadAllBytes(report));
        var evidence = document.RootElement.GetProperty("evidence");
        int applicable = evidence.GetArrayLength();
        int tested = evidence.EnumerateArray().Count(e => e.GetProperty("missing").GetArrayLength() == 0);
        var result = new RequirementCoverage(applicable, tested);
        return new { measured = true, applicable = result.Applicable, tested = result.Tested, missing = result.Missing };
    }

    // An empty or unreadable file must fail with a clear reason instead of counting as "nothing to cover".
    private static List<XElement> LoadModules(string file)
    {
        XDocument document;
        try { document = XDocument.Load(file); }
        catch (System.Xml.XmlException failure)
        {
            throw new InvalidDataException(CoverageDiagnostics.Describe(CoverageDiagnostics.ReportInvalid,
                "Coverage report is not valid XML: " + Path.GetFileName(file)), failure);
        }
        var modules = document.Descendants("module").ToList();
        if (modules.Count == 0)
            throw CoverageDiagnostics.Failure(CoverageDiagnostics.ReportEmpty, "Coverage report has no modules: " + Path.GetFileName(file));
        return modules;
    }

    private static string Attr(XElement node, string key) =>
        node.Attribute(key)?.Value ?? throw new InvalidDataException($"Missing coverage field {key}.");
    private static int Number(XElement node, string key) => int.Parse(Attr(node,key), NumberStyles.None, CultureInfo.InvariantCulture);
}
