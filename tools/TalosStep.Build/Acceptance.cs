using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

internal static class Acceptance
{
    internal static bool Write(string run, string revision, bool lifecycle, bool emptyFilter, bool categories, bool package)
    {
        var rules=JsonSerializer.Deserialize<Dictionary<string,string[]>>(
            File.ReadAllBytes("docs/requirement-tests.json"))!;
        var rows=File.ReadLines("docs/acceptance.md").Where(x=>Regex.IsMatch(x,@"^\| T\d"))
            .Select(x=>x.Split('|',StringSplitOptions.TrimEntries)).ToDictionary(x=>x[1],x=>x[4]);
        if(rows.Count!=38 || !rows.Keys.ToHashSet().SetEquals(rules.Keys) || rules.Values.Any(x=>x.Length==0))
            throw new InvalidDataException("Acceptance criteria and evidence mappings differ.");
        var cases=new[]{"Core","Windows"}.SelectMany(s=>
        {
            var trx=Path.Combine(run,s,s+".trx");
            if(!File.Exists(trx)) return Array.Empty<XElement>();
            return XDocument.Load(trx).Descendants().Where(x=>x.Name.LocalName=="UnitTestResult").ToArray();
        }).ToArray();
        var passed=cases.Where(e=>(string?)e.Attribute("outcome")=="Passed")
            .Select(e=>(string?)e.Attribute("testName")??"").ToArray();
        bool Has(string name) => name switch
        {
            "$lifecycle" => lifecycle && File.Exists(Path.Combine(run,"lifecycle.log")),
            "$lifecycleCases" => passed.Count(x=>x.Contains("_ApplicationLifecycle_",StringComparison.Ordinal))==4,
            "$emptyFilter" => emptyFilter,
            "$categories" => categories,
            "$package" => package,
            _ when name.StartsWith("XML-",StringComparison.Ordinal) =>
                passed.Count(x=>x.Contains("_"+name.Replace('-','_'),StringComparison.Ordinal))==1,
            _ => passed.Any(x=>Regex.IsMatch(x,@"(?:^|\.)"+Regex.Escape(name)+@"(?:$|[\s(\[])",RegexOptions.CultureInvariant))
        };
        var evidence=rules.Select(rule=>
        {
            var missing=rule.Value.Where(x=>!Has(x)).ToArray();
            bool reviewed=rows[rule.Key]=="Passed";
            return new { id=rule.Key, checks=rule.Value, missing, reviewed,
                status=missing.Length>0 ? "MissingEvidence" : reviewed ? "Passed" : "ReviewPending" };
        }).ToArray();
        var count=evidence.Count(e=>e.status=="Passed");
        File.WriteAllText(Path.Combine(run,"requirements.json"),JsonSerializer.Serialize(
            new { revision, total=evidence.Length, covered=count, evidence },new JsonSerializerOptions {WriteIndented=true}));
        return count==38;
    }
}
