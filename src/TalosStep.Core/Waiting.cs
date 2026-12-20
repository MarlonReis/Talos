namespace TalosStep.Core;

/// <summary>
/// Decides how long to pause before the next query of a step. A new strategy extends the engine without changing it.
/// </summary>
public interface IWaitStrategy
{
    /// <summary>The pause after query number <paramref name="check"/> (the first query is 1). The result must be above zero and at most <paramref name="interval"/>.</summary>
    TimeSpan Next(int check, TimeSpan interval);
}

/// <summary>Waits the configured interval every time. This is the default.</summary>
public sealed class FixedWait : IWaitStrategy
{
    public TimeSpan Next(int check, TimeSpan interval) => interval;
}
