namespace TalosStep;

/// <summary>The entry points of the framework. Start every test here.</summary>
/// <remarks>
/// <para>Which entry point to choose:</para>
/// <code language="text">
/// Several tests with the same settings    Configure() ... Build()
/// One test of one program                 Application(path).Window(title)
/// The program is in talosstep.json        Window(title)
/// The program is already open             AttachToWindow(title)
/// The program has no window               Console(path)
/// </code>
/// <para>
/// Driving a window needs Windows and the <c>TalosStep.Windows</c> package. On other systems, run plans with <see
/// cref="SuiteBuilder.WithSessions"/>.
/// </para>
/// <para>
/// <b>Tip:</b> Build one suite for each application and share it between tests. Every test still gets its own plan and its own evidence
/// folder.
/// </para>
/// </remarks>
/// <example>
/// The shortest complete test.
/// <code language="csharp">
/// await Talos.Application(@"C:\QA\PayrollDemo.exe").Window("XML Validator")
///     .Fill("#XmlPath", @"C:\QA\valid.xml")
///     .Click("#Validate")
///     .ShouldDisplay("Accepted")
///     .RunAsync();
/// </code>
/// </example>
public static class Talos
{
    /// <summary>Starts the configuration of a suite. It reads the settings file and the <c>TALOSSTEP_*</c> variables now.</summary>
    /// <param name="configurationPath">
    /// A settings file that must exist. Null reads <c>talosstep.json</c> from the working directory when it is there.
    /// </param>
    /// <returns>A builder that already has those settings.</returns>
    /// <exception cref="FileNotFoundException"><paramref name="configurationPath"/> does not exist.</exception>
    /// <exception cref="System.Text.Json.JsonException">The settings file is malformed or has an unknown key.</exception>
    /// <exception cref="InvalidDataException">The settings file holds only <c>null</c>.</exception>
    /// <exception cref="ArgumentException">A <c>TALOSSTEP_*</c> variable cannot be read. The message names every one of them.</exception>
    /// <example>
    /// Build a suite and run one test.
    /// <code language="csharp">
    /// var suite = Talos.Configure()
    ///     .Application(@"C:\QA\PayrollDemo.exe")
    ///     .MainWindow("XML Validator")
    ///     .StepTimeout(TimeSpan.FromSeconds(15))
    ///     .Build();
    /// await suite.Direct("XML-001").Click("#Validate").ShouldDisplay("Accepted").RunAsync();
    /// </code>
    /// </example>
    public static SuiteBuilder Configure(string? configurationPath=null)=>new(configurationPath);

    /// <summary>Starts a configuration for one program. It is short for <c>Configure().Application(path)</c>.</summary>
    /// <param name="path">The absolute path of the <c>.exe</c> file.</param>
    /// <returns>A builder. Continue with <see cref="SuiteBuilder.Window"/> for a single test.</returns>
    /// <exception cref="System.Text.Json.JsonException">The settings file is malformed or has an unknown key.</exception>
    /// <exception cref="InvalidDataException">The settings file holds only <c>null</c>.</exception>
    /// <exception cref="ArgumentException">A <c>TALOSSTEP_*</c> variable cannot be read.</exception>
    public static SuiteBuilder Application(string path)=>Configure().Application(path);

    /// <summary>Creates a test that starts the program named in the settings and uses its window.</summary>
    /// <param name="title">The exact title of the main window.</param>
    /// <returns>A plan. Add actions and checks, and then run it.</returns>
    /// <exception cref="ArgumentException">
    /// A setting or a <c>TALOSSTEP_*</c> variable is invalid, for example when no application is configured.
    /// </exception>
    /// <exception cref="System.Text.Json.JsonException">The settings file is malformed or has an unknown key.</exception>
    /// <exception cref="InvalidDataException">The settings file holds only <c>null</c>.</exception>
    /// <exception cref="PlatformNotSupportedException">The system is not Windows.</exception>
    /// <exception cref="InvalidOperationException">The <c>TalosStep.Windows</c> package is not referenced.</exception>
    public static IDirect Window(string title)=>Configure().Window(title);

