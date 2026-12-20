namespace TalosStep.Lifecycle;

/// <summary>
/// Keeps the errors of one attempt. The first failure is the cause and is thrown as it happened. Every later failure is kept with it, so a
/// failure while cleaning up never hides the failure of the test. If only later errors exist, the first of them becomes the cause.
/// The ledger returns the error and the caller throws it, so the original stack trace is kept at the one place that rethrows.
/// </summary>
internal sealed class ErrorLedger
{
    private Exception? _primary;
    private readonly List<Exception> _secondary = [];

    public bool HasPrimary => _primary != null;

    public void Record(Exception failure)
    {
        if (_primary is null) _primary = failure;
        else _secondary.Add(failure);
    }

    /// <summary>Adds an error that is never the cause, for example one raised by an event handler of the caller.</summary>
    public void AddSecondary(Exception failure) => _secondary.Add(failure);

    /// <summary>The error to report, with every later error in Data["SecondaryErrors"], or null when nothing failed.</summary>
    public Exception? Consolidate()
    {
        if (_primary == null && _secondary.Count > 0)
        {
            _primary = _secondary[0];
            _secondary.RemoveAt(0);
        }
        if (_primary is not null && _secondary.Count > 0) _primary.Data["SecondaryErrors"] = _secondary.ToArray();
        return _primary;
    }
}
