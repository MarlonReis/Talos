using System.Globalization;

namespace TalosStep;

public interface IActions<T>
{
    T Fill(string selector,string text);
    T Click(string selector);
    T Select(string selector,string item);
    T SetChecked(string selector,bool value=true);
    T Scroll(string selector,int verticalPercent);
    T Within(string panel,Action<IUiActions> action);
    T InDialog(string title,Action<IUiActions> action);
    T CaptureScreenshot(string name);
}
public interface IChecks<T>
{
    T ShouldDisplay(string selector);
    T ShouldNotDisplay(string selector);
    T ShouldHaveValue(string selector,string expected);
    T ShouldBeEnabled(string selector);
}
public interface IUiActions : IActions<IUiActions> { }
public interface IAssertions : IChecks<IAssertions> { }
public interface IExecutable
{
    Task<RunResult> RunAsync(CancellationToken cancellationToken=default);
    Task<RunResult> TryRunAsync(CancellationToken cancellationToken=default);
}
public interface IDirect : IActions<IDirect>,IChecks<IDirect>,IExecutable { }
public interface IScenarioStart
{
    IGiven Given(string text,Action<IUiActions> step);
}
public interface IGiven
{
    IGiven And(string text,Action<IUiActions> step);
    IGiven But(string text,Action<IUiActions> step);
    IWhen When(string text,Action<IUiActions> step);
}
public interface IWhen
{
    IWhen And(string text,Action<IUiActions> step);
    IWhen But(string text,Action<IUiActions> step);
    IThen Then(string text,Action<IAssertions> step);
}
public interface IThen : IExecutable
{
    IThen And(string text,Action<IAssertions> step);
    IThen But(string text,Action<IAssertions> step);
}

internal sealed class Plan(AttemptId id,IPlanExecutor executor)
{
    private readonly List<Command> _commands=[];
    private int _started;
    public void Add(Command command)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Selector);
        lock (_commands)
        {
            if (_started!=0) throw new InvalidOperationException("Plan already consumed.");
            _commands.Add(command);
        }
    }
    public async Task<RunResult> RunAsync(bool strict,CancellationToken token)
    {
        Command[] snapshot;
        lock (_commands)
        {
            if (_commands.Count==0 || Interlocked.Exchange(ref _started,1)!=0)
                throw new InvalidOperationException("The plan is empty or already consumed.");
            snapshot=_commands.ToArray();
        }
        var result=await executor.ExecuteAsync(id,snapshot,token).ConfigureAwait(false);
        return strict ? result.EnsureSuccess() : result;
    }
}
internal abstract class Commands<T>(Plan plan,StepOrigin source,Scope[] parents) : IActions<T>,IChecks<T>
{
    private T Add(Operation op,string selector,string? argument=null)
    {
        plan.Add(new(op,selector,argument,parents,source));
        return (T)(object)this;
    }
    private T Group(string selector,bool dialog,Action<IUiActions> action)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(selector);
        action(new Actions(plan,source,[..parents,new Scope(selector,dialog)]));
        return (T)(object)this;
    }
    public T Fill(string selector,string text)=>Add(Operation.Fill,selector,text);
    public T Click(string selector)=>Add(Operation.Click,selector);
    public T Select(string selector,string item)=>Add(Operation.Select,selector,item);
    public T SetChecked(string selector,bool value)=>Add(Operation.SetChecked,selector,value.ToString());
    public T Scroll(string selector,int verticalPercent)=>verticalPercent is >=0 and <=100
        ? Add(Operation.Scroll,selector,verticalPercent.ToString(CultureInfo.InvariantCulture)) : throw new ArgumentOutOfRangeException(nameof(verticalPercent));
    public T Within(string panel,Action<IUiActions> action)=>Group(panel,false,action);
    public T InDialog(string title,Action<IUiActions> action)=>Group(title,true,action);
    public T CaptureScreenshot(string name)=>Add(Operation.Screenshot,AttemptId.Validate(name));
    public T ShouldDisplay(string selector)=>Add(Operation.Display,selector);
    public T ShouldNotDisplay(string selector)=>Add(Operation.Missing,selector);
    public T ShouldHaveValue(string selector,string expected)=>Add(Operation.Value,selector,expected);
    public T ShouldBeEnabled(string selector)=>Add(Operation.Enabled,selector);
}
internal sealed class Actions(Plan plan,StepOrigin origin,Scope[] parents) : Commands<IUiActions>(plan,origin,parents),IUiActions { }
internal sealed class Assertions(Plan plan,StepOrigin origin) : Commands<IAssertions>(plan,origin,[]),IAssertions { }
internal sealed class Direct : Commands<IDirect>,IDirect
{
    private readonly Plan _plan;
    internal Direct(Plan plan):base(plan,new("Direct","Direct action"),[])=>_plan=plan;
    public Task<RunResult> RunAsync(CancellationToken cancellationToken=default)=>_plan.RunAsync(true,cancellationToken);
    public Task<RunResult> TryRunAsync(CancellationToken cancellationToken=default)=>_plan.RunAsync(false,cancellationToken);
}
internal sealed class Scenario(Plan plan) : IScenarioStart,IGiven,IWhen,IThen
{
    private Scenario Act(string phase,string text,Action<IUiActions> step)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        step(new Actions(plan,new(phase,text),[]));
        return this;
    }
    private Scenario Check(string text,Action<IAssertions> step)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        step(new Assertions(plan,new("Then",text)));
        return this;
    }
    public IGiven Given(string text,Action<IUiActions> step)=>Act("Given",text,step);
    IGiven IGiven.And(string text,Action<IUiActions> step)=>Act("Given",text,step);
    IGiven IGiven.But(string text,Action<IUiActions> step)=>Act("Given",text,step);
    public IWhen When(string text,Action<IUiActions> step)=>Act("When",text,step);
    IWhen IWhen.And(string text,Action<IUiActions> step)=>Act("When",text,step);
    IWhen IWhen.But(string text,Action<IUiActions> step)=>Act("When",text,step);
    public IThen Then(string text,Action<IAssertions> step)=>Check(text,step);
    IThen IThen.And(string text,Action<IAssertions> step)=>Check(text,step);
    IThen IThen.But(string text,Action<IAssertions> step)=>Check(text,step);
    public Task<RunResult> RunAsync(CancellationToken cancellationToken=default)=>plan.RunAsync(true,cancellationToken);
    public Task<RunResult> TryRunAsync(CancellationToken cancellationToken=default)=>plan.RunAsync(false,cancellationToken);
}