    /// <summary>Creates a test for a window that is already open. The test never closes it.</summary>
    /// <param name="title">The exact title of the window. It must be the only window with that title.</param>
    /// <returns>A plan. Add actions and checks, and then run it.</returns>
    /// <exception cref="ArgumentException">A setting or a <c>TALOSSTEP_*</c> variable is invalid.</exception>
    /// <exception cref="System.Text.Json.JsonException">The settings file is malformed or has an unknown key.</exception>
    /// <exception cref="InvalidDataException">The settings file holds only <c>null</c>.</exception>
    /// <exception cref="PlatformNotSupportedException">The system is not Windows.</exception>
    /// <exception cref="InvalidOperationException">The <c>TalosStep.Windows</c> package is not referenced.</exception>
    /// <remarks><b>Tip:</b> Use <c>Talos.Application(path).AttachToWindow(title)</c> to accept only a window of that program.</remarks>
    /// <example>
    /// Use an open window.
    /// <code language="csharp">
    /// await Talos.AttachToWindow("Registration")
    ///     .Within("Address", panel => panel.Click("Save"))
    ///     .ShouldDisplay("Address saves: 1")
    ///     .RunAsync();
    /// </code>
    /// </example>
    public static IDirect AttachToWindow(string title)=>Configure().AttachToWindow(title);

    /// <summary>Creates a test for a program that has no window.</summary>
    /// <param name="applicationPath">The absolute path of the <c>.exe</c> file. It is checked when the plan runs.</param>
    /// <returns>A plan. Add arguments and expectations, and then run it.</returns>
    public static ConsolePlan Console(string applicationPath)=>new(applicationPath);
}

/// <summary>Collects the settings of a suite. Each call changes only this builder. Suites that were already built do not change.</summary>
/// <remarks>
/// <para>
/// A fluent call wins over a <c>TALOSSTEP_*</c> variable, which wins over the settings file. Values are checked together by <see
/// cref="Build"/>.
/// </para>
/// <para>
/// <b>Tip:</b> Choose the limits here and not in each test. A single slow machine can then get more time through a variable, as long as
/// the code does not set the same limit.
/// </para>
/// </remarks>
public sealed class SuiteBuilder
{
    /// <summary>The settings so far.</summary>
    private Settings _settings;
    /// <summary>The lifecycle of the caller, or null for the default one.</summary>
    private ApplicationLifecycle? _lifecycle;
    /// <summary>The executor of the caller, or null.</summary>
    private IPlanExecutor? _executor;
    /// <summary>The sessions of the caller, or null.</summary>
    private IUiSessionFactory? _sessions;
    /// <summary>The sessions that replace the desktop outside Windows, or null.</summary>
    private IUiSessionFactory? _portable;
    /// <summary>The wait strategy of the caller, or null for the default one.</summary>
    private IWaitStrategy? _wait;
    /// <summary>The command-line arguments of the application.</summary>
    private string[] _args=[];
    /// <summary>The automation IDs to hide in the evidence.</summary>
    private readonly HashSet<string> _masks=new(StringComparer.Ordinal);
    /// <summary>The source of time.</summary>
    private TimeProvider _time=TimeProvider.System;

    /// <summary>Reads the settings file and the environment variables.</summary>
    /// <param name="path">A settings file that must exist, or null for the optional default file.</param>
    /// <exception cref="FileNotFoundException"><paramref name="path"/> does not exist.</exception>
    internal SuiteBuilder(string? path)
    {
        if (path!=null && !File.Exists(path)) throw new FileNotFoundException("Configuration is missing.");
        _settings=Settings.Read(path);
    }

    /// <summary>Replaces the settings.</summary>
    /// <param name="settings">The changed settings.</param>
    /// <returns>This builder.</returns>
    private SuiteBuilder Set(Settings settings){ _settings=settings;return this; }

    /// <summary>Sets the program to test.</summary>
    /// <param name="path">The absolute path of an existing <c>.exe</c> file.</param>
    /// <returns>This builder, so calls can be chained.</returns>
    public SuiteBuilder Application(string path)=>Set(_settings with {Application=path});

