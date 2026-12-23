namespace TalosStep;

/// <summary>The desktop backend for Windows. The portable library finds it by name; see <see cref="DesktopBackends"/>.</summary>
internal sealed class WindowsBackend : IDesktopBackend
{
    /// <inheritdoc/>
    public IPlanExecutor Create(DesktopRequest request)=>new WindowsExecutor(request.Settings,request.Arguments,request.Attach,request.Lifecycle,
        request.Masks,request.Clock,request.Wait) {Observer=request.Observer};
}
