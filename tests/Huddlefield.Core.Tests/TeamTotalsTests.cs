namespace Huddlefield.Core.Tests;

/// <summary>Which meetings count in the shared team averages, and how they are averaged (ADR 0020).</summary>
public class TeamTotalsTests
{
    private static readonly Guid[] People = [.. Enumerable.Range(0, 5).Select(_ => Guid.NewGuid())];

    private static ConsentRecord Record(
        Guid person, ConsentMethod method = ConsentMethod.SignedForm, string? template = "v4", params ConsentScope[] scopes) =>
        new(Guid.NewGuid(), person, method,
            new HashSet<ConsentScope>(scopes.Length > 0 ? scopes : [ConsentScope.Group, ConsentScope.ShareTotals]),
            new DateOnly(2026, 10, 1), DateTimeOffset.UnixEpoch, "coach", template, null, null, null);

    private static Dictionary<Guid, ConsentRecord> Consents() => People.ToDictionary(p => p, p => Record(p));

    private static MeetingNumbers Meeting(int day, double? minutes = 10, int people = 5, int turnsEach = 2) => new(
        new DateOnly(2026, 10, day), true, minutes * 60,
        [.. People.Take(people).Select(p => new MeetingSpeaker(p, 20, turnsEach, 1, 0))]);

    [Fact]
    public void ThreeMeetingsOfFivePeople_AreAveraged()
    {
        var result = TeamTotals.Calculate([Meeting(1), Meeting(2), Meeting(3)], Consents());

        Assert.Equal(new TeamAverages(10, 10, 5, 0), result.Averages);
        Assert.Equal(3, result.Counted.Count);
        Assert.Empty(result.LeftOut);
    }

    [Fact]
    public void TwoMeetings_GiveNoAverages()
    {
        var result = TeamTotals.Calculate([Meeting(1), Meeting(2)], Consents());

        Assert.Null(result.Averages);
        Assert.Equal(2, result.Counted.Count);
    }

    [Fact]
    public void ThreeMeetingsOnTwoDays_GiveNoAverages()
    {
        // Copies of one transcript are stored as separate meetings with the same date.
        var result = TeamTotals.Calculate([Meeting(1), Meeting(1), Meeting(2)], Consents());

        Assert.Null(result.Averages);
        Assert.Equal(3, result.Counted.Count);
    }

    [Fact]
    public void ALongMeeting_WeighsMoreThanAShortOne()
    {
        // 10 + 10 + 40 minutes; 10 + 10 + 160 turns. The mean of the three rates would be 20.
        var result = TeamTotals.Calculate([Meeting(1), Meeting(2), Meeting(3, minutes: 40, turnsEach: 32)], Consents());

        Assert.NotNull(result.Averages);
        Assert.Equal(20, result.Averages.MeetingMinutes, 6);
        Assert.Equal(30, result.Averages.TurnsPer10Minutes, 6);
    }

    [Fact]
    public void FourPeople_AreTooFew() => AssertLeftOut(Meeting(4, people: 4), LeftOutReason.TooFewPeople);

    [Fact]
    public void SomeoneWhoSaidNothing_DoesNotCountAsAFifthSpeaker()
    {
        var meeting = Meeting(4);
        AssertLeftOut(
            meeting with { Speakers = [.. meeting.Speakers.Take(4), new MeetingSpeaker(People[4], 0, 1, 0, 0)] },
            LeftOutReason.TooFewPeople);
    }

    [Fact]
    public void AfterAWithdrawal_TheMeetingIsLeftOut() =>
        AssertLeftOut(Meeting(4) with { Complete = false }, LeftOutReason.SomeoneRemoved);

    [Theory]
    [InlineData(null)]
    [InlineData(0.0)]
    public void WithoutALength_TheMeetingIsLeftOut(double? minutes) => AssertLeftOut(Meeting(4, minutes), LeftOutReason.NoLength);

    private static void AssertLeftOut(MeetingNumbers meeting, LeftOutReason reason)
    {
        var result = TeamTotals.Calculate([Meeting(1), Meeting(2), Meeting(3), meeting], Consents());

        Assert.Equal(new TeamAverages(10, 10, 5, 0), result.Averages);
        Assert.Equal([reason], Assert.Single(result.LeftOut).Reasons);
    }

    public static TheoryData<ConsentRecord?> NotEnough => new()
    {
        (ConsentRecord?)null,
        Record(People[4], scopes: ConsentScope.Group),
        Record(People[4], scopes: ConsentScope.ShareTotals),
        Record(People[4], template: "v3"),
        Record(People[4], template: null),
        Record(People[4], ConsentMethod.CoachAttested),
        Record(People[4], ConsentMethod.Withdrawal),
    };

    [Theory]
    [MemberData(nameof(NotEnough), DisableDiscoveryEnumeration = true)]
    public void OnePersonWithoutTheirOwnConsent_LeavesOutEveryMeetingTheySpokeIn(ConsentRecord? record)
    {
        var consents = Consents();
        consents.Remove(People[4]);
        if (record is not null)
        {
            consents[People[4]] = record;
        }

        var result = TeamTotals.Calculate([Meeting(1), Meeting(2), Meeting(3)], consents);

        Assert.Null(result.Averages);
        Assert.Equal(3, result.LeftOut.Count);
        Assert.All(result.LeftOut, m => Assert.Equal([LeftOutReason.NoConsent], m.Reasons));
        Assert.All(result.LeftOut, m => Assert.Equal([People[4]], m.WithoutConsent));
    }

    [Fact]
    public void VerbalConsent_Counts()
    {
        var consents = Consents();
        consents[People[0]] = Record(People[0], ConsentMethod.Verbal);

        Assert.NotNull(TeamTotals.Calculate([Meeting(1), Meeting(2), Meeting(3)], consents).Averages);
    }
}
