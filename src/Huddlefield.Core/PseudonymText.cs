using System.Globalization;
using System.Text.RegularExpressions;

namespace Huddlefield.Core;

/// <summary>
/// What counts as a pseudonym in text (P1, P2…): a whole token, so P1 never matches inside P12 or MP1. An
/// underscore is a boundary (M5 close), so <c>_P5_</c> (Markdown italics) in a model's text is still P5. One
/// definition for redaction, re-identification and the checks on model answers, so they never disagree.
/// </summary>
public static partial class PseudonymText
{
    /// <summary>A whole pseudonym; group 1 holds its number.</summary>
    [GeneratedRegex(@"(?<![\p{L}\p{N}])P(\d+)(?![\p{L}\p{N}])", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    public static partial Regex Pattern();

    /// <summary>The pseudonym for <paramref name="number"/> (3 → P3); the one place the form is written.</summary>
    public static string Of(long number) => "P" + number.ToString(CultureInfo.InvariantCulture);

    /// <summary>The pseudonyms in <paramref name="text"/>, in order, repeats included.</summary>
    public static IEnumerable<string> In(string text) => Pattern().Matches(text).Select(m => m.Value);
}
