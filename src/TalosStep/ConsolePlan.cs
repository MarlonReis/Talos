namespace TalosStep;

public sealed class ConsolePlan
{
    private readonly string _path;
    private string[] _args=[];
    private string? _output,_error;
    private int _exit,_used;
    private int _limit=65536;
    private ApplicationLifecycle _lifecycle=ApplicationLifecycle.Configure().Build();
    internal ConsolePlan(string path)=>_path=path;
    public ConsolePlan Arguments(params string[] arguments){_args=arguments.ToArray();return this;}
    public ConsolePlan WithLifecycle(ApplicationLifecycle lifecycle){_lifecycle=lifecycle;return this;}
    public ConsolePlan ExpectExitCode(int value){_exit=value;return this;}
    public ConsolePlan OutputContains(string value){_output=value;return this;}
    public ConsolePlan ErrorContains(string value){_error=value;return this;}
    public ConsolePlan Limit(int characters){_limit=characters;return this;}
    public async Task<ConsoleResult> RunAsync(CancellationToken cancellationToken=default)
    {
        if(Interlocked.Exchange(ref _used,1)!=0) throw new InvalidOperationException("Plan already consumed.");
        var result=await _lifecycle.RunConsoleAsync(_path,_args,_exit,_limit,cancellationToken).ConfigureAwait(false);
        if((_output!=null && !result.StandardOutput.Contains(_output,StringComparison.Ordinal)) ||
            (_error!=null && !result.StandardError.Contains(_error,StringComparison.Ordinal)))
            throw new InvalidOperationException("Console assertion failed. Check the stream limit and expected text.");
        return result;
    }
}