    /// <summary>Sets the command-line arguments of the program. A second call replaces the first.</summary>
    /// <param name="arguments">The arguments, one for each value. Do not add quotation marks and never pass a secret.</param>
    /// <returns>This builder, so calls can be chained.</returns>
    /// <example>
    /// Open one screen directly.
    /// <code language="csharp">
    /// await Talos.Application(@"C:\QA\PayrollDemo.exe").Arguments("--registration").Window("Registration")
    ///     .ShouldDisplay("Address")
    ///     .RunAsync();
    /// </code>
    /// </example>
    public SuiteBuilder Arguments(params string[] arguments){ _args=arguments.ToArray();return this; }

    /// <summary>Sets the title of the main window.</summary>
    /// <param name="title">The exact title. Letter case and accents count.</param>
    /// <returns>This builder, so calls can be chained.</returns>
    public SuiteBuilder MainWindow(string title)=>Set(_settings with {MainWindow=title});

    /// <summary>Accepts the main window only when a control is on it. Use it when a window opens before its content is ready.</summary>
    /// <param name="selector">The control: <c>#automationId</c> or the exact accessible name.</param>
    /// <returns>This builder, so calls can be chained.</returns>
    public SuiteBuilder ReadyWhen(string selector)=>Set(_settings with {ReadyControl=selector});

    /// <summary>Sets the time of one step with its retries. The default is 10 seconds.</summary>
    /// <param name="time">Above zero and at most 24 hours. It is checked by <see cref="Build"/>.</param>
    /// <returns>This builder, so calls can be chained.</returns>
    /// <exception cref="OverflowException">The time does not fit in an <see cref="int"/> as milliseconds.</exception>
    public SuiteBuilder StepTimeout(TimeSpan time)=>Set(_settings with {StepTimeoutMs=checked((int)time.TotalMilliseconds)});

    /// <summary>Sets the time to find the main window. The default is 30 seconds.</summary>
    /// <param name="time">Above zero and at most 24 hours. It is checked by <see cref="Build"/>.</param>
    /// <returns>This builder, so calls can be chained.</returns>
    /// <exception cref="OverflowException">The time does not fit in an <see cref="int"/> as milliseconds.</exception>
    public SuiteBuilder OpenTimeout(TimeSpan time)=>Set(_settings with {OpenTimeoutMs=checked((int)time.TotalMilliseconds)});

    /// <summary>Sets the time of the whole attempt. The default is 120 seconds. A step never gets more time than the attempt has left.</summary>
    /// <param name="time">Above zero and at most 24 hours. It is checked by <see cref="Build"/>.</param>
    /// <returns>This builder, so calls can be chained.</returns>
    /// <exception cref="OverflowException">The time does not fit in an <see cref="int"/> as milliseconds.</exception>
    public SuiteBuilder AttemptTimeout(TimeSpan time)=>Set(_settings with {AttemptTimeoutMs=checked((int)time.TotalMilliseconds)});

    /// <summary>Sets the pause between two queries of the screen. The default is 150 milliseconds.</summary>
    /// <param name="time">From 1 to 200 milliseconds. It is checked by <see cref="Build"/>.</param>
    /// <returns>This builder, so calls can be chained.</returns>
    /// <exception cref="OverflowException">The time does not fit in an <see cref="int"/> as milliseconds.</exception>
    public SuiteBuilder PollEvery(TimeSpan time)=>Set(_settings with {PollMs=checked((int)time.TotalMilliseconds)});

    /// <summary>Replaces the clock. Use it in tests of the framework itself or of your own sessions.</summary>
    /// <param name="clock">The source of time for limits, pauses and events.</param>
    /// <returns>This builder, so calls can be chained.</returns>
    public SuiteBuilder WithTimeProvider(TimeProvider clock){_time=clock;return this;}

