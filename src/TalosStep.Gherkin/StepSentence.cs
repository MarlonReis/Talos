using System.Text.RegularExpressions;

namespace TalosStep.Gherkin;

/// <summary>A sentence written in code, with <c>{string}</c> for a text in quotation marks and <c>{int}</c> for a whole number.</summary>
internal static class StepSentence
{
    /// <summary>Creates the pattern of a sentence. Only the two placeholders have a meaning. Everything else is compared literally.</summary>
    /// <param name="sentence">The sentence. Spaces around it do not count.</param>
    /// <returns>A pattern that matches the whole sentence and captures its values.</returns>
    internal static Regex Pattern(string sentence)
    {
        string pattern=Regex.Escape(sentence.Trim()).Replace(@"\{string}","\"([^\"]*)\"",StringComparison.Ordinal).Replace(@"\{int}",@"([+-]?\d+)",StringComparison.Ordinal);
        return new(@"\A"+pattern+@"\z",RegexOptions.CultureInvariant);
    }
}
