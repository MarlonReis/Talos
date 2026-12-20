using System.Diagnostics;
using System.Text;

namespace TalosStep.Lifecycle;

public sealed record ConsoleResult(int ExitCode,string StandardOutput,string StandardError,bool Truncated);

internal sealed class ConsoleCapture
{
    private readonly int _limit;
    public int ExpectedExitCode {get;}
    public ConsoleResult? Result {get;private set;}
    public ConsoleCapture(int expectedExitCode,int limit)
    {
        ExpectedExitCode=expectedExitCode;
        _limit=limit is >0 and <=16777216 ? limit : throw new ArgumentOutOfRangeException(nameof(limit));
    }
    public async Task ReadAsync(Process process,CancellationToken token)
    {
        var output=DrainAsync(process.StandardOutput,token);
        var error=DrainAsync(process.StandardError,token);
        await Task.WhenAll(output,error,process.WaitForExitAsync(token)).ConfigureAwait(false);
        // Both reads are complete here, so their results are read without another wait.
        var (stdout,stderr)=(output.Result,error.Result);
        Result=new(process.ExitCode,stdout.Text,stderr.Text,stdout.Truncated || stderr.Truncated);
    }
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
