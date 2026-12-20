using System.Globalization;
using System.Text.RegularExpressions;

namespace TalosStep.Core;

/// <summary>Stable identity for one case in one run. Safe as an artifact path.</summary>
public sealed record AttemptId
{
    public string RunId { get; }
    public string CaseId { get; }
    public int Number { get; }

    public AttemptId(string runId, string caseId, int number)
    {
        RunId = Validate(runId);
        CaseId = Validate(caseId);
        Number = number > 0 ? number : throw new ArgumentOutOfRangeException(nameof(number));
    }

    public static string Validate(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        if (!Regex.IsMatch(value, @"\A[A-Za-z0-9][A-Za-z0-9._-]{0,99}\z") ||
            value.EndsWith('.') ||
            Regex.IsMatch(value, @"\A(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|\z)",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            throw new ArgumentException("Unsafe artifact identifier.", nameof(value));
        return value;
    }

    public override string ToString() => string.Create(CultureInfo.InvariantCulture,
        $"{RunId}/{CaseId}/attempt-{Number:D2}");
}
