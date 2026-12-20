namespace TalosStep.Core;

/// <summary>
/// The time limits of one attempt. An instance never changes, so two suites that start from the same defaults can never change each other's limits.
/// </summary>
public sealed record RunLimits
{
    /// <summary>The longest pause allowed between two queries of the screen.</summary>
    public static readonly TimeSpan LongestPoll = TimeSpan.FromMilliseconds(200);

    /// <summary>The longest value allowed for an opening, step or attempt limit.</summary>
    public static readonly TimeSpan LongestLimit = TimeSpan.FromHours(24);

    /// <summary>Time to open the application window. The default is 30 seconds.</summary>
    public TimeSpan Open { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Time for one step, including its retries. The default is 10 seconds.</summary>
    public TimeSpan Step { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>Time for the whole attempt. The default is 120 seconds.</summary>
    public TimeSpan Attempt { get; init; } = TimeSpan.FromSeconds(120);

    /// <summary>The pause between two queries. The default is 150 milliseconds and the longest allowed is 200.</summary>
    public TimeSpan Poll { get; init; } = TimeSpan.FromMilliseconds(150);

    public static bool IsLimit(TimeSpan value) => value > TimeSpan.Zero && value <= LongestLimit;

    public static bool IsPoll(TimeSpan value) => value > TimeSpan.Zero && value <= LongestPoll;

    /// <summary>The shorter of two times. A wait or a step uses it so it never gets more time than what is left.</summary>
    internal static TimeSpan Shorter(TimeSpan first, TimeSpan second) => TimeSpan.FromTicks(Math.Min(first.Ticks, second.Ticks));

    /// <summary>The names of every limit that is out of range, in a fixed order. An empty list means the limits are valid.</summary>
    public string[] Problems()
    {
        var problems = new List<string>();
        if (!IsLimit(Open)) problems.Add("open");
        if (!IsLimit(Step)) problems.Add("step");
        if (!IsLimit(Attempt)) problems.Add("attempt");
        if (!IsPoll(Poll)) problems.Add("poll");
        return [.. problems];
    }
}
