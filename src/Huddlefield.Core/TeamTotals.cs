namespace Huddlefield.Core;

/// <summary>
/// Team averages the coach may give to others, such as management (ADR 0020). Rule 5 in code: a meeting counts only when
/// everyone in it agreed to share it.
/// </summary>
/// <remarks>Consent form v4 promises both minimums, so lowering one needs a new form.</remarks>
public static class TeamTotals
{
    /// <summary>The fewest people who must have spoken in a meeting.</summary>
    public const int MinimumPeople = 5;

    /// <summary>
    /// The fewest meetings a report may cover, each on a different day. Days, because an edited or re-exported transcript
    /// is stored as another meeting, and copies of one meeting must not make up the minimum.
    /// </summary>
    public const int MinimumMeetings = 3;

    /// <param name="meetings">Every stored meeting in the period.</param>
    /// <param name="consents">Person id → that person's newest consent record; absent means none.</param>
    public static TeamTotalsResult Calculate(
        IReadOnlyList<MeetingNumbers> meetings, IReadOnlyDictionary<Guid, ConsentRecord> consents)
    {
        ArgumentNullException.ThrowIfNull(meetings);
        ArgumentNullException.ThrowIfNull(consents);

        var counted = new List<MeetingNumbers>();
        var leftOut = new List<LeftOutMeeting>();
        foreach (var meeting in meetings)
        {
            var withoutConsent = meeting.Speakers
                .Where(s => !MayShare(consents.GetValueOrDefault(s.PersonId)))
                .Select(s => s.PersonId)
                .ToList();
            var reasons = new List<LeftOutReason>();
            if (!meeting.Complete)
            {
                reasons.Add(LeftOutReason.SomeoneRemoved);
            }

            if (meeting.Speakers.Count(s => s.Words > 0) < MinimumPeople)
            {
                reasons.Add(LeftOutReason.TooFewPeople);
            }

            if (meeting.LengthSeconds is not > 0)
            {
                reasons.Add(LeftOutReason.NoLength);
            }

            if (withoutConsent.Count > 0)
            {
                reasons.Add(LeftOutReason.NoConsent);
            }

            if (reasons.Count == 0)
            {
                counted.Add(meeting);
            }
            else
            {
                leftOut.Add(new LeftOutMeeting(meeting.HeldOn, reasons, withoutConsent));
            }
        }

        return new TeamTotalsResult(
            counted.Select(m => m.HeldOn).Distinct().Count() >= MinimumMeetings ? Average(counted) : null, [.. counted.Select(m => m.HeldOn)], leftOut);
    }

    // The person's own choice on a form that asks about sharing; a coach can't attest it. Group too: that is the
    // agreement to be counted in team numbers at all.
    private static bool MayShare(ConsentRecord? record) =>
        record is { Method: ConsentMethod.SignedForm or ConsentMethod.Verbal }
        && ConsentFormVersion.Covers(record.TemplateVersion, ConsentFormVersion.FirstCoveringSharedTotals)
        && record.Scopes.Contains(ConsentScope.ShareTotals)
        && record.Scopes.Contains(ConsentScope.Group);

    // Rates over all the meeting time together, so a long meeting weighs more than a short one.
    private static TeamAverages Average(List<MeetingNumbers> meetings)
    {
        var minutes = meetings.Sum(m => m.LengthSeconds!.Value) / 60;
        var speakers = meetings.SelectMany(m => m.Speakers).ToList();
        return new TeamAverages(
            minutes / meetings.Count,
            Per10Minutes(speakers.Sum(s => s.Turns)),
            Per10Minutes(speakers.Sum(s => s.Interruptions)),
            Per10Minutes(speakers.Sum(s => s.Questions)));

        double Per10Minutes(int total) => total / minutes * 10;
    }
}
