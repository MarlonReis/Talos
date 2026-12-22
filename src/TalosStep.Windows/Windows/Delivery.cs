using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace TalosStep;

/// <summary>
/// What happens when a control changes or fails while an action is being delivered. Before any input was sent, a transient failure
/// is only a reason to look again. After input was sent the outcome is unknown, so the step is reported as DispatchUnknown and is never repeated.
/// </summary>
/// <remarks>
/// <para>What a transient failure means:</para>
/// <code language="text">
/// look for the control --> decide --> mark as sent --> send
/// |---------- Retry ----------------|--- DispatchUnknown ---|
/// </code>
/// </remarks>
internal static class Delivery
{
    /// <summary>Records that input left the framework, so a later failure cannot be retried safely.</summary>
    internal sealed class InputSent
    {
        /// <summary>True after input was sent.</summary>
        public bool Value {get;private set;}

        /// <summary>Records the input. The driver calls it just before it sends.</summary>
        public void Mark()=>Value=true;
    }

    // A control that disappears while it is inspected is simply not ready yet.
    /// <summary>Runs a check that may meet a control that is disappearing.</summary>
    /// <param name="attempt">The check.</param>
    /// <returns>The result of the check, or false when a control disappeared.</returns>
    internal static bool Guarded(Func<bool> attempt)
    {
        try { return attempt(); }
        catch(ElementNotAvailableException) { return false; }
    }

    // Only these failures mean the control changed under us. Anything else is a defect and must surface.
    /// <summary>Tells whether a failure means that the control changed while it was used.</summary>
    /// <param name="ex">The failure.</param>
    /// <returns>True for a control that is gone or disabled, or for a COM error.</returns>
    internal static bool IsTransient(Exception ex)=>ex is ElementNotAvailableException or COMException or ElementNotEnabledException;

    // After input was sent the outcome is unknown, so the step must never be repeated.
    /// <summary>Chooses the answer after a transient failure.</summary>
    /// <param name="sent">True when input was sent.</param>
    /// <returns><see cref="Probe.DispatchUnknown"/> when input was sent. Otherwise <see cref="Probe.Retry"/>.</returns>
    internal static Probe AfterFailure(bool sent)=>sent ? Probe.DispatchUnknown : Probe.Retry;

    /// <summary>Runs one query and turns a transient failure into an answer.</summary>
    /// <param name="body">The query.</param>
    /// <param name="sent">Records whether input was sent.</param>
    /// <returns>The answer of the query, or the one that the failure stands for.</returns>
    internal static Probe Translate(Func<Probe> body,InputSent sent)
    {
        try { return body(); }
        catch(Exception ex) when (IsTransient(ex)) { return AfterFailure(sent.Value); }
    }
}
