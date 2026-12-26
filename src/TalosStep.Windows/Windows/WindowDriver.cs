using System.Diagnostics;
using UI = System.Windows.Automation.AutomationElement;

namespace TalosStep;

/// <summary>
/// The adapter between the framework and a real Windows application. It pins one window of one process in the current Windows session, runs every
/// UI Automation call on its own MTA thread, and joins three single-purpose parts for each query. <see cref="ElementLocator"/> finds the control,
/// <see cref="ControlActions"/> decide what to send, and <see cref="Delivery"/> decides what a failure means. This class only decides the order.
/// </summary>
/// <remarks>
/// <para>One query:</para>
/// <code language="text">
/// check worker and desktop --> check window --> find control --> prepare --> check again --> send once
///                                                |                |
///                                                +-- not there ---+-- not ready --> Retry
/// </code>
/// </remarks>
internal sealed class WindowDriver : IUiDriver,IDisposable
{
    /// <summary>Marks this process as unusable for UI tests after a provider hung.</summary>
    internal static void Quarantine()=>WorkerHealth.Shared.Quarantine();

    /// <summary>Fails when this process was marked as unusable.</summary>
    /// <exception cref="InfrastructureException">The process must be restarted.</exception>
    internal static void CheckHealth()=>WorkerHealth.Shared.Check();

    /// <summary>Runs every UI Automation call.</summary>
    private readonly MtaWorker _worker;
    /// <summary>The title, the ready control and the limits.</summary>
    private readonly Settings _settings;
    /// <summary>Finds windows and controls.</summary>
    private readonly ElementLocator _locator;
    /// <summary>The process that the lifecycle started, or null when the test attaches to a window.</summary>
    private readonly int? _requested;
    /// <summary>The process that every search is tied to.</summary>
    private int? _pid;
    /// <summary>When that process was created. It tells a reused process ID apart.</summary>
    private DateTime _birth;
    /// <summary>The main window.</summary>
    private nint _hwnd;
    /// <summary>The window that the last command used, which is the one to capture.</summary>
    private nint _capture;

    /// <summary>Creates a driver and its thread. It looks for no window yet.</summary>
    /// <param name="settings">The title, the ready control and the limits.</param>
    /// <param name="pid">The process that the lifecycle started, or null to attach to an open window.</param>
    /// <exception cref="ArgumentException">The process is not running.</exception>
    internal WindowDriver(Settings settings,int? pid)
    {
        _settings=settings;
        _requested=pid;
        _pid=pid;
        if(pid.HasValue)
        {
            using var process=Process.GetProcessById(pid.Value);
            _birth=process.StartTime;
        }
        _worker=new MtaWorker();
        _locator=new ElementLocator(()=>_pid,Allowed);
    }

    /// <summary>Tells whether a process is the one under test.</summary>
    /// <param name="pid">The process ID.</param>
    /// <returns>True when its session, creation time and file are the expected ones.</returns>
    private bool Allowed(int pid)
    {
        using var process=Process.GetProcessById(pid);
        string? required=_requested==null && _settings.Application!=null ? Path.GetFullPath(_settings.Application) : null;
        return WindowRules.IsExpectedProcess(()=>process.HasExited,()=>process.SessionId,()=>process.StartTime,
            ()=>WindowRules.FileNameOf(process.MainModule),Desktop.Session,_pid.HasValue ? _birth : null,required);
    }

    /// <summary>Waits for the main window and its ready control.</summary>
    /// <param name="clock">The source of time.</param>
    /// <param name="token">The token of the attempt.</param>
    /// <returns>A task that ends when the window is ready.</returns>
    /// <exception cref="TimeoutException">The opening limit ran out.</exception>
    internal async Task OpenAsync(TimeProvider clock,CancellationToken token)
    {
        using var deadline=new CancellationTokenSource(TimeSpan.FromMilliseconds(_settings.OpenTimeoutMs),clock);
        using var linked=CancellationTokenSource.CreateLinkedTokenSource(token,deadline.Token);
        try
        {
            while(!await _worker.InvokeAsync(Attach,linked.Token).ConfigureAwait(false))
                await Task.Delay(TimeSpan.FromMilliseconds(_settings.PollMs),clock,linked.Token).ConfigureAwait(false);
        }
        catch(OperationCanceledException ex) when(!token.IsCancellationRequested)
        { throw new TimeoutException("Main window readiness deadline exceeded.",ex); }
    }

    /// <summary>Looks once for the main window and keeps its identity.</summary>
    /// <returns>True when the window and its ready control were found.</returns>
    private bool Attach()=>Delivery.Guarded(()=>
    {
        Desktop.AssertInteractive();
        var window=_locator.Top(Locator.For(_settings.MainWindow!),false,_hwnd);
        if(window==null) return false;
        var id=window.Current.ProcessId;
        using var process=Process.GetProcessById(id);
        _pid=id;
        _birth=process.StartTime;
        if(_settings.ReadyControl!=null && _locator.Find(window,Locator.For(_settings.ReadyControl))==null) return false;
        _capture=_hwnd=window.Current.NativeWindowHandle;
        return true;
    });