    /// <summary>
    /// Hands every plan to your own executor instead of the desktop. The limits, the clock and the evidence of this builder are not
    /// used by it.
    /// </summary>
    /// <param name="executor">Receives the commands of each plan.</param>
    /// <returns>This builder, so calls can be chained.</returns>
    /// <remarks><b>Tip:</b> Prefer <see cref="WithSessions"/>. It keeps the limits, the order and the outcomes of the framework.</remarks>
    public SuiteBuilder WithExecutor(IPlanExecutor executor){_executor=executor;return this;}

    /// <summary>Runs plans through the portable runner against these sessions, with the limits and clock of this builder. No desktop is used.</summary>
    /// <param name="sessions">Opens one session for each attempt.</param>
    /// <returns>This builder, so calls can be chained.</returns>
    /// <remarks>It works on every system and writes no evidence files.</remarks>
    /// <example>
    /// Run a plan against your own screen.
    /// <code language="csharp">
    /// static Task&lt;RunResult> RunAsync(IUiSessionFactory screen) =>
    ///     Talos.Configure().WithSessions(screen).Build()
    ///         .Direct("DEMO-001").Click("Save").ShouldDisplay("Saved")
    ///         .RunAsync();
    /// </code>
    /// </example>
    public SuiteBuilder WithSessions(IUiSessionFactory sessions){_sessions=sessions;return this;}

    /// <summary>
    /// Runs the plans against sessions of your own on Linux and macOS, where no desktop application can open. On Windows it changes
    /// nothing, and the real application is used.
    /// </summary>
    /// <param name="sessions">Opens one session for each attempt, for example an application that lives in memory.</param>
    /// <returns>This builder.</returns>
    /// <remarks>
    /// The application path is not checked outside Windows. <see cref="WithSessions"/> and <see cref="WithExecutor"/> are stronger: they
    /// apply on every system. <b>Tip:</b> These runs check the features and the steps, but not the real window.
    /// </remarks>
    public SuiteBuilder OutsideWindows(IUiSessionFactory sessions)=>OutsideWindows(sessions,OperatingSystem.IsWindows());

    /// <summary>The same rule with the system as an argument, so both answers can be tested on any system.</summary>
    /// <param name="sessions">Opens one session for each attempt.</param>
    /// <param name="windows">True when the tests run on Windows.</param>
    /// <returns>This builder.</returns>
    internal SuiteBuilder OutsideWindows(IUiSessionFactory sessions,bool windows)
    {
        _portable=windows ? null : sessions;
        return this;
    }

    /// <summary>Completes a relative application path. An absolute path does not change.</summary>
    /// <param name="folder">The folder of the test program.</param>
    /// <returns>This builder.</returns>
    internal SuiteBuilder From(string folder)=>_settings.Application is {Length:>0} path ? Application(Path.Combine(folder,path)) : this;

    /// <summary>Replaces the pause between two queries. The default waits the poll interval every time.</summary>
    /// <param name="wait">Chooses each pause. It can only be shorter than the poll interval.</param>
    /// <returns>This builder, so calls can be chained.</returns>
    public SuiteBuilder WithWaitStrategy(IWaitStrategy wait){_wait=wait;return this;}

    /// <summary>Adds setup and teardown around the application. The lifecycle runs once for every test of the suite.</summary>
    /// <param name="lifecycle">The plan to run. It cannot be used with an attached window.</param>
    /// <returns>This builder, so calls can be chained.</returns>
    /// <remarks>The lifecycle has its own attempt limit. The shorter of the two limits ends the attempt.</remarks>
    /// <example>
    /// Prepare data before every test.
    /// <code language="csharp">
    /// var lifecycle = ApplicationLifecycle.Configure().BeforeLaunch(setup => setup.Run(@"C:\QA\Seed.exe")).Build();
    /// var suite = Talos.Application(@"C:\QA\PayrollDemo.exe").MainWindow("XML Validator").WithLifecycle(lifecycle).Build();
    /// </code>
    /// </example>
    public SuiteBuilder WithLifecycle(ApplicationLifecycle lifecycle){_lifecycle=lifecycle;return this;}

