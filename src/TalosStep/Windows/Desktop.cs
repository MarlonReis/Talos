using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TalosStep;

internal static class Desktop
{
    [DllImport("user32.dll")] private static extern nint OpenInputDesktop(uint flags,bool inherit,uint access);
    [DllImport("user32.dll")] private static extern bool CloseDesktop(nint handle);
    [DllImport("kernel32.dll")] private static extern nint GetCurrentProcess();
    [DllImport("kernel32.dll",SetLastError=true)] private static extern bool DuplicateHandle(
        nint sourceProcess,nint sourceHandle,nint targetProcess,out nint targetHandle,uint desiredAccess,bool inherit,uint options);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern bool GetUserObjectInformation(nint handle,int index,
        System.Text.StringBuilder name,int length,out int size);
    [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(nint window,out int pid);
    [DllImport("user32.dll")] internal static extern nint GetWindow(nint window, uint relation);
    [DllImport("user32.dll")] internal static extern bool IsWindow(nint window);
    [DllImport("user32.dll")] internal static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] internal static extern bool IsWindowVisible(nint window);
    // A window that owns an open modal dialog is disabled by Windows and ignores input.
    [DllImport("user32.dll")] internal static extern bool IsWindowEnabled(nint window);
    [DllImport("kernel32.dll")] private static extern bool ProcessIdToSessionId(uint pid,out uint session);
    /// <summary>True when the process exists and runs in the same Windows session as this one.</summary>
    internal static bool InCurrentSession(int pid)=>ProcessIdToSessionId((uint)pid,out var session) && session==(uint)Session;
    internal static int Session
    {
        get { using var process=Process.GetCurrentProcess(); return process.SessionId; }
    }
    // The input desktop is "Default" only while the user session is unlocked and interactive.
    internal static void EnsureOpened(bool opened)
    {
        if(!opened) throw new InfrastructureException("Interactive desktop unavailable.");
    }

    internal static void EnsureInputDesktop(bool interactive,Func<string?> desktopName)
    {
        if(!interactive || !string.Equals(desktopName(),"Default",StringComparison.OrdinalIgnoreCase))
            throw new InfrastructureException("The test desktop is locked or unsupported.");
    }

    // A failed query leaves the buffer meaningless, so it must never be read as a desktop name.
    internal static string? NameOrNull(bool succeeded,System.Text.StringBuilder name)=>succeeded ? name.ToString() : null;

    // No hooks from other accounts, not inherited by child processes, and only the right to read objects.
    internal static nint OpenInput()
    {
        nint desktop=OpenInputDesktop(0,false,1);
        if(desktop==0) return 0;
        if(!DuplicateHandle(GetCurrentProcess(),desktop,GetCurrentProcess(),out var readOnly,1,false,0))
        {
            CloseDesktop(desktop);
            return 0;
        }
        CloseDesktop(desktop);
        return readOnly;
    }
    internal static void CloseInput(nint handle)=>CloseDesktop(handle);

    internal static void AssertInteractive()
    {
        var handle=OpenInput();
        EnsureOpened(handle!=0);
        try
        {
            EnsureInputDesktop(Environment.UserInteractive,()=>
            {
                var name=new System.Text.StringBuilder(256);
                return NameOrNull(GetUserObjectInformation(handle,2,name,512,out _),name);
            });
        }
        finally { CloseInput(handle); }
    }

    internal static IDisposable Reserve()
    {
        AssertInteractive();
        var lease=new Semaphore(1,1,@"Local\TalosStep-"+Session);
        if(lease.WaitOne(TimeSpan.Zero)) return new Lease(lease);
        lease.Dispose();
        throw new InfrastructureException("Desktop already reserved.");
    }
    private sealed class Lease(Semaphore semaphore):IDisposable
    {
        public void Dispose(){semaphore.Release();semaphore.Dispose();}
    }
}

internal sealed class MtaWorker : IDisposable
{
    private readonly BlockingCollection<Action> _queue=new();
    private readonly Thread _thread;
    private readonly TimeSpan _shutdownLimit;
    public MtaWorker():this(TimeSpan.FromSeconds(3)) { }
    internal MtaWorker(TimeSpan shutdownLimit)
    {
        _shutdownLimit=shutdownLimit;
        _thread=new Thread(()=>
        {
            foreach(var work in _queue.GetConsumingEnumerable()) work();
        }) {IsBackground=true,Name="TalosStep UI Automation"};
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }
    public async Task<T> InvokeAsync<T>(Func<T> action,CancellationToken token)
    {
        var completion=new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _queue.Add(()=>
        {
            try { token.ThrowIfCancellationRequested(); completion.TrySetResult(action()); }
            catch(Exception ex) {completion.TrySetException(ex);}
        },token);
        return await completion.Task.WaitAsync(token).ConfigureAwait(false);
    }
    public void Dispose()
    {
        _queue.CompleteAdding();
        if(!_thread.Join(_shutdownLimit))
        {
            WindowDriver.Quarantine();
            throw new InfrastructureException("UI provider stalled. Recycle this test worker.");
        }
        _queue.Dispose();
    }
}
