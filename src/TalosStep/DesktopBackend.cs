using System.Reflection;

namespace TalosStep;

/// <summary>What a desktop backend needs to run one suite. The builder fills it; the backend only reads it.</summary>
internal sealed record DesktopRequest(Settings Settings,string[] Arguments,bool Attach,ApplicationLifecycle Lifecycle,string[] Masks,
    TimeProvider Clock,IWaitStrategy? Wait);

/// <summary>Drives real applications on one operating system. TalosStep.Windows provides the backend for Windows.</summary>
internal interface IDesktopBackend
{
    IPlanExecutor Create(DesktopRequest request);
}

/// <summary>
/// Finds the desktop backend of the current operating system. The portable library never references a backend, so it builds and runs on every
/// system. A backend is found by its fixed assembly-qualified name and only on the system it supports. Without one, a suite can still run through
/// injected sessions or an injected executor.
/// </summary>
internal static class DesktopBackends
{
    internal const string WindowsBackend="TalosStep.WindowsBackend, TalosStep.Windows";

    internal static IDesktopBackend Resolve()=>Resolve(OperatingSystem.IsWindows(),name=>Type.GetType(name,throwOnError:false));

    // The system test and the type lookup are arguments, so every branch can be tested on any system.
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