    /// <summary>Chooses which pictures and videos the suite keeps.</summary>
    /// <param name="configure">Changes the evidence settings. It runs at once.</param>
    /// <returns>This builder, so calls can be chained.</returns>
    /// <example>
    /// Keep evidence of failures only.
    /// <code language="csharp">
    /// var builder = Talos.Configure().Evidence(evidence => evidence.ScreenshotOnFailure().VideoOnFailure());
    /// </code>
    /// </example>
    public SuiteBuilder Evidence(Action<EvidenceBuilder> configure)
    {
        var evidence=new EvidenceBuilder(_settings);
        configure(evidence);
        _masks.UnionWith(evidence.Protected);
        return Set(evidence.Options);
    }

    /// <summary>Checks every setting and creates the suite. It starts nothing and writes nothing.</summary>
    /// <returns>A suite that never changes and can create any number of tests.</returns>
    /// <exception cref="ArgumentException">At least one setting is invalid. The message names all of them.</exception>
    /// <exception cref="PlatformNotSupportedException">The suite needs the desktop and the system is not Windows.</exception>
    /// <exception cref="InvalidOperationException">
    /// The <c>TalosStep.Windows</c> package is not referenced, or both an executor and sessions were given.
    /// </exception>
    public Suite Build()=>Create(false);

    /// <summary>Sets the title, builds the suite and returns one test of it. Use it for a single test.</summary>
    /// <param name="title">The exact title of the main window.</param>
    /// <returns>A plan. Add actions and checks, and then run it.</returns>
    /// <exception cref="ArgumentException">At least one setting is invalid. The message names all of them.</exception>
    /// <exception cref="PlatformNotSupportedException">The suite needs the desktop and the system is not Windows.</exception>
    /// <exception cref="InvalidOperationException">
    /// The <c>TalosStep.Windows</c> package is not referenced, or both an executor and sessions were given.
    /// </exception>
    public IDirect Window(string title)=>MainWindow(title).Build().Direct();

    /// <summary>Returns one test for a window that is already open. The test never closes it.</summary>
    /// <param name="title">The exact title of the window. It must be the only match.</param>
    /// <returns>A plan. Add actions and checks, and then run it.</returns>
    /// <exception cref="ArgumentException">At least one setting is invalid, or a lifecycle was given.</exception>
    /// <exception cref="PlatformNotSupportedException">The suite needs the desktop and the system is not Windows.</exception>
    /// <exception cref="InvalidOperationException">
    /// The <c>TalosStep.Windows</c> package is not referenced, or both an executor and sessions were given.
    /// </exception>
    /// <remarks>With <see cref="Application"/>, only a window of that <c>.exe</c> file is accepted.</remarks>
    public IDirect AttachToWindow(string title)=>MainWindow(title).Create(true).Direct();

    /// <summary>
    /// Chooses the sessions and the settings of the suite. Sessions that only replace the desktop do not need the program, so its path
    /// is removed and not checked.
    /// </summary>
    /// <returns>The sessions, or null for the executor of the caller or the desktop, and the settings to check.</returns>
    private (IUiSessionFactory? Sessions,Settings Settings) Source()
    {
        bool replaced=_portable!=null && _executor==null && _sessions==null;
        return replaced ? (_portable,_settings with {Application=null}) : (_sessions,_settings);
    }

    /// <summary>Checks the settings and chooses the executor: the one of the caller, the portable runner or the desktop.</summary>
    /// <param name="attach">True for a window that is already open.</param>
    /// <returns>The suite.</returns>
    private Suite Create(bool attach)
    {
        if(_executor!=null && _sessions!=null) throw new InvalidOperationException("Choose either an executor or sessions, not both.");
        var (sessions,settings)=Source();
        settings.Validate(attach,_executor!=null || sessions!=null);
        if(attach && _lifecycle!=null) throw new ArgumentException("An attached process cannot own a launch plan.");
        if(_executor!=null) return new(_settings,_executor);
        var observer=EventSender.From(Environment.GetEnvironmentVariable(EventSender.Variable),[.._masks]);
        if(sessions!=null) return new(settings,new PlanRunner(sessions,settings.ToLimits(),_time,_wait) {Observer=observer});
        var lifecycle=_lifecycle??ApplicationLifecycle.Configure().Timeouts(TimeSpan.FromMilliseconds(_settings.AttemptTimeoutMs),
            TimeSpan.FromSeconds(30),TimeSpan.FromSeconds(15)).Build();
        return new(_settings,DesktopBackends.Resolve().Create(
            new(_settings,_args.ToArray(),attach,lifecycle,_masks.ToArray(),_time,_wait) {Observer=observer}));
    }
}

