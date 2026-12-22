using System.Collections.Immutable;
using System.Text;
using System.Text.RegularExpressions;

namespace TalosStep.Gherkin;

/// <summary>The text of one feature file and the name used in every diagnostic.</summary>
/// <param name="File">The name used in diagnostics.</param>
/// <param name="Text">The whole text of the feature.</param>
public sealed record FeatureSource(string File,string Text)
{
    /// <summary>
    /// Reads a file as strict UTF-8. Invalid bytes fail instead of being replaced. The encoding must declare the byte order mark. Otherwise the reader
    /// detects the mark by itself and continues with a decoder that replaces invalid bytes.
    /// </summary>
    /// <param name="path">The path of the file.</param>
    /// <returns>The text, with the file name without its folder.</returns>
    /// <exception cref="FileNotFoundException">The file does not exist.</exception>
    /// <exception cref="DecoderFallbackException">The file has bytes that are not UTF-8.</exception>
    public static FeatureSource Load(string path) =>
        new(Path.GetFileName(path),System.IO.File.ReadAllText(path,new UTF8Encoding(true,true)));
}

/// <summary>One lexical unit. <see cref="Items"/> holds tag names or table cells. <see cref="Document"/> holds a Doc String.</summary>
/// <param name="Kind">The kind of line.</param>
/// <param name="At">The position of the line.</param>
/// <param name="Keyword">The keyword of a header or step, or an empty text.</param>
/// <param name="Text">The name of a header, the sentence of a step or the free text of a line.</param>
/// <param name="Items">The tag names or the table cells. It is empty for every other kind.</param>
/// <param name="Document">The Doc String, or null for every other kind.</param>
public sealed record Token(TokenKind Kind,Location At,string Keyword,string Text,ImmutableArray<string> Items,DocString? Document)
{
    /// <summary>Creates a token that has no items and no Doc String.</summary>
    /// <param name="kind">The kind of line.</param>
    /// <param name="at">The position of the line.</param>
    /// <param name="keyword">The keyword, if any.</param>
    /// <param name="text">The name, sentence or free text, if any.</param>
    /// <returns>The token.</returns>
    internal static Token Of(TokenKind kind,Location at,string keyword="",string text="") =>
        new(kind,at,keyword,text,[],null);
}

/// <summary>Creates the located errors of every reading stage.</summary>
internal static class Diagnostic
{
    /// <summary>Every parse failure has the same shape: file(line,column): cause.</summary>
    /// <param name="at">The position of the problem.</param>
    /// <param name="message">The cause, as a sentence.</param>
    /// <returns>The exception, for the caller to throw.</returns>
    internal static FormatException At(Location at,string message) => new($"{at.File}({at.Line},{at.Column}): {message}");
}

/// <summary>Splits source text into tokens. The lexer knows keywords and delimiters but nothing about how declarations nest.</summary>
public interface ILexer
{
    /// <summary>Returns the tokens of one file. The last token is always <see cref="TokenKind.EndOfFile"/>.</summary>
    /// <param name="source">The text to split.</param>
    /// <returns>The tokens, in file order.</returns>
    /// <exception cref="FormatException">A tag, a table row, a Doc String or the language directive is malformed.</exception>
    ImmutableArray<Token> Tokenize(FeatureSource source);
}

/// <summary>The default lexer. It reads one line at a time and joins the lines of a Doc String into one token.</summary>
/// <remarks>
/// Blank lines and comments produce no token. In a table cell, <c>\n</c> is a line break, <c>\|</c> is a pipe and <c>\\</c> is a
/// backslash.
/// </remarks>
public sealed class FeatureLexer : ILexer
{
    /// <summary>Matches the language directive, such as <c># language: en</c>.</summary>
    private static readonly Regex _directive=new(@"^#\s*language\s*:(.*)$",RegexOptions.CultureInvariant);
    /// <summary>The language of a file that has no directive.</summary>
    private readonly Dialect _dialect;

    /// <summary>Creates a lexer.</summary>
    /// <param name="dialect">The language of a file that has no directive. Null means <see cref="Dialect.English"/>.</param>
    public FeatureLexer(Dialect? dialect=null) => _dialect=dialect??Dialect.English;

