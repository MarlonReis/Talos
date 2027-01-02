using System.Text;
using System.Text.RegularExpressions;

namespace TalosStep.Gherkin;

/// <summary>A feature file and the class of the code file next to it.</summary>
/// <param name="Feature">The full path of the feature file.</param>
/// <param name="Namespace">The namespace of the class, or an empty text.</param>
/// <param name="Class">The name of the class.</param>
internal sealed record FeaturePair(string Feature,string Namespace,string Class);

/// <summary>
/// Connects each feature file with its code by name: <c>Discount.feature</c> with the class <c>Discount</c> of <c>Discount.cs</c> in the same
/// folder. The code is only searched for its namespace and its class. It is never run.
/// </summary>
/// <remarks>
/// A project that uses one base class for all the files, or that writes the other half of a generated class, keeps working: those features
/// are not pairs.
/// </remarks>
internal static class FeaturePairs
{
    /// <summary>The base class of a project that did not choose one.</summary>
    internal const string DefaultBase="global::TalosStep.MSTest.FeatureSuite";

    /// <summary>The namespace of a code file.</summary>
    private static readonly Regex _namespace=new(@"^[^\S\r\n]*namespace\s+([\p{L}_][\w.]*)",RegexOptions.CultureInvariant|RegexOptions.Multiline);
    /// <summary>The classes of a code file with their first base type.</summary>
    private static readonly Regex _class=new(@"^[^\S\r\n]*(?:(?:public|internal|sealed|partial)\s+)*class\s+([\p{L}_]\w*)(?:\s*:\s*([\w.:]+))?",
        RegexOptions.CultureInvariant|RegexOptions.Multiline);
    /// <summary>A step method with its sentence as plain text. A text with an escape other than a quotation mark or a backslash does not match.</summary>
    private static readonly Regex _step=new(@"\.(Given|When|Then)(?:EachRow)?\(\s*""((?:[^""\\]|\\[""\\])+)""",RegexOptions.CultureInvariant);
    /// <summary>A quotation mark or a backslash inside a C# text.</summary>
    private static readonly Regex _escape=new(@"\\(.)",RegexOptions.CultureInvariant);

    /// <summary>Finds the pairs of a project and reports the features that have no code.</summary>
    /// <param name="features">The full paths of the feature files.</param>
    /// <param name="baseType">The base class of the features without their own code.</param>
    /// <param name="sources">The files that the project compiles.</param>
    /// <param name="problems">Receives the problems.</param>
    /// <returns>The pairs.</returns>
    internal static IReadOnlyList<FeaturePair> Find(string[] features,string baseType,string[] sources,List<string> problems)
    {
        var pairs=new List<FeaturePair>();
        // Only a feature without a pair needs this, so a project with a pair for every feature reads no other file.
        var halves=new Lazy<HashSet<string>>(()=>[..sources.Where(File.Exists).SelectMany(file=>Classes(File.ReadAllText(file)).Select(found=>found.Name))]);
        foreach(string feature in features.OrderBy(path=>path,StringComparer.Ordinal))
        {
            string code=Path.ChangeExtension(feature,".cs"),name=SuiteGenerator.ClassName(feature);
            string text=File.Exists(code) ? File.ReadAllText(code) : "";
            var match=Classes(text).FirstOrDefault(found=>found.Name==name && found.Base.Length>0);
            var pair=new FeaturePair(feature,_namespace.Match(text).Groups[1].Value,name);
            if(match.Name!=null && match.Base.Split('.',':')[^1]=="FeatureTest") pairs.Add(pair);
            else if(baseType!=DefaultBase || halves.Value.Contains(name+"FeatureTests")) continue;
            // The base can be a class of the project that inherits from FeatureTest. The compiler checks it.
            else if(match.Name!=null) pairs.Add(pair);
            else if(!File.Exists(code))
                problems.Add(SuiteCommand.Describe(feature,1,1,SuiteCommand.MissingCode,
                    $"This feature has no code. Create the file {Path.GetFileName(code)} in the folder {Path.GetDirectoryName(code)} with: public class {name} : FeatureTest"));
            else
                problems.Add(SuiteCommand.Describe(code,1,1,SuiteCommand.MissingClass,
                    $"This file is the code of {Path.GetFileName(feature)}, but it does not have its class. Write: public class {name} : FeatureTest"));
        }
        foreach(var same in pairs.GroupBy(pair=>(pair.Namespace,pair.Class)).Where(group=>group.Count()>1))
            problems.Add(SuiteCommand.Describe(Path.ChangeExtension(same.Last().Feature,".cs"),1,1,SuiteCommand.InvalidSuite,
                $"The class {same.Key.Class} already exists in {Path.ChangeExtension(same.First().Feature,".cs")}. Give each folder its own namespace."));
        return pairs;
    }

