using System.Diagnostics;
using UI = System.Windows.Automation.AutomationElement;

namespace TalosStep;

/// <summary>
/// The adapter between the framework and a real Windows application. It pins one window of one process in the current Windows session, runs every
/// UI Automation call on its own MTA thread, and joins three single-purpose parts for each query. <see cref="ElementLocator"/> finds the control,
/// <see cref="ControlActions"/> decide what to send, and <see cref="Delivery"/> decides what a failure means. This class only decides the order.
/// </summary>
internal sealed class WindowDriver : IUiDriver,IDisposable
{
    internal static void Quarantine()=>WorkerHealth.Shared.Quarantine();
    internal static void CheckHealth()=>WorkerHealth.Shared.Check();

    private readonly MtaWorker _worker;
    private readonly Settings _settings;
    private readonly ElementLocator _locator;
    private readonly int? _requested;
    private int? _pid;
    private DateTime _birth;
    private nint _hwnd;
    private nint _capture;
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

    private bool Allowed(int pid)
    {
        using var process=Process.GetProcessById(pid);
        string? required=_requested==null && _settings.Application!=null ? Path.GetFullPath(_settings.Application) : null;
        return WindowRules.IsExpectedProcess(()=>process.HasExited,()=>process.SessionId,()=>process.StartTime,
            ()=>WindowRules.FileNameOf(process.MainModule),Desktop.Session,_pid.HasValue ? _birth : null,required);
    }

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

    internal Task<T> CaptureAsync<T>(Func<nint,int,T> capture,CancellationToken token) =>
        _worker.InvokeAsync(()=>
        {
            Desktop.AssertInteractive();
            // A dialog that was closed after the last command is gone. The authorized main window is captured instead, never the desktop.
            nint target=Desktop.IsWindow(_capture) ? _capture : _hwnd;
            ValidateWindow(target);
            return capture(target,_pid!.Value);
        },token);

    private void ValidateWindow(nint handle)
    {
        uint thread=Desktop.GetWindowThreadProcessId(handle,out int actual);
        if(!WindowRules.IsSameOwner(thread,actual,_pid,Allowed)) throw new InfrastructureException("Target identity changed.");
    }

    public async ValueTask<Probe> TryAsync(Command command,CancellationToken token) =>
        await _worker.InvokeAsync(()=>Dispatch(command,token),token).ConfigureAwait(false);

    private Probe Dispatch(Command cmd,CancellationToken token)
    {
        var sent=new Delivery.InputSent();
        return Delivery.Translate(()=>DispatchCore(cmd,token,sent.Mark),sent);
    }

    // Look, decide, then send. The control is looked up again at every query, so one that was recreated is found anew. Nothing is sent before
    // the last check, and once something was sent, a failure is reported as unknown instead of being tried again.
    private Probe DispatchCore(Command cmd,CancellationToken token,Action markSent)
    {
        CheckHealth();
        Desktop.AssertInteractive();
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

    public void Dispose()=>_worker.Dispose();
}

internal sealed class WorkerHealth
{
    internal static WorkerHealth Shared {get;}=new();
    private int _quarantined;
    internal void Quarantine()=>Interlocked.Exchange(ref _quarantined,1);
    // Lets a test recycle the shared worker after it simulated a stalled provider.
    internal void Reset()=>Interlocked.Exchange(ref _quarantined,0);
    internal void Check()
    {
        if(Volatile.Read(ref _quarantined)!=0) throw new InfrastructureException("This worker is quarantined.");
    }
}
