using System.Text;
using Huddlefield.Core;
using static System.FormattableString;

namespace Huddlefield.Reports;

/// <summary>
/// The page a coach may give to the people consent form v4 names, such as management (ADR 0020): averages only. What was
/// left out is told to the coach on screen, never here.
/// </summary>
public static class TotalsReport
{
    /// <param name="team">The team's name.</param>
    /// <param name="from">First day of the period, as the coach gave it; not taken from the meetings.</param>
    /// <param name="to">Last day of the period, likewise.</param>
    /// <param name="averages">The averages.</param>
    public static string Render(string team, DateOnly from, DateOnly to, TeamAverages averages)
    {
        ArgumentNullException.ThrowIfNull(team);
        ArgumentNullException.ThrowIfNull(averages);
        return new StringBuilder()
            .Append(Invariant($"# Team averages: {team}\n\n"))
            .Append(Invariant($"Period: {from:yyyy-MM-dd} to {to:yyyy-MM-dd}\n\n"))
            .Append("| Average | Value |\n|---|---:|\n")
            .Append(Invariant($"| Meeting length | {averages.MeetingMinutes:0} min |\n"))
            .Append(Invariant($"| Turns per 10 minutes | {averages.TurnsPer10Minutes:0.0} |\n"))
            .Append(Invariant($"| Interruptions per 10 minutes | {averages.InterruptionsPer10Minutes:0.0} |\n"))
            .Append(Invariant($"| Questions per 10 minutes | {averages.QuestionsPer10Minutes:0.0} |\n\n"))
            .Append(Invariant($"Covers at least {TeamTotals.MinimumMeetings} meetings. It includes only meetings where at least "))
            .Append(Invariant($"{TeamTotals.MinimumPeople} people spoke and every one of them agreed to share team averages, so it may not cover every meeting in the period.\n\n"))
            .Append("A turn is one person speaking until someone else does. An interruption is starting to speak while someone else still is. ")
            .Append("The numbers come from the transcripts' timing and describe the team as a whole; none of them is good or bad by itself.\n\n---\n\n")
            .Append(MarkdownReport.IntendedUse).Append('\n')
            .ToString();
    }
}