/// <summary>Creates tests that share the same settings. <see cref="SuiteBuilder.Build"/> creates it.</summary>
/// <remarks>
/// <para>Three ways to write a test:</para>
/// <code language="text">
/// Scenario       Given / When / Then in code
/// Direct         a plain list of actions and checks
/// BusinessCase   steps that come from a feature file
/// </code>
/// <para>
/// Every call creates a new plan with a new run ID, so tests never share evidence. Desktop tests must run one at a time, because they
/// share the screen.
/// </para>
/// <para><b>Tip:</b> Use the ID of your test case. It becomes the name of the evidence folder.</para>
/// </remarks>
public sealed class Suite
{
    /// <summary>Runs the plans of every test.</summary>
    private readonly IPlanExecutor _executor;

    /// <summary>Creates a suite from checked settings.</summary>
    /// <param name="settings">The settings in use.</param>
    /// <param name="executor">Runs the plans.</param>
    internal Suite(Settings settings,IPlanExecutor executor)=>(Options,_executor)=(settings,executor);
    /// <summary>The settings in use, after the file, the variables and the fluent calls were combined.</summary>
    public Settings Options {get;}

    /// <summary>Creates an empty plan with a new run ID.</summary>
    /// <param name="id">The case ID.</param>
    /// <param name="attempt">The number of the try.</param>
    /// <returns>The plan.</returns>
    private Plan New(string id,int attempt)=>new(new(Guid.NewGuid().ToString("N"),id,attempt),_executor);

    /// <summary>Creates a test as a plain list of actions and checks.</summary>
    /// <param name="caseId">The ID of the test case. See <see cref="AttemptId.Validate"/> for the accepted characters.</param>
    /// <param name="attempt">The number of the try, starting at 1.</param>
    /// <returns>An empty plan. Add actions and checks, and then run it.</returns>
    /// <exception cref="ArgumentException"><paramref name="caseId"/> is not a safe file name.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="attempt"/> is zero or negative.</exception>
    public IDirect Direct(string caseId="direct",int attempt=1)=>new Direct(New(caseId,attempt));

    /// <summary>Creates a test with Given, When and Then sentences.</summary>
    /// <param name="id">The ID of the test case. See <see cref="AttemptId.Validate"/> for the accepted characters.</param>
    /// <param name="title">What the scenario proves. It documents the code and is not written to the evidence.</param>
    /// <param name="attempt">The number of the try, starting at 1.</param>
    /// <returns>The start of the scenario. Continue with <see cref="IScenarioStart.Given"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="title"/> is blank, or <paramref name="id"/> is not a safe file name.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="attempt"/> is zero or negative.</exception>
    public IScenarioStart Scenario(string id,string title,int attempt=1)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        return new Scenario(New(id,attempt));
    }

    /// <summary>Creates a test whose steps come from somewhere else, such as a feature file.</summary>
    /// <param name="caseId">The ID of the test case. See <see cref="AttemptId.Validate"/> for the accepted characters.</param>
    /// <param name="attempt">The number of the try, starting at 1.</param>
    /// <returns>An empty plan. Step definitions fill it.</returns>
    /// <exception cref="ArgumentException"><paramref name="caseId"/> is not a safe file name.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="attempt"/> is zero or negative.</exception>
    public BusinessPlan BusinessCase(string caseId,int attempt=1)=>new(New(caseId,attempt));
}

