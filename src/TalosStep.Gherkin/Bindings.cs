using System.Collections.Immutable;
using System.Text.RegularExpressions;

namespace TalosStep.Gherkin;

/// <summary>One step of a case together with the callback that was chosen for it.</summary>
/// <typeparam name="T">The context that every callback receives.</typeparam>
/// <param name="Step">The step of the feature file.</param>
/// <param name="Run">The callback. Its argument was already converted.</param>
public sealed record BoundStep<T>(Step Step,Func<T,CancellationToken,Task> Run);

/// <summary>Runs bound steps in order. Resolution is finished before the first step runs, so this stage never looks at step text.</summary>
/// <typeparam name="T">The context that every callback receives.</typeparam>
/// <param name="steps">The bound steps, in order.</param>
public sealed class StepExecution<T>(ImmutableArray<BoundStep<T>> steps)
{
    /// <summary>The steps in the order they run.</summary>
    public ImmutableArray<BoundStep<T>> Steps {get;}=steps;

    /// <summary>Runs the callbacks one after another. The first exception stops the case and is thrown unchanged.</summary>
    /// <param name="context">The object that the steps share, for example the plan they add commands to.</param>
    /// <param name="token">Checked before each step and passed to every callback.</param>
    /// <returns>A task that ends after the last step.</returns>
    /// <exception cref="OperationCanceledException"><paramref name="token"/> was cancelled.</exception>
    public async Task RunAsync(T context,CancellationToken token)
    {
        foreach(var bound in Steps)
        {
            token.ThrowIfCancellationRequested();
            await bound.Run(context,token).ConfigureAwait(false);
        }
    }
}

/// <summary>The only thing a test runner needs from a step registry: turn a case into something that can run.</summary>
/// <typeparam name="T">The context that the steps share.</typeparam>
public interface IStepBinder<T>
{
    /// <summary>Finds the definition of every step of a case. No callback runs.</summary>
    /// <param name="item">The case to bind.</param>
    /// <returns>The case, ready to run.</returns>
    /// <exception cref="FormatException">
    /// A step has no definition, has more than one, or has an argument that could not be converted. The message starts with
    /// <c>file(line,column)</c>.
    /// </exception>
    StepExecution<T> Bind(ScenarioCase item);
}

/// <summary>
/// A registry of step definitions. Each definition is a sentence or pattern, an explicit conversion of the match into a typed
/// argument, and an asynchronous callback. Step text is only ever matched against these patterns. It is never compiled or run.
/// </summary>
/// <typeparam name="T">The context that the steps share. A new object for each case keeps the cases independent.</typeparam>
/// <remarks>
/// <para>From a case to a run:</para>
/// <code language="text">
/// ScenarioCase --> Bind --> every step has exactly one match --> StepExecution --> RunAsync
///                    \----> none, several or a bad argument --> FormatException with file(line,column)
/// </code>
/// <para>
/// <b>Tip:</b> Keep definitions short and let them add commands to a plan. The feature file says what happens and the definition says
/// how.
/// </para>
/// </remarks>
/// <example>
/// Define two steps and run every case of a feature.
/// <code language="csharp">
/// var steps = new Bindings&lt;List&lt;string>>()
///     .Define("I open the form", (log, step) => log.Add("open"))
///     .Define(@"I type ""(.+)""", (match, step) => match.Groups[1].Value, (log, text, token) =>
///     {
///         log.Add(text);
///         return Task.CompletedTask;
///     });
///
/// foreach (var item in FeatureReader.Read("Registration.feature"))
///     await steps.Bind(item).RunAsync(new List&lt;string>(), CancellationToken.None);
/// </code>
/// </example>
public sealed class Bindings<T> : IStepBinder<T>
{
    /// <summary>The definitions: the pattern to match and the function that turns a match into a callback.</summary>
    private readonly List<(Regex Pattern,Func<Match,Step,Func<T,CancellationToken,Task>> Bind)> _entries=[];

    /// <summary>Adds a step for one exact sentence with a synchronous callback.</summary>
    /// <param name="sentence">
    /// The whole text of the step without its keyword. It is compared literally, so characters such as <c>.</c> and <c>(</c> have no
    /// special meaning.
    /// </param>
    /// <param name="execute">Receives the context and the step, with its table and Doc String.</param>
    /// <returns>This registry, so calls can be chained.</returns>
    /// <example>
    /// Read a table that belongs to the step.
    /// <code language="csharp">
    /// var steps = new Bindings&lt;List&lt;string>>().Define("the following users exist", (names, step) =>
    /// {
    ///     foreach (var row in step.Table.Skip(1))   // the first row holds the column names
    ///         names.Add(row[0]);
    /// });
    /// </code>
    /// </example>
    public Bindings<T> Define(string sentence,Action<T,Step> execute) =>
        DefineAsync(sentence,(context,step,_)=>
        {
            execute(context,step);
            return Task.CompletedTask;
        });