    /// <inheritdoc/>
    public ImmutableArray<Token> Tokenize(FeatureSource source)
    {
        var lines=source.Text.TrimStart('\uFEFF').ReplaceLineEndings("\n").Split('\n');
        var tokens=ImmutableArray.CreateBuilder<Token>();
        var dialect=_dialect;
        // Text always has at least one line, so the loop always sets the position.
        Location at=null!;
        for(int i=0;i<lines.Length;i++)
        {
            string raw=lines[i],text=raw.Trim();
            at=new Location(source.File,i+1,raw.Length-raw.TrimStart().Length+1);
            if(text.Length==0) continue;
            if(text[0]=='#') dialect=ReadComment(text,i,at,dialect);
            else if(text[0]=='@') tokens.Add(Tags(text,at));
            else if(dialect.TryHeader(text,out var kind,out var header,out var name)) tokens.Add(Token.Of(kind,at,header,name));
            else if(dialect.TryStep(text,out var keyword,out var sentence)) tokens.Add(Token.Of(TokenKind.Step,at,keyword,sentence));
            else if(text[0]=='|') tokens.Add(new(TokenKind.Row,at,"","",Cells(text,at),null));
            else if(text.StartsWith("\"\"\"",StringComparison.Ordinal) || text.StartsWith("```",StringComparison.Ordinal))
            {
                var document=ReadDocString(lines,ref i,text,at);
                tokens.Add(new(TokenKind.DocString,at,"","",[],document));
            }
            else tokens.Add(Token.Of(dialect.IsMisplacedStep(text) ? TokenKind.Malformed : TokenKind.Text,at,"",text));
        }
        tokens.Add(Token.Of(TokenKind.EndOfFile,at));
        return tokens.ToImmutable();
    }

    /// <summary>Only a language directive changes lexing. Every other comment is ignored.</summary>
    /// <param name="text">The trimmed comment.</param>
    /// <param name="index">The index of the line, starting at 0.</param>
    /// <param name="at">The position of the line.</param>
    /// <param name="current">The dialect in use.</param>
    /// <returns>The dialect for the rest of the file.</returns>
    private static Dialect ReadComment(string text,int index,Location at,Dialect current)
    {
        var match=_directive.Match(text);
        if(!match.Success) return current;
        string code=match.Groups[1].Value.Trim();
        if(index!=0) throw Diagnostic.At(at,"The language directive must be the first line of the file.");
        return Dialect.Find(code)??throw Diagnostic.At(at,code.Length==0
            ? "The language directive needs a dialect code. Use '# language: en'."
            : $"Unsupported dialect '{code}'. Only 'en' is supported.");
    }

    /// <summary>Splits a line of tags and removes the <c>@</c> of each one.</summary>
    /// <param name="text">The trimmed line.</param>
    /// <param name="at">The position of the line.</param>
    /// <returns>One token with every tag of the line.</returns>
    private static Token Tags(string text,Location at)
    {
        var names=ImmutableArray.CreateBuilder<string>();
        foreach(var tag in text.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries))
        {
            if(tag[0]!='@' || tag.Length==1) throw Diagnostic.At(at,"Invalid tag.");
            names.Add(tag[1..]);
        }
        return new(TokenKind.Tags,at,"","",names.ToImmutable(),null);
    }

    /// <summary>Reads the lines up to the matching fence. The indentation of the opening fence is removed from every line.</summary>
    /// <param name="lines">Every line of the file.</param>
    /// <param name="index">The line of the opening fence. It becomes the line of the closing fence.</param>
    /// <param name="opening">The trimmed opening fence, with its content type.</param>
    /// <param name="at">The position of the opening fence.</param>
    /// <returns>The Doc String.</returns>
    private static DocString ReadDocString(string[] lines,ref int index,string opening,Location at)
    {
        string marker=opening[..3];
        List<string> body=[];
        while(++index<lines.Length && lines[index].Trim()!=marker)
        {
            string content=lines[index];
            int indent=Math.Min(at.Column-1,content.Length-content.TrimStart().Length);
            body.Add(content[indent..].Replace("\\"+marker,marker,StringComparison.Ordinal));
        }
        if(index>=lines.Length) throw Diagnostic.At(at,"Unterminated Doc String.");
        return new(string.Join("\n",body),opening.Length==3 ? null : opening[3..].Trim());
    }

    /// <summary>Splits a table row into trimmed cells and resolves the escapes.</summary>
    /// <param name="row">The trimmed row, starting with a pipe.</param>
    /// <param name="at">The position of the row.</param>
    /// <returns>The cells, in order.</returns>
    private static ImmutableArray<string> Cells(string row,Location at)
    {
        var result=ImmutableArray.CreateBuilder<string>();
        var value=new StringBuilder();
        for(int i=1;i<row.Length;i++)
        {
            char c=row[i];
            if(c=='|')
            {
                result.Add(value.ToString().Trim());
                value.Clear();
            }
            else if(c=='\\' && i+1<row.Length)
            {
                char next=row[++i];
                value.Append(next switch {'n'=>"\n",'|'=>"|",'\\'=>"\\",_=>"\\"+next});
            }
            else value.Append(c);
        }
        // A row that does not end with a pipe always leaves its last character in the buffer.
        if(value.Length!=0 || result.Count==0) throw Diagnostic.At(at,"Incomplete table row.");
        return result.ToImmutable();
    }
}
