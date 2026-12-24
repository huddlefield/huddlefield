using System.Globalization;

namespace Huddlefield.Cli;

/// <summary>
/// <c>--date yyyy-mm-dd</c> as the <c>consent</c> commands and <c>analyze</c> use it: today when left out, never in the
/// future.
/// </summary>
internal static class DateOption
{
    public const string Format = "yyyy-MM-dd";

    /// <summary>The date, or null after telling the user what is wrong with it.</summary>
    /// <param name="date">The option's value, or null.</param>
    /// <param name="error">Receives the problem.</param>
    /// <param name="meaning">What the date is, for the message, e.g. "the date the meeting took place".</param>
    public static async Task<DateOnly?> ParseAsync(string? date, TextWriter error, string meaning)
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        if (string.IsNullOrWhiteSpace(date))
        {
            return today;
        }

        if (!DateOnly.TryParseExact(date.Trim(), Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            await error.WriteLineAsync($"Invalid --date '{date}': use yyyy-mm-dd, e.g. 2026-10-21.").ConfigureAwait(false);
            return null;
        }

        if (parsed > today)
        {
            await error.WriteLineAsync($"--date {date} is in the future: give {meaning}.").ConfigureAwait(false);
            return null;
        }

        return parsed;
    }
}