    /// <summary>Adds a step for one exact sentence with an asynchronous callback.</summary>
    /// <param name="sentence">The whole text of the step without its keyword. It is compared literally.</param>
    /// <param name="execute">Receives the context, the step and the token of the run.</param>
    /// <returns>This registry, so calls can be chained.</returns>
    /// <example>
    /// Read a file while the step runs.
    /// <code language="csharp">
    /// var steps = new Bindings&lt;List&lt;string>>().DefineAsync("the settings are loaded", async (lines, step, token) =>
    ///     lines.AddRange(await File.ReadAllLinesAsync("settings.txt", token)));
    /// </code>
    /// </example>
    public Bindings<T> DefineAsync(string sentence,Func<T,Step,CancellationToken,Task> execute) =>
        Define(Regex.Escape(sentence),(_,step)=>step,execute);

    /// <summary>Adds a step for a pattern and converts what it captured into a typed argument.</summary>
    /// <typeparam name="TArgument">The type that the callback receives.</typeparam>
    /// <param name="pattern">
    /// A regular expression. It must match the whole sentence, so <c>^</c> and <c>$</c> are not needed. A match has 250 ms to finish.
    /// </param>
    /// <param name="convert">
    /// Turns the match and the step into the argument. It runs while the case is bound, before any step. An exception becomes a located
    /// <see cref="FormatException"/>.
    /// </param>
    /// <param name="execute">Receives the context, the argument and the token of the run.</param>
    /// <returns>This registry, so calls can be chained.</returns>
    /// <exception cref="ArgumentException"><paramref name="pattern"/> is not a valid regular expression.</exception>
    /// <remarks>
    /// <b>Tip:</b> Validate values in <paramref name="convert"/>. A mistake in the feature file is then reported before the application
    /// opens.
    /// </remarks>
    /// <example>
    /// Convert a number.
    /// <code language="csharp">
    /// var totals = new Bindings&lt;List&lt;int>>().Define(@"I add (\d+) items",
    ///     (match, step) => int.Parse(match.Groups[1].Value),
    ///     (list, count, token) =>
    ///     {
    ///         list.Add(count);
    ///         return Task.CompletedTask;
    ///     });
    /// </code>
    /// </example>
    public Bindings<T> Define<TArgument>(string pattern,Func<Match,Step,TArgument> convert,
        Func<T,TArgument,CancellationToken,Task> execute)
    {
        var regex=new Regex(@"\A(?:"+pattern+@")\z",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(250));
        _entries.Add((regex,(match,step)=>
        {
            var argument=convert(match,step);
            return (context,token)=>execute(context,argument,token);
        }));
        return this;
    }

    /// <inheritdoc/>
    /// <exception cref="RegexMatchTimeoutException">A pattern needed more than 250 ms for a sentence.</exception>
    public StepExecution<T> Bind(ScenarioCase item)
    {
        var bound=ImmutableArray.CreateBuilder<BoundStep<T>>();
        foreach(var step in item.Steps)
        {
            var matches=_entries.Select(e=>(Match:e.Pattern.Match(step.Text),e.Bind)).Where(x=>x.Match.Success).ToArray();
            var place=$"{step.Origin.File}({step.Origin.Line},{step.Origin.Column})";
            if(matches.Length!=1) throw new FormatException(place+(matches.Length==0 ? ": Undefined step." : ": Ambiguous step."));
            try {bound.Add(new(step,matches[0].Bind(matches[0].Match,step)));}
            catch(Exception ex) {throw new FormatException(place+": Invalid step argument.",ex);}
        }
        return new(bound.ToImmutable());
    }

    /// <summary>
    /// Binds a case and returns it as one function. It is a shortcut for <see cref="Bind"/> followed by <see
    /// cref="StepExecution{T}.RunAsync"/>.
    /// </summary>
    /// <param name="item">The case to bind.</param>
    /// <returns>A function that runs the case with a context and a token.</returns>
    /// <exception cref="FormatException">A step has no definition, has more than one, or has an argument that could not be converted.</exception>
    /// <exception cref="RegexMatchTimeoutException">A pattern needed more than 250 ms for a sentence.</exception>
    public Func<T,CancellationToken,Task> Resolve(ScenarioCase item) => Bind(item).RunAsync;
}
