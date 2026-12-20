using System.Collections.Immutable;
using System.Text.RegularExpressions;

namespace TalosStep.Gherkin;

/// <summary>One step of a case together with the callback that was chosen for it.</summary>
public sealed record BoundStep<T>(Step Step,Func<T,CancellationToken,Task> Run);

/// <summary>Runs bound steps in order. Resolution is finished before the first step runs, so this stage never looks at step text.</summary>
public sealed class StepExecution<T>(ImmutableArray<BoundStep<T>> steps)
{
    public ImmutableArray<BoundStep<T>> Steps {get;}=steps;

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
public interface IStepBinder<T>
{
    /// <summary>Throws a located <see cref="FormatException"/> if any step has no definition, more than one, or an invalid argument.</summary>
    StepExecution<T> Bind(ScenarioCase item);
}

/// <summary>
/// A registry of step definitions. Each definition is a sentence or pattern, an explicit conversion of the match into a typed
/// argument, and an asynchronous callback. Step text is only ever matched against these patterns. It is never compiled or run.
/// </summary>
public sealed class Bindings<T> : IStepBinder<T>
{
    private readonly List<(Regex Pattern,Func<Match,Step,Func<T,CancellationToken,Task>> Bind)> _entries=[];

    public Bindings<T> Define(string sentence,Action<T,Step> execute) =>
        DefineAsync(sentence,(context,step,_)=>
        {
            execute(context,step);
            return Task.CompletedTask;
        });

    public Bindings<T> DefineAsync(string sentence,Func<T,Step,CancellationToken,Task> execute) =>
        Define(Regex.Escape(sentence),(_,step)=>step,execute);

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

    public Func<T,CancellationToken,Task> Resolve(ScenarioCase item) => Bind(item).RunAsync;
}
