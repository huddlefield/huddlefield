using System.Globalization;
using Huddlefield.Core;
using Huddlefield.Reports;
using Huddlefield.Store;

namespace Huddlefield.Cli;

/// <summary>
/// <c>huddlefield totals --team &lt;t&gt; --from &lt;date&gt; --to &lt;date&gt;</c>: team averages the coach may give to
/// others, such as management (ADR 0020), from stored numbers and never a model. The report alone goes to the output;
/// which meetings count or are left out, and why, goes to the error stream, so a redirected file holds only what may
/// be shared.
/// </summary>
public static class TotalsCommand
{
    /// <param name="team">The team's workspace.</param>
    /// <param name="from">First day of the period (yyyy-mm-dd).</param>
    /// <param name="to">Last day of the period (yyyy-mm-dd), not in the future.</param>
    /// <param name="databasePath">The local store.</param>
    /// <param name="output">Receives the report, and nothing else.</param>
    /// <param name="error">Receives the notes for the coach, and errors.</param>
    /// <param name="cancellationToken">Cancels the database work.</param>
    public static async Task<int> RunAsync(
        string team, string from, string to, string databasePath, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        if (await ParseAsync("--from", from, error).ConfigureAwait(false) is not { } first
            || await ParseAsync("--to", to, error).ConfigureAwait(false) is not { } last)
        {
            return 1;
        }

        if (first > last)
        {
            await error.WriteLineAsync($"--from {from} is after --to {to}.").ConfigureAwait(false);
            return 1;
        }

        if (last > DateOnly.FromDateTime(DateTime.Now))
        {
            await error.WriteLineAsync($"--to {to} is in the future: give a day up to today.").ConfigureAwait(false);
            return 1;
        }

        return await WorkspaceAccess.WithWorkspaceAsync(team, databasePath, error, async (database, workspace) =>
        {
            // Consent is read after the numbers, so a withdrawal recorded in between still counts.
            var sessions = await MetricsCatalog.PeriodAsync(database, workspace, first, last, cancellationToken).ConfigureAwait(false);
            var consents = await ConsentStore.CurrentAsync(database, workspace, cancellationToken).ConfigureAwait(false);
            var people = await PersonStore.ListAsync(database, workspace, cancellationToken).ConfigureAwait(false);
            var result = TeamTotals.Calculate([.. sessions.Select(ToMeeting)], consents);

            await WriteNotesAsync(result, people, error).ConfigureAwait(false);
            var days = result.Counted.Distinct().Count();
            if (days < result.Counted.Count)
            {
                await error.WriteLineAsync(
                    "Warning: several of these meetings are on the same day. If you analyzed two versions of one transcript, that meeting counts twice.")
                    .ConfigureAwait(false);
            }

            if (result.Averages is null)
            {
                await error.WriteLineAsync(
                    $"No report: it needs at least {TeamTotals.MinimumMeetings} meetings that count, on different days, and this period has {Number(result.Counted.Count)} on {Number(days)} {(days == 1 ? "day" : "days")}.")
                    .ConfigureAwait(false);
                return 1;
            }

            if (result.Counted.Contains(first) || result.Counted.Contains(last))
            {
                await error.WriteLineAsync(
                    "Warning: the period starts or ends on the day of a meeting, and the report shows the period. Pick other days, so it gives no meeting date away.")
                    .ConfigureAwait(false);
            }

            await error.WriteLineAsync(
                "Don't share reports whose periods overlap: comparing them can show the numbers of a single meeting.").ConfigureAwait(false);
            await output.WriteAsync(TotalsReport.Render(workspace.Name, first, last, result.Averages)).ConfigureAwait(false);
            return 0;
        }, cancellationToken).ConfigureAwait(false);
    }

    private static MeetingNumbers ToMeeting(SessionMetrics session) => new(
        session.HeldOn, session.Complete, session.LengthSeconds,
        [.. session.Rows.Select(r => new MeetingSpeaker(r.PersonId, r.Words, r.Turns, r.InterruptionsGiven, r.Questions))]);

    private static async Task WriteNotesAsync(TeamTotalsResult result, IReadOnlyList<Person> people, TextWriter error)
    {
        await error.WriteLineAsync("For you only, not part of the report:").ConfigureAwait(false);
        await error.WriteLineAsync(
            $"- Meetings that count: {(result.Counted.Count == 0 ? "none" : string.Join(", ", result.Counted.Select(Date)))}").ConfigureAwait(false);
        foreach (var meeting in result.LeftOut)
        {
            await error.WriteLineAsync(
                $"- Left out, {Date(meeting.HeldOn)}: {string.Join("; ", meeting.Reasons.Select(r => Describe(r, meeting, people)))}").ConfigureAwait(false);
        }
    }

    private static string Describe(LeftOutReason reason, LeftOutMeeting meeting, IReadOnlyList<Person> people) => reason switch
    {
        LeftOutReason.TooFewPeople => $"fewer than {TeamTotals.MinimumPeople} people spoke or are still stored",
        LeftOutReason.SomeoneRemoved => "someone in it has withdrawn, so their numbers are gone",
        LeftOutReason.NoLength => "its length isn't stored; run analyze on the file again (free without --lens)",
        LeftOutReason.NoConsent =>
            $"needs {ConsentNames.Of(ConsentScope.Group)} and {ConsentNames.Of(ConsentScope.ShareTotals)} on form v{ConsentFormVersion.FirstCoveringSharedTotals} "
            + $"or later, agreed by the person: {string.Join(", ", people.Where(p => meeting.WithoutConsent.Contains(p.Id)).Select(WorkspaceAccess.Describe))}",
        _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, null),
    };

    private static async Task<DateOnly?> ParseAsync(string option, string value, TextWriter error)
    {
        if (DateOnly.TryParseExact(value?.Trim(), DateOption.Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return date;
        }

        await error.WriteLineAsync($"Invalid {option} '{value}': use yyyy-mm-dd, e.g. 2026-10-21.").ConfigureAwait(false);
        return null;
    }

    private static string Date(DateOnly date) => date.ToString(DateOption.Format, CultureInfo.InvariantCulture);

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}
