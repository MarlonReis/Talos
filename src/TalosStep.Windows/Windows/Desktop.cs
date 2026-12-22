using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TalosStep;

/// <summary>Asks Windows about the desktop and its windows, and reserves the desktop for one test at a time.</summary>
internal static class Desktop
{
    /// <summary>Opens the desktop that receives user input.</summary>
    /// <param name="flags">Zero, to allow no hooks from other accounts.</param>
    /// <param name="inherit">True to let child processes inherit the handle.</param>
    /// <param name="access">The rights requested.</param>
    /// <returns>A handle, or zero when it failed.</returns>
    [DllImport("user32.dll")] private static extern nint OpenInputDesktop(uint flags,bool inherit,uint access);

    /// <summary>Closes a desktop handle.</summary>
    /// <param name="handle">The handle.</param>
    /// <returns>True when it was closed.</returns>
    [DllImport("user32.dll")] private static extern bool CloseDesktop(nint handle);

    /// <summary>Reads information about a desktop. Index 2 is its name.</summary>
    /// <param name="handle">The desktop handle.</param>
    /// <param name="index">The information to read.</param>
    /// <param name="name">Receives the text.</param>
    /// <param name="length">The size of the buffer in bytes.</param>
    /// <param name="size">Receives the number of bytes needed.</param>
    /// <returns>True when it could be read.</returns>
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern bool GetUserObjectInformation(nint handle,int index,
        System.Text.StringBuilder name,int length,out int size);

