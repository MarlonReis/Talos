using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace TalosStep;

/// <summary>
/// What happens when a control changes or fails while an action is being delivered. Before any input was sent, a transient failure
/// is only a reason to look again. After input was sent the outcome is unknown, so the step is reported as DispatchUnknown and is never repeated.
/// </summary>
internal static class Delivery
{
    /// <summary>Records that input left the framework, so a later failure cannot be retried safely.</summary>
    internal sealed class InputSent
    {
        public bool Value {get;private set;}
        public void Mark()=>Value=true;
    }

    // A control that disappears while it is inspected is simply not ready yet.
    internal static bool Guarded(Func<bool> attempt)
    {
        try { return attempt(); }
        catch(ElementNotAvailableException) { return false; }
    }

    // Only these failures mean the control changed under us. Anything else is a defect and must surface.
    internal static bool IsTransient(Exception ex)=>ex is ElementNotAvailableException or COMException or ElementNotEnabledException;

    // After input was sent the outcome is unknown, so the step must never be repeated.
    internal static Probe AfterFailure(bool sent)=>sent ? Probe.DispatchUnknown : Probe.Retry;

    internal static Probe Translate(Func<Probe> body,InputSent sent)
    {
        try { return body(); }
        catch(Exception ex) when (IsTransient(ex)) { return AfterFailure(sent.Value); }
    }
}
