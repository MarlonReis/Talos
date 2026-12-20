using System.Collections.Immutable;
using System.Text.RegularExpressions;

namespace TalosStep.Gherkin;

/// <summary>The kind of one lexical token. Each physical line becomes at most one token.</summary>
public enum TokenKind
{
    Tags,
    Feature,
    Rule,
    Background,
    Scenario,
    Outline,
    Examples,
    Step,
    Row,
    DocString,
    /// <summary>Free text that may describe the declaration above it.</summary>
    Text,
    /// <summary>A line that starts with a step keyword but is not a step, such as <c>Given: x</c>. It is never a description.</summary>
    Malformed,
    EndOfFile
}

/// <summary>The keywords of one Gherkin language. The lexer asks the dialect, so a keyword table is the only thing a language adds.</summary>
public sealed class Dialect
{
    private static readonly ImmutableArray<string> _words=["Given","When","Then","And","But"];
    private static readonly ImmutableArray<string> _continuations=["And","But","*"];

    // Without a match both groups are empty, and no keyword is empty.
    private static readonly Regex _header=new(@"^([^:]+):(.*)$",RegexOptions.CultureInvariant);

    private readonly ImmutableDictionary<string,TokenKind> _headers;
    private readonly Regex _step;
    private readonly Regex _misplaced;

    private Dialect(string code,ImmutableDictionary<string,TokenKind> headers)
    {
        Code=code;
        _headers=headers;
        _step=new(@"^("+Alternatives(_words.Append("*"))+@")\s+(.+)$",RegexOptions.CultureInvariant);
        _misplaced=new(@"^("+Alternatives(_words)+@")(:|$)",RegexOptions.CultureInvariant);
    }

    private static string Alternatives(IEnumerable<string> words) => string.Join("|",words.Select(Regex.Escape));

    public string Code {get;}

    /// <summary>The only supported dialect.</summary>
    public static Dialect English {get;}=new("en",new Dictionary<string,TokenKind>
    {
        ["Feature"]=TokenKind.Feature,["Business Need"]=TokenKind.Feature,["Ability"]=TokenKind.Feature,
        ["Rule"]=TokenKind.Rule,
        ["Background"]=TokenKind.Background,
        ["Example"]=TokenKind.Scenario,["Scenario"]=TokenKind.Scenario,
        ["Scenario Outline"]=TokenKind.Outline,["Scenario Template"]=TokenKind.Outline,
        ["Examples"]=TokenKind.Examples,["Scenarios"]=TokenKind.Examples
    }.ToImmutableDictionary());

    /// <summary>Returns the dialect for a language code, or null when the code is not supported.</summary>
    public static Dialect? Find(string code) => code==English.Code ? English : null;

    /// <summary>True for the keywords that continue the phase of the step before them.</summary>
    internal static bool Continues(string keyword) => _continuations.Contains(keyword);

    /// <summary>A header is a known keyword directly followed by a colon. A step that merely contains a colon is not a header.</summary>
    internal bool TryHeader(string text,out TokenKind kind,out string keyword,out string name)
    {
        var match=_header.Match(text);
        keyword=match.Groups[1].Value;
        name=match.Groups[2].Value.Trim();
        return _headers.TryGetValue(keyword,out kind);
    }

    internal bool TryStep(string text,out string keyword,out string sentence)
    {
        var match=_step.Match(text);
        keyword=match.Groups[1].Value;
        sentence=match.Groups[2].Value;
        return match.Success;
    }

    internal bool IsMisplacedStep(string text) => _misplaced.IsMatch(text);
}
