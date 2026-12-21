namespace TalosStep.Core;

/// <summary>
/// Decides how long to pause before the next query of a step. A new strategy extends the engine without changing it.
/// </summary>
/// <remarks>
/// <b>Tip:</b> A strategy can only make the pause shorter than the interval. Set the interval to the longest pause you want and return
/// less for the first queries.
/// </remarks>
/// <example>
/// Ask quickly at first and slow down to the interval.
/// <code language="csharp">
/// public sealed class GrowingWait : IWaitStrategy
/// {
///     public TimeSpan Next(int check, TimeSpan interval)
///     {
///         var pause = TimeSpan.FromMilliseconds(20 * check);
///         return pause &lt; interval ? pause : interval;
///     }
/// }
/// </code>
/// </example>
public interface IWaitStrategy
{
    /// <summary>Returns the pause before the next query.</summary>
    /// <param name="check">The number of queries already made in this step. After the first query it is 1.</param>
    /// <param name="interval">The configured interval and the longest pause allowed.</param>
    /// <returns>
    /// A time above zero and at most <paramref name="interval"/>. Any other value fails the step with <see
    /// cref="InvalidOperationException"/>.
    /// </returns>
    TimeSpan Next(int check, TimeSpan interval);
}

/// <summary>Waits the configured interval every time. This is the default.</summary>
public sealed class FixedWait : IWaitStrategy
{
    /// <inheritdoc/>
    public TimeSpan Next(int check, TimeSpan interval) => interval;
}
