using System.Diagnostics;
using System.Text;

namespace TalosStep.Lifecycle;

/// <summary>What a console application returned.</summary>
/// <param name="ExitCode">The exit code of the process.</param>
/// <param name="StandardOutput">The text of the standard output, up to the character limit.</param>
/// <param name="StandardError">The text of the standard error, up to the character limit.</param>
/// <param name="Truncated">True when at least one stream was longer than the limit.</param>
/// <remarks><b>Tip:</b> Check <see cref="Truncated"/> before you conclude that a text is missing from the output.</remarks>
public sealed record ConsoleResult(int ExitCode,string StandardOutput,string StandardError,bool Truncated);

/// <summary>Reads both streams of a console application at the same time, so that a full pipe can never block it.</summary>
internal sealed class ConsoleCapture
{
    /// <summary>The number of characters kept from each stream.</summary>
    private readonly int _limit;
    /// <summary>The exit code that means success.</summary>
    public int ExpectedExitCode {get;}

    /// <summary>The result, or null until <see cref="ReadAsync"/> ends.</summary>
    public ConsoleResult? Result {get;private set;}

    /// <summary>Creates a capture for one run.</summary>
    /// <param name="expectedExitCode">The exit code that means success.</param>
    /// <param name="limit">The number of characters kept from each stream, from 1 to 16777216.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="limit"/> is out of range.</exception>
    public ConsoleCapture(int expectedExitCode,int limit)
    {
        ExpectedExitCode=expectedExitCode;
        _limit=limit is >0 and <=16777216 ? limit : throw new ArgumentOutOfRangeException(nameof(limit));
    }

    /// <summary>Reads both streams to their end, waits for the exit and stores the result.</summary>
    /// <param name="process">A process with both outputs redirected.</param>
    /// <param name="token">Stops the reading.</param>
    /// <returns>A task that ends when <see cref="Result"/> is set.</returns>
    public async Task ReadAsync(Process process,CancellationToken token)
    {
        var output=DrainAsync(process.StandardOutput,token);
        var error=DrainAsync(process.StandardError,token);
        await Task.WhenAll(output,error,process.WaitForExitAsync(token)).ConfigureAwait(false);
        // Both reads are complete here, so their results are read without another wait.
        var (stdout,stderr)=(output.Result,error.Result);
        Result=new(process.ExitCode,stdout.Text,stderr.Text,stdout.Truncated || stderr.Truncated);
    }

    /// <summary>Reads a whole stream but keeps only the first characters.</summary>
    /// <param name="stream">The stream to read.</param>
    /// <param name="token">Stops the reading.</param>
    /// <returns>The text that was kept, and whether some of it was thrown away.</returns>
    private async Task<(string Text,bool Truncated)> DrainAsync(StreamReader stream,CancellationToken token)
    {
        var buffer=new char[4096];
        var text=new StringBuilder();
        bool truncated=false;
        int n;
        while((n=await stream.ReadAsync(buffer.AsMemory(),token).ConfigureAwait(false))!=0)
        {
            int take=Math.Min(_limit-text.Length,n);
            text.Append(buffer,0,take);
            truncated|=take<n;
        }
        return (text.ToString(),truncated);
    }
}