    /// <summary>Runs a capture on the worker thread, after a check of the window.</summary>
    /// <typeparam name="T">The type of the result.</typeparam>
    /// <param name="capture">Receives the window and its process.</param>
    /// <param name="token">Stops the waiting.</param>
    /// <returns>The result of the capture.</returns>
    /// <exception cref="InfrastructureException">The desktop is not available or the window changed.</exception>
    internal Task<T> CaptureAsync<T>(Func<nint,int,T> capture,CancellationToken token) =>
        _worker.InvokeAsync(()=>
        {
            Desktop.AssertInteractive();
            // A dialog that was closed after the last command is gone. The authorized main window is captured instead, never the desktop.
            nint target=Desktop.IsWindow(_capture) ? _capture : _hwnd;
            ValidateWindow(target);
            return capture(target,_pid!.Value);
        },token);

    /// <summary>Checks that a window still belongs to the process under test.</summary>
    /// <param name="handle">The window handle.</param>
    /// <exception cref="InfrastructureException">It belongs to another process or no longer exists.</exception>
    private void ValidateWindow(nint handle)
    {
        uint thread=Desktop.GetWindowThreadProcessId(handle,out int actual);
        if(!WindowRules.IsSameOwner(thread,actual,_pid,Allowed)) throw new InfrastructureException("Target identity changed.");
    }

    /// <inheritdoc/>
    public async ValueTask<Probe> TryAsync(Command command,CancellationToken token) =>
        await _worker.InvokeAsync(()=>Dispatch(command,token),token).ConfigureAwait(false);

    /// <summary>Runs one query and turns a transient failure into an answer.</summary>
    /// <param name="cmd">The step.</param>
    /// <param name="token">The token of the step.</param>
    /// <returns>The answer for the engine.</returns>
    private Probe Dispatch(Command cmd,CancellationToken token)
    {
        var sent=new Delivery.InputSent();
        return Delivery.Translate(()=>DispatchCore(cmd,token,sent.Mark),sent);
    }

    // Look, decide, then send. The control is looked up again at every query, so one that was recreated is found anew. Nothing is sent before
    // the last check, and once something was sent, a failure is reported as unknown instead of being tried again.
    /// <summary>Finds the control, checks everything and sends the input at most once.</summary>
    /// <param name="cmd">The step.</param>
    /// <param name="token">The token of the step.</param>
    /// <param name="markSent">Records that input is about to be sent.</param>
    /// <returns>The answer for the engine.</returns>
    /// <exception cref="InfrastructureException">The desktop, the worker or the window is not usable.</exception>
    /// <exception cref="NotSupportedException">The control cannot do what the step asks.</exception>
    private Probe DispatchCore(Command cmd,CancellationToken token,Action markSent)
    {
        CheckHealth();
        Desktop.AssertInteractive();
        // The old window may already be closed, so it is not checked. The search stays inside the pinned process.
        if(cmd.Operation==Operation.Window) return SwitchTo(cmd.Selector);
        ValidateWindow(_hwnd);
        var found=_locator.Resolve(Locator.From(cmd),_hwnd);
        _capture=found.CaptureWindow;
        if(found.ScopeMissing) return Probe.Retry;
        var control=found.Control;
        if(cmd.Operation==Operation.Missing) return control==null ? Probe.Complete : Probe.Retry;
        if(control==null) return Probe.Retry;
        if(cmd.Operation==Operation.Display) return Probe.Complete;
        if(!control.Current.IsEnabled) return Probe.Retry;
        if(cmd.Operation==Operation.Enabled) return Probe.Complete;
        var action=ControlActions.For(cmd.Operation) ?? throw new NotSupportedException("Unknown input operation.");
        var prepared=action.Prepare(control,cmd,_locator.Find);
        if(prepared.Immediate.HasValue) return prepared.Immediate.Value;
        // A window that owns an open modal dialog ignores input. Waiting is the only safe answer, because the dialog may still be closed by whoever opened it.
        if(!Desktop.IsWindowEnabled(_capture)) return Probe.Retry;
        ValidateWindow(_capture);
        Desktop.AssertInteractive();
        token.ThrowIfCancellationRequested();
        markSent();
        prepared.Send!();
        return Probe.Complete;
    }

    /// <summary>Looks once for another window of the process and makes it the main window.</summary>
    /// <param name="selector">The title or automation ID of the window.</param>
    /// <returns>Retry while there is no such window.</returns>
    private Probe SwitchTo(string selector)
    {
        var window=_locator.Top(Locator.For(selector),false,_hwnd);
        if(window==null) return Probe.Retry;
        _capture=_hwnd=window.Current.NativeWindowHandle;
        return Probe.Complete;
    }

    /// <inheritdoc/>
    public void Dispose()=>_worker.Dispose();
}

/// <summary>Remembers whether a UI Automation call hung in this process. Such a call cannot be stopped, so no later test can be trusted.</summary>
internal sealed class WorkerHealth
{
    /// <summary>The state of this process.</summary>
    internal static WorkerHealth Shared {get;}=new();
    /// <summary>1 when the process is unusable.</summary>
    private int _quarantined;
    /// <summary>Marks the process as unusable.</summary>
    internal void Quarantine()=>Interlocked.Exchange(ref _quarantined,1);
    // Lets a test recycle the shared worker after it simulated a stalled provider.
    /// <summary>Makes the process usable again. Only tests of the framework call it.</summary>
    internal void Reset()=>Interlocked.Exchange(ref _quarantined,0);

    /// <summary>Fails when the process is unusable.</summary>
    /// <exception cref="InfrastructureException">The process must be restarted.</exception>
    internal void Check()
    {
        if(Volatile.Read(ref _quarantined)!=0) throw new InfrastructureException("This worker is quarantined.");
    }
}
