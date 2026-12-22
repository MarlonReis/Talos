namespace TalosStep;

/// <summary>Runs a console application once and checks its exit code and its output. Create it with <see cref="Talos.Console"/>.</summary>
/// <remarks>
/// <para>The exit code must be 0 unless <see cref="ExpectExitCode"/> says otherwise. The file is checked when the plan runs.</para>
/// <para><b>Tip:</b> Check a short text that is always the same. Dates, paths and translated messages make a test fragile.</para>
/// </remarks>
/// <example>
/// Check a tool that validates files.
/// <code language="csharp">
/// var result = await Talos.Console(@"C:\QA\Validator.exe")
///     .Arguments("--file", @"C:\QA\valid.xml")
///     .ExpectExitCode(0)
///     .OutputContains("Accepted")
///     .RunAsync();
/// </code>
/// </example>
public sealed class ConsolePlan
{
    /// <summary>The path of the application.</summary>
    private readonly string _path;
    /// <summary>The arguments, one for each value.</summary>
    private string[] _args=[];
    /// <summary>The texts expected in each stream, or null when a stream is not checked.</summary>
    private string? _output,_error;
    /// <summary>The expected exit code, and 1 after the plan was used.</summary>
    private int _exit,_used;
    /// <summary>The number of characters kept from each stream.</summary>
    private int _limit=65536;
    /// <summary>The plan that runs around the application.</summary>
    private ApplicationLifecycle _lifecycle=ApplicationLifecycle.Configure().Build();

    /// <summary>Creates a plan for one application.</summary>
    /// <param name="path">The absolute path of the application.</param>
    internal ConsolePlan(string path)=>_path=path;

    /// <summary>Sets the arguments. A second call replaces the first.</summary>
    /// <param name="arguments">The arguments, one for each value. Do not add quotation marks.</param>
    /// <returns>This plan, so calls can be chained.</returns>
    public ConsolePlan Arguments(params string[] arguments){_args=arguments.ToArray();return this;}

    /// <summary>Runs the application inside a lifecycle, with its setup, teardown and time limits.</summary>
    /// <param name="lifecycle">The lifecycle to use. The default one has no steps and allows 120 seconds.</param>
    /// <returns>This plan, so calls can be chained.</returns>
    public ConsolePlan WithLifecycle(ApplicationLifecycle lifecycle){_lifecycle=lifecycle;return this;}

    /// <summary>Sets the exit code that means success. The default is 0.</summary>
    /// <param name="value">The expected code.</param>
    /// <returns>This plan, so calls can be chained.</returns>
    /// <example>
    /// Check that a wrong file is refused.
    /// <code language="csharp">
    /// await Talos.Console(@"C:\QA\Validator.exe").Arguments("missing.xml").ExpectExitCode(2).RunAsync();
    /// </code>
    /// </example>
    public ConsolePlan ExpectExitCode(int value){_exit=value;return this;}

    /// <summary>Expects a text in the standard output. Letter case counts. A second call replaces the first.</summary>
    /// <param name="value">The text to find.</param>
    /// <returns>This plan, so calls can be chained.</returns>
    /// <remarks><b>Tip:</b> To check several texts, read <see cref="ConsoleResult.StandardOutput"/> in the result.</remarks>
    public ConsolePlan OutputContains(string value){_output=value;return this;}

    /// <summary>Expects a text in the standard error. Letter case counts. A second call replaces the first.</summary>
    /// <param name="value">The text to find.</param>
    /// <returns>This plan, so calls can be chained.</returns>
    public ConsolePlan ErrorContains(string value){_error=value;return this;}

    /// <summary>Sets how much output is kept. A text after the limit is not found.</summary>
    /// <param name="characters">
    /// The number of characters for each stream, from 1 to 16777216. The default is 65536. The value is checked when the plan runs.
    /// </param>
    /// <returns>This plan, so calls can be chained.</returns>
    public ConsolePlan Limit(int characters){_limit=characters;return this;}

    /// <summary>Runs the application and checks the result. A plan runs only once.</summary>
    /// <param name="cancellationToken">Cancels the run and closes the application.</param>
    /// <returns>The exit code and the output.</returns>
    /// <exception cref="InvalidOperationException">The plan was already used, the exit code is different, or an expected text is missing.</exception>
    /// <exception cref="ArgumentException">The path is not an absolute <c>.exe</c> path, or an argument or the limit is invalid.</exception>
    /// <exception cref="FileNotFoundException">The application does not exist.</exception>
    /// <exception cref="TimeoutException">A time limit of the lifecycle ran out.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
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
