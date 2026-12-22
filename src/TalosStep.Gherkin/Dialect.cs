using System.Collections.Immutable;
using System.Text.RegularExpressions;

namespace TalosStep.Gherkin;

/// <summary>The kind of one lexical token. Each physical line becomes at most one token.</summary>
public enum TokenKind
{
    /// <summary>A line of tags, such as <c>@Smoke @XML-001</c>.</summary>
    Tags,
    /// <summary>The header of the feature.</summary>
    Feature,
    /// <summary>The header of a rule.</summary>
    Rule,
    /// <summary>The header of a background.</summary>
    Background,
    /// <summary>The header of a plain scenario.</summary>
    Scenario,
    /// <summary>The header of a scenario outline.</summary>
    Outline,
    /// <summary>The header of an examples block.</summary>
    Examples,
    /// <summary>A step with its keyword and its sentence.</summary>
    Step,
    /// <summary>A table row, of a step or of an examples block.</summary>
    Row,
    /// <summary>A whole Doc String, from its opening fence to its closing fence.</summary>
    DocString,
    /// <summary>Free text that may describe the declaration above it.</summary>
    Text,
    /// <summary>A line that starts with a step keyword but is not a step, such as <c>Given: x</c>. It is never a description.</summary>
    Malformed,
    /// <summary>The end of the text. It is always the last token.</summary>
    EndOfFile
}

/// <summary>The keywords of one Gherkin language. The lexer asks the dialect, so a keyword table is the only thing a language adds.</summary>
/// <remarks><b>Tip:</b> Only English is supported. The first line <c># language: en</c> is optional and makes that explicit.</remarks>
public sealed class Dialect
{
    /// <summary>The words that start a step.</summary>
    private static readonly ImmutableArray<string> _words=["Given","When","Then","And","But"];
    /// <summary>The keywords that continue the phase of the step before them.</summary>
    private static readonly ImmutableArray<string> _continuations=["And","But","*"];

    // Without a match both groups are empty, and no keyword is empty.
    /// <summary>Splits a line at its first colon into keyword and name.</summary>
    private static readonly Regex _header=new(@"^([^:]+):(.*)$",RegexOptions.CultureInvariant);

    /// <summary>The kind of declaration behind each header keyword.</summary>
    private readonly ImmutableDictionary<string,TokenKind> _headers;
    /// <summary>Matches a step: a keyword, white space and a sentence.</summary>
    private readonly Regex _step;
    /// <summary>Matches a step keyword followed by a colon or by nothing.</summary>
    private readonly Regex _misplaced;

    /// <summary>Creates a language and compiles its patterns.</summary>
    /// <param name="code">The language code, for example <c>en</c>.</param>
    /// <param name="headers">The kind of declaration behind each header keyword.</param>
    private Dialect(string code,ImmutableDictionary<string,TokenKind> headers)
    {
        Code=code;
        _headers=headers;
        _step=new(@"^("+Alternatives(_words.Append("*"))+@")\s+(.+)$",RegexOptions.CultureInvariant);
        _misplaced=new(@"^("+Alternatives(_words)+@")(:|$)",RegexOptions.CultureInvariant);
    }

    /// <summary>Joins words into one alternation of a regular expression.</summary>
    /// <param name="words">The words, compared literally.</param>
    /// <returns>The alternation, without parentheses.</returns>
    private static string Alternatives(IEnumerable<string> words) => string.Join("|",words.Select(Regex.Escape));

    /// <summary>The language code of this dialect, for example <c>en</c>.</summary>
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

    /// <summary>Finds the dialect of a language code.</summary>
    /// <param name="code">The code after <c># language:</c>. Letter case counts.</param>
    /// <returns>The dialect, or null when the code is not supported.</returns>
    public static Dialect? Find(string code) => code==English.Code ? English : null;

    /// <summary>True for the keywords that continue the phase of the step before them.</summary>
    /// <param name="keyword">The keyword of a step.</param>
    /// <returns>True for <c>And</c>, <c>But</c> and <c>*</c>.</returns>
    internal static bool Continues(string keyword) => _continuations.Contains(keyword);

    /// <summary>A header is a known keyword directly followed by a colon. A step that merely contains a colon is not a header.</summary>
    /// <param name="text">One trimmed line.</param>
    /// <param name="kind">The kind of declaration, when the line is a header.</param>
    /// <param name="keyword">The text before the first colon.</param>
    /// <param name="name">The trimmed text after the first colon.</param>
    /// <returns>True when the line is a header.</returns>
    internal bool TryHeader(string text,out TokenKind kind,out string keyword,out string name)
    {
        var match=_header.Match(text);
        keyword=match.Groups[1].Value;
        name=match.Groups[2].Value.Trim();
        return _headers.TryGetValue(keyword,out kind);
    }

    /// <summary>Splits a step into its keyword and its sentence.</summary>
    /// <param name="text">One trimmed line.</param>
    /// <param name="keyword">The keyword, or an empty text.</param>
    /// <param name="sentence">The sentence, or an empty text.</param>
    /// <returns>True when the line is a step.</returns>
    internal bool TryStep(string text,out string keyword,out string sentence)
    {
        var match=_step.Match(text);
        keyword=match.Groups[1].Value;
        sentence=match.Groups[2].Value;
        return match.Success;
    }

    /// <summary>Finds a line that starts with a step keyword but is not a step, such as <c>Given:</c>.</summary>
    /// <param name="text">One trimmed line.</param>
    /// <returns>True when the line is a mistake and not a description.</returns>
    internal bool IsMisplacedStep(string text) => _misplaced.IsMatch(text);
}
