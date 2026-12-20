namespace TalosStep.Quality;

/// <summary>Stable codes and English texts for every reason the coverage check can refuse a run.</summary>
public static class CoverageDiagnostics
{
    public const string ReportMissing = "COV001";
    public const string ReportStale = "COV002";
    public const string ReportInvalid = "COV003";
    public const string ReportEmpty = "COV004";
    public const string StartMarkerMissing = "COV005";
    public const string ModuleMissing = "COV006";

    /// <summary>Builds the message. The text never depends on the current culture.</summary>
    public static string Describe(string code, string text) => code + ": " + text;

    public static InvalidDataException Failure(string code, string text) => new(Describe(code, text));
}

/// <summary>The measured outcome of one metric. "NotApplicable" is allowed only when the inventory proves the category is absent.</summary>
public static class MetricStatus
{
    public const string Passed = "Passed";
    public const string Failed = "Failed";
    public const string NotApplicable = "NotApplicable";

    /// <summary>
    /// Decides the status without rounding. A metric with no items is only "NotApplicable" when the inventory also has none.
    /// An empty measurement for an inventory that has items is a failure, because nothing was proven.
    /// </summary>
    public static string Decide(long covered, long total, long inventoryItems)
    {
        if (total == 0) return inventoryItems == 0 ? NotApplicable : Failed;
        return covered == total ? Passed : Failed;
    }
}

/// <summary>The share of applicable requirements that have a passing test. It is reported apart from code coverage.</summary>
public sealed record RequirementCoverage(int Applicable, int Tested)
{
    public int Missing => Applicable - Tested;
    public bool Complete => Applicable > 0 && Tested == Applicable;
}
