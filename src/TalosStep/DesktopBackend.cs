using System.Reflection;

namespace TalosStep;

/// <summary>What a desktop backend needs to run one suite. The builder fills it; the backend only reads it.</summary>
/// <param name="Settings">The checked settings of the suite.</param>
/// <param name="Arguments">The command-line arguments of the application.</param>
/// <param name="Attach">True to use a window that is already open. False to start the application.</param>
/// <param name="Lifecycle">What runs around the application.</param>
/// <param name="Masks">The automation IDs of the controls to hide in the evidence.</param>
/// <param name="Clock">The source of time.</param>
/// <param name="Wait">Chooses the pause between two queries, or null for the default.</param>
internal sealed record DesktopRequest(Settings Settings,string[] Arguments,bool Attach,ApplicationLifecycle Lifecycle,string[] Masks,
    TimeProvider Clock,IWaitStrategy? Wait)
{
    /// <summary>Follows each attempt while it runs, or null.</summary>
    public IRunObserver? Observer {get;init;}
}

/// <summary>Drives real applications on one operating system. TalosStep.Windows provides the backend for Windows.</summary>
/// <remarks><b>Tip:</b> A backend for another system is a new package with its own implementation. The fluent API does not change.</remarks>
internal interface IDesktopBackend
{
    /// <summary>Creates the executor of one suite. It opens nothing.</summary>
    /// <param name="request">What the suite needs.</param>
    /// <returns>The executor.</returns>
    IPlanExecutor Create(DesktopRequest request);
}

/// <summary>
/// Finds the desktop backend of the current operating system. The portable library never references a backend, so it builds and runs on every
/// system. A backend is found by its fixed assembly-qualified name and only on the system it supports. Without one, a suite can still run through
/// injected sessions or an injected executor.
/// </summary>
internal static class DesktopBackends
{
    /// <summary>The assembly-qualified name of the Windows backend.</summary>
    internal const string WindowsBackend="TalosStep.WindowsBackend, TalosStep.Windows";

    /// <summary>Finds the backend of the current system.</summary>
    /// <returns>The backend.</returns>
    /// <exception cref="PlatformNotSupportedException">The system has no backend.</exception>
    /// <exception cref="InvalidOperationException">The <c>TalosStep.Windows</c> package is not referenced.</exception>
    internal static IDesktopBackend Resolve()=>Resolve(OperatingSystem.IsWindows(),name=>Type.GetType(name,throwOnError:false));

    // The system test and the type lookup are arguments, so every branch can be tested on any system.
    /// <summary>Finds the backend for given facts about the system.</summary>
    /// <param name="windows">True when the system is Windows.</param>
    /// <param name="find">Finds a type by its assembly-qualified name, or returns null.</param>
    /// <returns>The backend.</returns>
    /// <exception cref="PlatformNotSupportedException"><paramref name="windows"/> is false.</exception>
    /// <exception cref="InvalidOperationException">The type is missing or is not a backend.</exception>
    internal static IDesktopBackend Resolve(bool windows,Func<string,Type?> find)
    {
        if(!windows)
            throw new PlatformNotSupportedException("TalosStep drives desktop applications only on Windows. On this system, run plans through WithSessions or WithExecutor.");
        var type=find(WindowsBackend);
        if(type==null || !typeof(IDesktopBackend).IsAssignableFrom(type))
            throw new InvalidOperationException("The Windows desktop backend is missing. Reference the TalosStep.Windows package.");
        return (IDesktopBackend)Activator.CreateInstance(type,nonPublic:true)!;
    }
}
