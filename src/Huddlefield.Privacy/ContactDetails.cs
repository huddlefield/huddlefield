using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using PhoneNumbers;

namespace Huddlefield.Privacy;

/// <summary>
/// Replaces emails, URLs, IP addresses, @handles and phone numbers in free text with placeholders.
/// Runs locally; nothing is sent anywhere.
/// </summary>
internal static partial class ContactDetails
{
    // Region used to read numbers written without a country code. Huddlefield v1 targets Canada.
    private const string DefaultRegion = "CA";

    private static readonly PhoneNumberUtil Phones = PhoneNumberUtil.GetInstance();

    public static string Redact(string text)
    {
        // Longest span wins when two start together (an email also looks like a URL tail).
        var spans = Find(EmailPattern(), text, "[email]")
            .Concat(Find(UrlPattern(), text, "[url]", TrimUrl))
            .Concat(Find(IpPattern(), text, "[ip]").Where(s => IPAddress.TryParse(text.AsSpan(s.Start, s.Length), out _)))
            .Concat(Find(HandlePattern(), text, "[handle]"))
            .Concat(FindPhoneNumbers(text))
            .OrderBy(s => s.Start)
            .ThenByDescending(s => s.Length);

        var result = new StringBuilder();
        var position = 0;
        foreach (var (start, length, placeholder) in spans)
        {
            if (start < position)
            {
                continue; // inside a span already replaced
            }

            result.Append(text, position, start - position).Append(placeholder);
            position = start + length;
        }

        return result.Append(text, position, text.Length - position).ToString();
    }

    private static IEnumerable<(int Start, int Length, string Placeholder)> Find(
        Regex pattern, string text, string placeholder, Func<string, int>? trimmedLength = null) =>
        pattern.Matches(text).Select(m => (m.Index, trimmedLength?.Invoke(m.Value) ?? m.Length, placeholder));

    // libphonenumber only reports numbers that are valid for a real numbering plan, so dates, times,
    // ordinals and amounts ("1250000") stay untouched.
    private static IEnumerable<(int Start, int Length, string Placeholder)> FindPhoneNumbers(string text) =>
        Phones.FindNumbers(text, DefaultRegion).Select(m => (m.Start, m.Length, "[phone]"));

    // "see https://example.com/x." — the final dot ends the sentence, not the URL.
    private static int TrimUrl(string url) => url.TrimEnd('.', ',', ';', ':', '!', '?', ')').Length;

    [GeneratedRegex(@"(?<![\w.+-])[\w.+-]+@[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)+", RegexOptions.None, 1000)]
    private static partial Regex EmailPattern();

    // Scheme or www. prefix, or a bare domain followed by a path ("linkedin.com/in/x").
    [GeneratedRegex(@"(?:\b(?:https?://|www\.)|\b[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)+(?=/))[^\s<>""']+", RegexOptions.None, 1000)]
    private static partial Regex UrlPattern();

    [GeneratedRegex(@"\b\d{1,3}(?:\.\d{1,3}){3}\b", RegexOptions.None, 1000)]
    private static partial Regex IpPattern();

    [GeneratedRegex(@"(?<![\w@.])@[A-Za-z0-9_][A-Za-z0-9_.-]*[A-Za-z0-9_]", RegexOptions.None, 1000)]
    private static partial Regex HandlePattern();
}