    /// <summary>Reads which process owns a window.</summary>
    /// <param name="window">The window handle.</param>
    /// <param name="pid">Receives the process ID.</param>
    /// <returns>The thread of the window, or zero when the window does not exist.</returns>
    [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(nint window,out int pid);

    /// <summary>Reads a window related to another one. Relation 4 is its owner.</summary>
    /// <param name="window">The window handle.</param>
    /// <param name="relation">The relation.</param>
    /// <returns>The related window, or zero.</returns>
    [DllImport("user32.dll")] internal static extern nint GetWindow(nint window, uint relation);

    /// <summary>Tells whether a window still exists.</summary>
    /// <param name="window">The window handle.</param>
    /// <returns>True when it exists.</returns>
    [DllImport("user32.dll")] internal static extern bool IsWindow(nint window);

    /// <summary>Tells whether a window is minimized.</summary>
    /// <param name="window">The window handle.</param>
    /// <returns>True when it is minimized.</returns>
    [DllImport("user32.dll")] internal static extern bool IsIconic(nint window);

    /// <summary>Tells whether a window is visible.</summary>
    /// <param name="window">The window handle.</param>
    /// <returns>True when it is visible.</returns>
    [DllImport("user32.dll")] internal static extern bool IsWindowVisible(nint window);
    // A window that owns an open modal dialog is disabled by Windows and ignores input.
    /// <summary>Tells whether a window accepts input.</summary>
    /// <param name="window">The window handle.</param>
    /// <returns>True when it accepts input.</returns>
    [DllImport("user32.dll")] internal static extern bool IsWindowEnabled(nint window);

    /// <summary>Reads the Windows session of a process.</summary>
    /// <param name="pid">The process ID.</param>
    /// <param name="session">Receives the session.</param>
    /// <returns>True when it could be read.</returns>
    [DllImport("kernel32.dll")] private static extern bool ProcessIdToSessionId(uint pid,out uint session);

    /// <summary>True when the process exists and runs in the same Windows session as this one.</summary>
    /// <param name="pid">The process ID.</param>
    /// <returns>True when both sessions are the same.</returns>
    internal static bool InCurrentSession(int pid)=>ProcessIdToSessionId((uint)pid,out var session) && session==(uint)Session;
    /// <summary>The Windows session of this process.</summary>
    internal static int Session
    {
        get { using var process=Process.GetCurrentProcess(); return process.SessionId; }
    }
    // The input desktop is "Default" only while the user session is unlocked and interactive.
    /// <summary>Refuses to continue without access to the input desktop.</summary>
    /// <param name="opened">True when the desktop could be opened.</param>
    /// <exception cref="InfrastructureException">There is no interactive desktop.</exception>
    internal static void EnsureOpened(bool opened)
    {
        if(!opened) throw new InfrastructureException("Interactive desktop unavailable.");
    }

    /// <summary>Refuses a locked screen, a secure prompt or a session without a user.</summary>
    /// <param name="interactive">True when this process can show windows.</param>
    /// <param name="desktopName">Reads the name of the input desktop, or null.</param>
    /// <exception cref="InfrastructureException">The desktop cannot be used for tests.</exception>
    internal static void EnsureInputDesktop(bool interactive,Func<string?> desktopName)
    {
        if(!interactive || !string.Equals(desktopName(),"Default",StringComparison.OrdinalIgnoreCase))
            throw new InfrastructureException("The test desktop is locked or unsupported.");
    }

    // A failed query leaves the buffer meaningless, so it must never be read as a desktop name.
    /// <summary>Returns the desktop name only when it was really read.</summary>
    /// <param name="succeeded">True when the query worked.</param>
    /// <param name="name">The buffer that received the name.</param>
    /// <returns>The name, or null.</returns>
    internal static string? NameOrNull(bool succeeded,System.Text.StringBuilder name)=>succeeded ? name.ToString() : null;

    // No hooks from other accounts, not inherited by child processes, and only the right to read objects.
    /// <summary>Opens the input desktop with the least rights.</summary>
    /// <returns>A handle, or zero when it failed.</returns>
    internal static nint OpenInput()=>OpenInputDesktop(0,false,1);

    /// <summary>Closes the handle of <see cref="OpenInput"/>.</summary>
    /// <param name="handle">The handle.</param>
    internal static void CloseInput(nint handle)=>CloseDesktop(handle);

    /// <summary>Checks that a user session is open and unlocked.</summary>
    /// <exception cref="InfrastructureException">The desktop cannot be used for tests.</exception>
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

    /// <summary>Reserves the desktop of this session, so that two tests never drive it at the same time.</summary>
    /// <returns>The reservation. Dispose it to let the next test start.</returns>
    /// <exception cref="InfrastructureException">The desktop is locked or another test has it.</exception>
    internal static IDisposable Reserve()
    {
        AssertInteractive();
        var lease=new Semaphore(1,1,@"Local\TalosStep-"+Session);
        if(lease.WaitOne(TimeSpan.Zero)) return new Lease(lease);
        lease.Dispose();
        throw new InfrastructureException("Desktop already reserved.");
    }

    /// <summary>Holds the reservation of the desktop.</summary>
    /// <param name="semaphore">The named semaphore, already taken.</param>
    private sealed class Lease(Semaphore semaphore):IDisposable
    {
        /// <inheritdoc/>
        public void Dispose(){semaphore.Release();semaphore.Dispose();}
    }
}

/// <summary>Runs every UI Automation call on one dedicated thread, in order. A provider that hangs blocks this thread and never the test.</summary>
internal sealed class MtaWorker : IDisposable
{
    /// <summary>The calls that wait for the thread.</summary>
    private readonly BlockingCollection<Action> _queue=new();
    /// <summary>The multithreaded apartment thread that runs the calls.</summary>
    private readonly Thread _thread;
    /// <summary>The time that a running call gets to finish when the worker is disposed.</summary>
    private readonly TimeSpan _shutdownLimit;
    /// <summary>Starts a worker that waits up to three seconds when it is disposed.</summary>
    public MtaWorker():this(TimeSpan.FromSeconds(3)) { }

    /// <summary>Starts a worker.</summary>
    /// <param name="shutdownLimit">The time that a running call gets to finish when the worker is disposed.</param>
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

    /// <summary>Runs a function on the worker thread.</summary>
    /// <typeparam name="T">The type of the result.</typeparam>
    /// <param name="action">The function to run.</param>
    /// <param name="token">Stops the waiting. A call that already started keeps its thread until it returns.</param>
    /// <returns>The result of the function.</returns>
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

    /// <summary>Stops the thread after the calls in the queue.</summary>
    /// <exception cref="InfrastructureException">
    /// A call did not return in time. The whole process is then marked as unusable for UI tests.
    /// </exception>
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
