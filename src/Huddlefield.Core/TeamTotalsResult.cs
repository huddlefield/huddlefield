namespace Huddlefield.Core;

/// <summary>What <see cref="TeamTotals"/> found in a period.</summary>
/// <param name="Averages">For the report; null when fewer than <see cref="TeamTotals.MinimumMeetings"/> meetings count.</param>
/// <param name="Counted">Dates of the meetings that count. For the coach only.</param>
/// <param name="LeftOut">The other meetings. For the coach only.</param>
public sealed record TeamTotalsResult(TeamAverages? Averages, IReadOnlyList<DateOnly> Counted, IReadOnlyList<LeftOutMeeting> LeftOut);
