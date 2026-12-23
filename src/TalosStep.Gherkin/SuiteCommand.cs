using System.Text;
using System.Text.RegularExpressions;

namespace TalosStep.Gherkin;

/// <summary>
/// The command behind <c>TalosStep.Generator</c>. It reads a request file, writes the suites and reports each problem in the form that MSBuild
/// and the editors understand: <c>path(line,column): error CODE: text</c>.
/// </summary>
/// <remarks>
/// The request has one <c>name=value</c> on each line: <c>output</c>, <c>namespace</c> and <c>base</c> once, and <c>feature</c> for each file.
/// A file is used because a name from the project must never become part of a command line.
/// </remarks>
internal static class SuiteCommand
{
    /// <summary>A feature file cannot be read.</summary>
    internal const string InvalidFeature="TALOSSTEP001";

    /// <summary>The files are valid one by one, but not together.</summary>
    internal const string InvalidSuite="TALOSSTEP002";

    /// <summary>The request or one of its values is not valid.</summary>
    internal const string InvalidRequest="TALOSSTEP003";

    /// <summary>A dotted C# name, with an optional <c>global::</c>.</summary>
    private static readonly Regex _name=new(@"\A(global::)?[\p{L}_][\p{L}\p{Nd}_]*(\.[\p{L}_][\p{L}\p{Nd}_]*)*\z",RegexOptions.CultureInvariant);

    /// <summary>The position in a message of the reader, after the file name.</summary>
    private static readonly Regex _position=new(@"\A\((\d+),(\d+)\): ",RegexOptions.CultureInvariant);

    /// <summary>Runs the command.</summary>
    /// <param name="args">The path of the request file and nothing else.</param>
    /// <param name="log">Receives the problems, one on each line.</param>
    /// <returns>0 when the output is up to date, or 2 when a problem was reported. The runtime itself uses 1.</returns>
    internal static int Run(string[] args,TextWriter log)
    {
        if(args.Length!=1 || !File.Exists(args[0]))
        {
            log.WriteLine($"TalosStep.Generator : error {InvalidRequest}: Expected the path of a request file.");
            return 2;
        }
        var request=File.ReadAllLines(args[0]).Select(line=>line.Split('=',2)).Where(pair=>pair.Length==2).ToLookup(pair=>pair[0],pair=>pair[1]);
        string output=request["output"].FirstOrDefault("");
        string suiteNamespace=request["namespace"].FirstOrDefault("");
        string baseType=request["base"].FirstOrDefault("");
        var problems=new List<string>();
        if(output.Length==0) problems.Add($"TalosStep.Generator : error {InvalidRequest}: The output file is missing.");
        if(!_name.IsMatch(suiteNamespace) || suiteNamespace.StartsWith("global::",StringComparison.Ordinal))
            problems.Add($"TalosStep.Generator : error {InvalidRequest}: '{suiteNamespace}' is not a namespace. Set TalosStepSuiteNamespace.");
        if(!_name.IsMatch(baseType))
            problems.Add($"TalosStep.Generator : error {InvalidRequest}: '{baseType}' is not a class name. Set TalosStepSuiteBaseType.");
        string[] features=[..request["feature"]];
        CheckFeatures(features,problems);
        if(problems.Count==0)
        {
            try {SuiteGenerator.WriteIfChanged(output,SuiteGenerator.Generate(features,suiteNamespace,baseType));}
            catch(InvalidDataException failure) {problems.Add($"TalosStep.Generator : error {InvalidSuite}: {failure.Message}");}
        }
        foreach(string problem in problems) log.WriteLine(problem);
        return problems.Count==0 ? 0 : 2;
    }

    /// <summary>Reads every file, so that one build shows the problems of all of them.</summary>
    /// <param name="features">The full paths of the feature files.</param>
    /// <param name="problems">Receives the problems.</param>
    private static void CheckFeatures(string[] features,List<string> problems)
    {
        var owners=new Dictionary<string,Location>(StringComparer.OrdinalIgnoreCase);
        foreach(string file in features.OrderBy(path=>path,StringComparer.Ordinal))
        {
            try
            {
                foreach(var item in FeatureReader.Read(file))
                {
                    var place=item.Example ?? item.Origin;
                    if(owners.TryAdd(item.Id,place)) continue;
                    problems.Add(Describe(file,place.Line,place.Column,InvalidSuite,
                        $"The case ID {item.Id} is already used in {owners[item.Id].File}({owners[item.Id].Line},{owners[item.Id].Column})."));
                }
            }
            catch(FormatException failure)
            {
                // The reader starts every message with the file name and the position. The folder is added so that an editor can open the file.
                string message=failure.Message[Path.GetFileName(file).Length..];
                var position=_position.Match(message);
                problems.Add(Describe(file,int.Parse(position.Groups[1].Value),int.Parse(position.Groups[2].Value),InvalidFeature,
                    message[position.Length..]));
            }
            catch(DecoderFallbackException) {problems.Add(Describe(file,1,1,InvalidFeature,"The file is not valid UTF-8."));}
            catch(IOException) {problems.Add(Describe(file,1,1,InvalidFeature,"The file cannot be read."));}
        }
    }

    /// <summary>Formats one problem. A line break in the text would start a line that MSBuild does not understand.</summary>
    /// <param name="file">The full path of the file.</param>
    /// <param name="line">The line, from 1.</param>
    /// <param name="column">The column, from 1.</param>
    /// <param name="code">The code of the problem.</param>
    /// <param name="text">What is wrong.</param>
    /// <returns>One line of text.</returns>
    private static string Describe(string file,int line,int column,string code,string text) =>
        $"{file}({line},{column}): error {code}: {text.ReplaceLineEndings(" ")}";
}
