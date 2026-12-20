namespace TalosStep;

/// <summary>Entry points for new, configured and externally owned desktop applications. The desktop backend of the system runs them.</summary>
public static class Talos
{
    public static SuiteBuilder Configure(string? configurationPath=null)=>new(configurationPath);
    public static SuiteBuilder Application(string path)=>Configure().Application(path);
    public static IDirect Window(string title)=>Configure().Window(title);
    public static IDirect AttachToWindow(string title)=>Configure().AttachToWindow(title);
    public static ConsolePlan Console(string applicationPath)=>new(applicationPath);
}

public sealed class SuiteBuilder
{
    private Settings _settings;
    private ApplicationLifecycle? _lifecycle;
    private IPlanExecutor? _executor;
    private IUiSessionFactory? _sessions;
    private IWaitStrategy? _wait;
    private string[] _args=[];
    private readonly HashSet<string> _masks=new(StringComparer.Ordinal);
    private TimeProvider _time=TimeProvider.System;
    internal SuiteBuilder(string? path)
    {
        if (path!=null && !File.Exists(path)) throw new FileNotFoundException("Configuration is missing.");
        _settings=Settings.Read(path);
    }
    private SuiteBuilder Set(Settings settings){ _settings=settings;return this; }
    public SuiteBuilder Application(string path)=>Set(_settings with {Application=path});
    public SuiteBuilder Arguments(params string[] arguments){ _args=arguments.ToArray();return this; }
    public SuiteBuilder MainWindow(string title)=>Set(_settings with {MainWindow=title});
    public SuiteBuilder ReadyWhen(string selector)=>Set(_settings with {ReadyControl=selector});
    public SuiteBuilder StepTimeout(TimeSpan time)=>Set(_settings with {StepTimeoutMs=checked((int)time.TotalMilliseconds)});
    public SuiteBuilder OpenTimeout(TimeSpan time)=>Set(_settings with {OpenTimeoutMs=checked((int)time.TotalMilliseconds)});
    public SuiteBuilder AttemptTimeout(TimeSpan time)=>Set(_settings with {AttemptTimeoutMs=checked((int)time.TotalMilliseconds)});
    public SuiteBuilder PollEvery(TimeSpan time)=>Set(_settings with {PollMs=checked((int)time.TotalMilliseconds)});
    public SuiteBuilder WithTimeProvider(TimeProvider clock){_time=clock;return this;}
    public SuiteBuilder WithExecutor(IPlanExecutor executor){_executor=executor;return this;}
    /// <summary>Runs plans through the portable runner against these sessions, with the limits and clock of this builder. No desktop is used.</summary>
    public SuiteBuilder WithSessions(IUiSessionFactory sessions){_sessions=sessions;return this;}
    /// <summary>Replaces the pause between two queries. The default waits the poll interval every time.</summary>
    public SuiteBuilder WithWaitStrategy(IWaitStrategy wait){_wait=wait;return this;}
    public SuiteBuilder WithLifecycle(ApplicationLifecycle lifecycle){_lifecycle=lifecycle;return this;}
    public SuiteBuilder Evidence(Action<EvidenceBuilder> configure)
    {
        var evidence=new EvidenceBuilder(_settings);
        configure(evidence);
        _masks.UnionWith(evidence.Protected);
        return Set(evidence.Options);
    }
    public Suite Build()=>Create(false);
    public IDirect Window(string title)=>MainWindow(title).Build().Direct();
    public IDirect AttachToWindow(string title)=>MainWindow(title).Create(true).Direct();

    private Suite Create(bool attach)
    {
        if(_executor!=null && _sessions!=null) throw new InvalidOperationException("Choose either an executor or sessions, not both.");
        _settings.Validate(attach,_executor!=null || _sessions!=null);
        if(attach && _lifecycle!=null) throw new ArgumentException("An attached process cannot own a launch plan.");
        return new(_settings,_executor??(_sessions!=null ? new PlanRunner(_sessions,_settings.ToLimits(),_time,_wait) : DesktopBackends.Resolve().Create(new(_settings,_args.ToArray(),attach,
            _lifecycle??ApplicationLifecycle.Configure().Timeouts(TimeSpan.FromMilliseconds(_settings.AttemptTimeoutMs),
                TimeSpan.FromSeconds(30),TimeSpan.FromSeconds(15)).Build(),_masks.ToArray(),_time,_wait))));
    }
}

public sealed class Suite
{
    private readonly IPlanExecutor _executor;
    internal Suite(Settings settings,IPlanExecutor executor)=>(Options,_executor)=(settings,executor);
    public Settings Options {get;}
    private Plan New(string id,int attempt)=>new(new(Guid.NewGuid().ToString("N"),id,attempt),_executor);
    public IDirect Direct(string caseId="direct",int attempt=1)=>new Direct(New(caseId,attempt));
    public IScenarioStart Scenario(string id,string title,int attempt=1)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        return new Scenario(New(id,attempt));
    }
    public BusinessPlan BusinessCase(string caseId,int attempt=1)=>new(New(caseId,attempt));
}

public sealed class BusinessPlan : IExecutable
{
    private readonly Plan _plan;
    internal BusinessPlan(Plan plan)=>_plan=plan;
    public void Act(StepOrigin origin,Action<IUiActions> step)=>step(new Actions(_plan,origin,[]));
    public void Arrange(StepOrigin origin,Func<CancellationToken,Task> fixture)=>_plan.Add(new(Operation.Fixture,"fixture",null,[],origin,fixture));
    public void Check(StepOrigin origin,Action<IAssertions> step)=>step(new Assertions(_plan,origin));
    public Task<RunResult> RunAsync(CancellationToken cancellationToken=default)=>_plan.RunAsync(true,cancellationToken);
    public Task<RunResult> TryRunAsync(CancellationToken cancellationToken=default)=>_plan.RunAsync(false,cancellationToken);
}