    /// <summary>Lists the classes of a code file.</summary>
    /// <param name="text">The content of the file.</param>
    /// <returns>The name and the first base type of each class. The base is empty when there is none.</returns>
    private static IEnumerable<(string Name,string Base)> Classes(string text)=>
        _class.Matches(text).Select(match=>(match.Groups[1].Value,match.Groups[2].Value));

    /// <summary>
    /// Finds the steps of a code file that no sentence of its feature uses. It reads only a sentence written as plain text on the line of its
    /// method. The test reports the same problem for every other way to write it.
    /// </summary>
    /// <param name="pair">A valid pair.</param>
    /// <returns>One warning for each step.</returns>
    internal static IEnumerable<string> Unused(FeaturePair pair)
    {
        string code=Path.ChangeExtension(pair.Feature,".cs");
        var sentences=FeatureReader.Read(pair.Feature).SelectMany(item=>item.Steps).Select(step=>(step.Phase,step.Text)).ToHashSet();
        string[] lines=File.ReadAllLines(code);
        for(int i=0;i<lines.Length;i++)
        {
            if(lines[i].TrimStart().StartsWith("//",StringComparison.Ordinal)) continue;
            foreach(Match step in _step.Matches(lines[i]))
            {
                string phase=step.Groups[1].Value,sentence=_escape.Replace(step.Groups[2].Value,"$1");
                var pattern=StepSentence.Pattern(sentence);
                if(!sentences.Any(written=>written.Phase==phase && pattern.IsMatch(written.Text)))
                    yield return SuiteCommand.Describe(code,i+1,step.Index+1,SuiteCommand.UnusedStep,
                        $"No sentence of {Path.GetFileName(pair.Feature)} uses this step: {phase} {sentence}. Remove the step or correct its sentence.");
            }
        }
    }

    /// <summary>
    /// Creates the test classes of the pairs. Each class holds the text of its feature, so the test program needs no copy of the file and two
    /// folders can use the same file name.
    /// </summary>
    /// <param name="pairs">The pairs.</param>
    /// <returns>C# source with one class for each feature and one test method for each case.</returns>
    /// <exception cref="InvalidDataException">Two cases of a feature produce the same method.</exception>
    internal static string Generate(IReadOnlyList<FeaturePair> pairs)
    {
        var text=new StringBuilder("// <auto-generated/>\n#nullable enable\nusing Microsoft.VisualStudio.TestTools.UnitTesting;\n");
        foreach(var pair in pairs)
        {
            string name=SuiteGenerator.Literal(Path.GetFileName(pair.Feature));
            string code="global::"+(pair.Namespace.Length==0 ? "" : pair.Namespace+".")+pair.Class;
            // The features share one desktop, so they never run at the same time.
            text.Append(pair.Namespace.Length==0 ? "" : $"namespace {pair.Namespace}\n{{\n").Append("[TestClass]\n[DoNotParallelize]\npublic sealed class ")
                .Append(pair.Class).Append("FeatureTests\n{\n    public TestContext TestContext { get; set; } = null!;\n    private const string _feature = ")
                .Append(SuiteGenerator.Literal(FeatureSource.Load(pair.Feature).Text)).Append(";\n");
            var methods=new HashSet<string>(StringComparer.Ordinal);
            foreach(var item in FeatureReader.Read(pair.Feature))
            {
                string method=SuiteGenerator.Method(item,methods);
                SuiteGenerator.Describe(text,item);
                text.Append("    public global::System.Threading.Tasks.Task ").Append(method).Append("() => global::TalosStep.MSTest.FeatureTest.RunAsync<")
                    .Append(code).Append(">(TestContext, ").Append(name).Append(", _feature, ").Append(SuiteGenerator.Literal(item.Id)).Append(");\n");
            }
            text.Append(pair.Namespace.Length==0 ? "}\n" : "}\n}\n");
        }
        return text.ToString();
    }
}
