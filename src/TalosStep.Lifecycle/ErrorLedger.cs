namespace TalosStep.Lifecycle;

/// <summary>
/// Keeps the errors of one attempt. The first failure is the cause and is thrown as it happened. Every later failure is kept with it, so a
/// failure while cleaning up never hides the failure of the test. If only later errors exist, the first of them becomes the cause.
/// The ledger returns the error and the caller throws it, so the original stack trace is kept at the one place that rethrows.
/// </summary>
internal sealed class ErrorLedger
{
    /// <summary>The cause, or null while nothing failed.</summary>
    private Exception? _primary;
    /// <summary>The other failures, in order.</summary>
    private readonly List<Exception> _secondary = [];

    /// <summary>True after the first call to <see cref="Record"/>.</summary>
    public bool HasPrimary => _primary != null;

    /// <summary>Adds a failure. The first one becomes the cause.</summary>
    /// <param name="failure">The failure to keep.</param>
    public void Record(Exception failure)
    {
        if (_primary is null) _primary = failure;
        else _secondary.Add(failure);
    }

    /// <summary>Adds an error that is never the cause, for example one raised by an event handler of the caller.</summary>
    /// <param name="failure">The failure to keep.</param>
    public void AddSecondary(Exception failure) => _secondary.Add(failure);

    /// <summary>The error to report, with every later error in Data["SecondaryErrors"], or null when nothing failed.</summary>
    /// <returns>The cause, or null.</returns>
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