/// <summary>
/// A plan that step definitions fill. Each command keeps the feature file and the line it came from, so the evidence points at the
/// sentence.
/// </summary>
/// <remarks>
/// <para>From a feature file to a run:</para>
/// <code language="text">
/// FeatureReader --> ScenarioCase --> Bindings --> Act / Check / Arrange --> RunAsync
///                                    (steps)      (this plan)
/// </code>
/// <para><b>Tip:</b> Binding a case only fills the plan. Run the plan afterwards, or nothing is tested.</para>
/// </remarks>
/// <example>
/// Run every case of a feature file. It uses the <c>TalosStep.Gherkin</c> namespace.
/// <code language="csharp">
/// static StepOrigin At(Step step) => new(step.Phase, step.Text, step.Origin.File, step.Origin.Line);
///
/// var steps = new Bindings&lt;BusinessPlan>()
///     .Define("I validate the file", (plan, step) => plan.Act(At(step), ui => ui.Click("#Validate")))
///     .Define("the document is accepted", (plan, step) => plan.Check(At(step), ui => ui.ShouldDisplay("Accepted")));
///
/// var suite = Talos.Configure().Application(@"C:\QA\PayrollDemo.exe").MainWindow("XML Validator").Build();
/// foreach (var item in FeatureReader.Read("XmlValidation.feature"))
/// {
///     var plan = suite.BusinessCase(item.Id);
///     await steps.Bind(item).RunAsync(plan, CancellationToken.None);   // fills the plan
///     await plan.RunAsync();                                           // drives the application
/// }
/// </code>
/// </example>
public sealed class BusinessPlan : IExecutable
{
    /// <summary>The plan that receives the commands.</summary>
    private readonly Plan _plan;

    /// <summary>Creates the business form of a plan.</summary>
    /// <param name="plan">Receives the commands.</param>
    internal BusinessPlan(Plan plan)=>_plan=plan;

    /// <summary>Adds actions, for a <c>Given</c> or <c>When</c> step.</summary>
    /// <param name="origin">Where the step came from.</param>
    /// <param name="step">Adds the actions. It runs at once, while the plan is built.</param>
    /// <exception cref="InvalidOperationException">The plan already ran.</exception>
    public void Act(StepOrigin origin,Action<IUiActions> step)=>step(new Actions(_plan,origin,[]));

    /// <summary>Adds a callback that runs between two steps, for example to delete a file that the application is about to read.</summary>
    /// <param name="origin">Where the step came from.</param>
    /// <param name="fixture">The callback. It must observe its token.</param>
    /// <exception cref="InvalidOperationException">The plan already ran.</exception>
    /// <remarks>
    /// <para>
    /// The callback runs in its place in the plan, when the application is already open. The step limit does not apply to it, but the
    /// attempt limit does.
    /// </para>
    /// <para><b>Tip:</b> To prepare something before the application opens, use <see cref="LifecycleBuilder.BeforeLaunch"/>.</para>
    /// </remarks>
    public void Arrange(StepOrigin origin,Func<CancellationToken,Task> fixture)=>_plan.Add(new(Operation.Fixture,"fixture",null,[],origin,fixture));

    /// <summary>Adds checks, for a <c>Then</c> step.</summary>
    /// <param name="origin">Where the step came from.</param>
    /// <param name="step">Adds the checks. It runs at once, while the plan is built.</param>
    /// <exception cref="InvalidOperationException">The plan already ran.</exception>
    public void Check(StepOrigin origin,Action<IAssertions> step)=>step(new Assertions(_plan,origin));

    /// <summary>Adds the actions and checks of one step of a feature file.</summary>
    /// <param name="origin">Where the step came from.</param>
    /// <param name="step">Adds the commands.</param>
    internal void Use(StepOrigin origin,Action<IScreen> step)=>step(new Screen(_plan,origin));

    /// <inheritdoc/>
    public Task<RunResult> RunAsync(CancellationToken cancellationToken=default)=>_plan.RunAsync(true,cancellationToken);
    /// <inheritdoc/>
    public Task<RunResult> TryRunAsync(CancellationToken cancellationToken=default)=>_plan.RunAsync(false,cancellationToken);
}
