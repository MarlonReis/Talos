using System.Globalization;
using System.Text.RegularExpressions;

namespace TalosStep.Core;

/// <summary>
/// The stable identity of one attempt: which run, which case and which try. Its text form is safe to use as a folder path on every
/// system.
/// </summary>
/// <remarks>
/// <para>
/// Two instances with the same three values are equal. The identity names the evidence folder and is part of every <see
/// cref="RunResult"/>.
/// </para>
/// <para>
/// <b>Tip:</b> Use the ID of the test case in your test management tool as the case ID, for example <c>XML-001</c>. The evidence folder
/// is then easy to find.
/// </para>
/// </remarks>
/// <example>
/// Create an identity and use it as a relative folder.
/// <code language="csharp">
/// var attempt = new AttemptId("nightly-42", "XML-001", 1);
/// Console.WriteLine(attempt);   // nightly-42/XML-001/attempt-01
/// </code>
/// </example>
public sealed record AttemptId
{
    /// <summary>The run this attempt belongs to. It follows the rules of <see cref="Validate"/>.</summary>
    public string RunId { get; }

    /// <summary>The test case this attempt runs, for example <c>XML-001</c>. It follows the rules of <see cref="Validate"/>.</summary>
    public string CaseId { get; }

    /// <summary>The number of the try, starting at 1. A repeated case gets the next number.</summary>
    public int Number { get; }

    /// <summary>Creates an identity and checks that every part is safe as a file name.</summary>
    /// <param name="runId">The run. See <see cref="Validate"/> for the accepted characters.</param>
    /// <param name="caseId">The test case. See <see cref="Validate"/> for the accepted characters.</param>
    /// <param name="number">The number of the try. The first try is 1.</param>
    /// <exception cref="ArgumentException"><paramref name="runId"/> or <paramref name="caseId"/> is blank or not a safe file name.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="number"/> is zero or negative.</exception>
    public AttemptId(string runId, string caseId, int number)
    {
        RunId = Validate(runId);
        CaseId = Validate(caseId);
        Number = number > 0 ? number : throw new ArgumentOutOfRangeException(nameof(number));
    }

    /// <summary>Checks that a text can be used as a file or folder name on every system, and returns it unchanged.</summary>
    /// <param name="value">
    /// The text to check. It has 1 to 100 characters: ASCII letters, digits, <c>.</c>, <c>_</c> and <c>-</c>. It starts with a letter
    /// or digit and does not end with a dot.
    /// </param>
    /// <returns>The same text, so the call can be used inside an assignment.</returns>
    /// <exception cref="ArgumentException">
    /// The text is blank, has another character, is too long or is a reserved Windows device name such as <c>CON</c> or <c>LPT1</c>.
    /// </exception>
    /// <remarks>
    /// <b>Tip:</b> Call it early for names that come from data, such as a screenshot name. The error then points at the bad name and
    /// not at a failed write.
    /// </remarks>
    /// <example>
    /// Accept a safe name and refuse a path.
    /// <code language="csharp">
    /// string name = AttemptId.Validate("after-save");   // returns "after-save"
    /// // AttemptId.Validate("../secret") throws ArgumentException.
    /// </code>
    /// </example>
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

    /// <summary>The identity as a relative path that is the same in every culture.</summary>
    /// <returns>Text in the form <c>{RunId}/{CaseId}/attempt-{Number}</c>, with at least two digits in the number.</returns>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture,
        $"{RunId}/{CaseId}/attempt-{Number:D2}");
}
