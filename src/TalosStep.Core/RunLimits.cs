namespace TalosStep.Core;

/// <summary>
/// The time limits of one attempt. An instance never changes, so two suites that start from the same defaults can never change each other's limits.
/// </summary>
/// <remarks>
/// <para>
/// A value out of its range can be stored, but <see cref="PlanRunner"/> refuses it with <see cref="ArgumentException"/>. Call <see
/// cref="Problems"/> to check first.
/// </para>
/// <para><b>Tip:</b> Give the attempt more time than the sum of its slow steps. A step never gets more time than the attempt has left.</para>
/// </remarks>
/// <example>
/// Start from the defaults and change one limit.
/// <code language="csharp">
/// var limits = new RunLimits { Step = TimeSpan.FromSeconds(20) };
/// string[] problems = limits.Problems();   // empty: every limit is valid
/// </code>
/// </example>
public sealed record RunLimits
{
    /// <summary>The longest pause allowed between two queries of the screen.</summary>
    public static readonly TimeSpan LongestPoll = TimeSpan.FromMilliseconds(200);

    /// <summary>The longest value allowed for an opening, step or attempt limit.</summary>
    public static readonly TimeSpan LongestLimit = TimeSpan.FromHours(24);

    /// <summary>The time to open the application window. Above zero and at most 24 hours. The default is 30 seconds.</summary>
    public TimeSpan Open { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>The time for one step, including its retries. Above zero and at most 24 hours. The default is 10 seconds.</summary>
    public TimeSpan Step { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>The time for the whole attempt. Above zero and at most 24 hours. The default is 120 seconds.</summary>
    public TimeSpan Attempt { get; init; } = TimeSpan.FromSeconds(120);

    /// <summary>The pause between two queries. Above zero and at most 200 milliseconds. The default is 150 milliseconds.</summary>
    public TimeSpan Poll { get; init; } = TimeSpan.FromMilliseconds(150);

    /// <summary>Tells whether a time is valid for <see cref="Open"/>, <see cref="Step"/> or <see cref="Attempt"/>.</summary>
    /// <param name="value">The time to check.</param>
    /// <returns>True when it is above zero and at most <see cref="LongestLimit"/>.</returns>
    public static bool IsLimit(TimeSpan value) => value > TimeSpan.Zero && value <= LongestLimit;

    /// <summary>Tells whether a time is valid for <see cref="Poll"/>.</summary>
    /// <param name="value">The time to check.</param>
    /// <returns>True when it is above zero and at most <see cref="LongestPoll"/>.</returns>
    public static bool IsPoll(TimeSpan value) => value > TimeSpan.Zero && value <= LongestPoll;

    /// <summary>The shorter of two times. A wait or a step uses it so it never gets more time than what is left.</summary>
    /// <param name="first">One time.</param>
    /// <param name="second">The other time.</param>
    /// <returns>The shorter one.</returns>
    internal static TimeSpan Shorter(TimeSpan first, TimeSpan second) => TimeSpan.FromTicks(Math.Min(first.Ticks, second.Ticks));

    /// <summary>Lists the limits that are out of range.</summary>
    /// <returns>
    /// The names <c>open</c>, <c>step</c>, <c>attempt</c> and <c>poll</c> of the invalid limits, in that order. An empty array means
    /// that every limit is valid.
    /// </returns>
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
