using System.Collections.Immutable;
using System.Text;
using System.Text.RegularExpressions;

namespace TalosStep.Gherkin;

/// <summary>The text of one feature file and the name used in every diagnostic.</summary>
public sealed record FeatureSource(string File,string Text)
{
    /// <summary>
    /// Reads a file as strict UTF-8. Invalid bytes fail instead of being replaced. The encoding must declare the byte order mark. Otherwise the reader
    /// detects the mark by itself and continues with a decoder that replaces invalid bytes.
    /// </summary>
    public static FeatureSource Load(string path) =>
        new(Path.GetFileName(path),System.IO.File.ReadAllText(path,new UTF8Encoding(true,true)));
}

/// <summary>One lexical unit. <see cref="Items"/> holds tag names or table cells. <see cref="Document"/> holds a Doc String.</summary>
public sealed record Token(TokenKind Kind,Location At,string Keyword,string Text,ImmutableArray<string> Items,DocString? Document)
{
    internal static Token Of(TokenKind kind,Location at,string keyword="",string text="") =>
        new(kind,at,keyword,text,[],null);
}

internal static class Diagnostic
{
    /// <summary>Every parse failure has the same shape: file(line,column): cause.</summary>
    internal static FormatException At(Location at,string message) => new($"{at.File}({at.Line},{at.Column}): {message}");
}

/// <summary>Splits source text into tokens. The lexer knows keywords and delimiters but nothing about how declarations nest.</summary>
public interface ILexer
{
    /// <summary>Returns the tokens of one file. The last token is always <see cref="TokenKind.EndOfFile"/>.</summary>
    ImmutableArray<Token> Tokenize(FeatureSource source);
}

public sealed class FeatureLexer : ILexer
{
    private static readonly Regex _directive=new(@"^#\s*language\s*:(.*)$",RegexOptions.CultureInvariant);
    private readonly Dialect _dialect;

    public FeatureLexer(Dialect? dialect=null) => _dialect=dialect??Dialect.English;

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
