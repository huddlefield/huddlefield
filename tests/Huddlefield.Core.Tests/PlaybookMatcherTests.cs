namespace Huddlefield.Core.Tests;

public class PlaybookMatcherTests
{
    private const string Compliance = "action-modes.untested_agreement";

    private static readonly LensDefinition ActionModes = new(
        "action-modes", "claude-sonnet-5-5", "medium", "p", "{}", LensRequirements.None, "Action modes", ["move", "follow"], ConsentScope.RoleProfile, 2)
    {
        Patterns = [Compliance],
    };

    private static readonly IReadOnlySet<string> Fresh = new HashSet<string>(StringComparer.Ordinal) { "action-modes" };

    private static readonly Guid Sarah = Guid.NewGuid();
    private static readonly Guid Tom = Guid.NewGuid();

    private static readonly IReadOnlySet<ConsentScope> All = new HashSet<ConsentScope>
    {
        ConsentScope.Group, ConsentScope.RoleProfile, ConsentScope.Pairs, ConsentScope.SuggestionsAboutMe,
    };

    private static readonly Remedy[] Remedies =
    [
        new("a", RemedyAudience.Facilitator, "Do a."),
        new("b", RemedyAudience.Team, "Do b."),
    ];

    private static PlaybookEntry Entry(string id, PlaybookTrigger trigger) =>
        new(id, 1, id, "Behaviour.", "Framework", "Citation", trigger, Remedies, trigger.Group is null
            ? new SuccessCheck(TriggerMetric.SpeakingShareVsEven, null, null, null, CheckDirection.Increase, 0.75)
            : new SuccessCheck(null, null, null, Compliance, CheckDirection.Decrease, 0));

    // Low speaking share: at most half an even share in the latest `sessions` sessions.
    private static PlaybookEntry Quiet(int sessions = 3, ConditionOp op = ConditionOp.AtMost, double value = 0.5) =>
        Entry("low-speaking-share", new PlaybookTrigger(sessions, new PersonConditions([new MetricCondition(TriggerMetric.SpeakingShareVsEven, op, value)], []), null));

    private static PlaybookEntry Moves(int minActs = 4, int sessions = 2) =>
        Entry("mostly-moves", new PlaybookTrigger(sessions, new PersonConditions([], [new LensCodeCondition("action-modes", "move", ConditionOp.AtLeast, 0.6, minActs)]), null));

    private static PlaybookEntry Complying(int minCount = 1, int sessions = 2) =>
        Entry("untested-agreement", new PlaybookTrigger(sessions, null, new GroupConditions([new PatternCondition(Compliance, minCount)])));

    private static PersonSessionHistory Day(int day, double? share, int people = 4, params LensCodeCounts[] lenses) =>
        new(Id(day), new DateOnly(2026, 10, day), $"sync-{day:00}.vtt", people, share, 10, 0, 0, 1, lenses);

    // Stable session ids per day, so person and group histories name the same sessions.
    private static Guid Id(int day) => new($"00000000-0000-0000-0000-{day:000000000000}");

    private static LensCodeCounts Codes(int moves, int follows, int version = 2, string? model = "claude-sonnet-5-5") =>
        new("action-modes", version, new Dictionary<string, int> { ["move"] = moves, ["follow"] = follows }.Where(c => c.Value > 0).ToDictionary(), model);

    private static GroupSessionHistory Team(int day, bool? complete, int patterns, int version = 2, Guid[]? people = null) =>
        new(Id(day), new DateOnly(2026, 10, day),
            [new LensPatternRun("action-modes", version, "claude-sonnet-5-5", complete, [.. Enumerable.Range(0, patterns).Select(_ => new PatternPeople(Compliance, people ?? [Sarah, Tom]))])]);

    private static Dictionary<Guid, IReadOnlySet<ConsentScope>> Consents(IReadOnlySet<ConsentScope>? sarah = null, IReadOnlySet<ConsentScope>? tom = null) =>
        new() { [Sarah] = sarah ?? All, [Tom] = tom ?? All };

    private static IReadOnlyList<PlaybookMatch> MatchPerson(PlaybookEntry entry, int current, params PersonSessionHistory[] sessions) =>
        PlaybookMatcher.Match([entry], [ActionModes], Id(current), Fresh, [new PersonHistory(Sarah, sessions)], [], Consents());

    private static IReadOnlyList<PlaybookMatch> MatchGroup(
        PlaybookEntry entry, int current, Dictionary<Guid, IReadOnlySet<ConsentScope>>? consents = null, params GroupSessionHistory[] sessions) =>
        PlaybookMatcher.Match([entry], [ActionModes], Id(current), Fresh, [], sessions, consents ?? Consents());

    [Fact]
    public void QuietInTheLatestThreeSessions_Matches()
    {
        // Four people: an even share is 25 %, so 12.5 % or less is half of it.
        var match = Assert.Single(MatchPerson(Quiet(), 15, Day(1, 0.4), Day(8, 0.1), Day(10, 0.125), Day(15, 0.05)));

        Assert.Equal((Sarah, "low-speaking-share"), (match.PersonId!.Value, match.Entry.Id));
        Assert.Equal([8, 10, 15], match.Sessions.Select(s => s.HeldOn.Day));
        Assert.Equal([0.4, 0.5, 0.2], match.Sessions.Select(s => Math.Round(s.Values[0], 6)));
    }

    [Theory]
    [InlineData(ConditionOp.AtMost, 0.5, 0.125, true)]
    [InlineData(ConditionOp.AtMost, 0.5, 0.126, false)]
    [InlineData(ConditionOp.AtLeast, 1.5, 0.375, true)]
    [InlineData(ConditionOp.AtLeast, 1.5, 0.374, false)]
    public void Thresholds_AreInclusive(ConditionOp op, double value, double share, bool matches)
    {
        var found = MatchPerson(Quiet(1, op, value), 1, Day(1, share));

        Assert.Equal(matches, found.Count == 1);
    }

    [Fact]
    public void ABreakInTheStreak_MeansNoMatch()
    {
        Assert.Empty(MatchPerson(Quiet(), 15, Day(1, 0.1), Day(8, 0.3), Day(10, 0.1), Day(15, 0.1)));
    }

    [Fact]
    public void FewerEvaluableSessionsThanNeeded_MeansNoMatch()
    {
        Assert.Empty(MatchPerson(Quiet(), 8, Day(1, 0.1), Day(8, 0.1)));
    }

    [Fact]
    public void ASessionWithoutTiming_IsSkipped()
    {
        var match = Assert.Single(MatchPerson(Quiet(), 15, Day(1, 0.1), Day(8, 0.1), Day(10, null), Day(15, 0.1)));

        Assert.Equal([1, 8, 15], match.Sessions.Select(s => s.HeldOn.Day));
    }

    [Theory]
    [InlineData(10, true)] // the current session is the newest
    [InlineData(8, false)] // an older meeting analysed now: a later meeting (10) already happened, so no check could be fair
    [InlineData(1, false)] // an older transcript analysed now: the streak is about other meetings
    public void TheCurrentSession_MustBeTheNewestOfTheStreak(int current, bool matches)
    {
        var found = MatchPerson(Quiet(2), current, Day(1, 0.1), Day(8, 0.1), Day(10, 0.1));

        Assert.Equal(matches, found.Count == 1);
    }

    [Fact]
    public void TheCurrentSessionUnevaluable_MeansNoMatch()
    {
        Assert.Empty(MatchPerson(Quiet(2), 15, Day(1, 0.1), Day(8, 0.1), Day(15, null)));
    }

    [Fact]
    public void LensCodes_CountOnlyRunsWithEnoughActsAtTheLatestVersionAndModel()
    {
        var match = Assert.Single(MatchPerson(Moves(), 22,
            Day(1, 0.3, lenses: Codes(1, 5)),
            Day(8, 0.3, lenses: Codes(4, 1)),
            Day(10, 0.3, lenses: Codes(2, 1)), // three acts: below min_acts, skipped
            Day(15, 0.3, lenses: Codes(1, 5, version: 1)), // older version: skipped
            Day(18, 0.3, lenses: Codes(1, 5, model: "claude-opus-5-5")), // another model: skipped
            Day(22, 0.3, lenses: Codes(3, 2))));

        Assert.Equal([8, 22], match.Sessions.Select(s => s.HeldOn.Day));
        Assert.Equal([0.8, 0.6], match.Sessions.Select(s => s.Values[0]));
    }

    [Fact]
    public void LensCodes_TheLatestRunSetsTheVersion()
    {
        // The newest run is version 3, so the version-2 sessions don't count, and one version-3 session isn't two.
        Assert.Empty(MatchPerson(Moves(), 15, Day(1, 0.3, lenses: Codes(5, 1)), Day(8, 0.3, lenses: Codes(5, 1)), Day(15, 0.3, lenses: Codes(5, 1, version: 3))));
    }

    [Theory]
    [InlineData(new[] { ConsentScope.Group, ConsentScope.RoleProfile })]
    [InlineData(new[] { ConsentScope.Group, ConsentScope.SuggestionsAboutMe })]
    [InlineData(new ConsentScope[0])]
    public void PersonEntry_NeedsSuggestionsAboutMeAndRoleProfile(ConsentScope[] scopes)
    {
        var found = PlaybookMatcher.Match([Quiet(1)], [ActionModes], Id(1), Fresh, [new PersonHistory(Sarah, [Day(1, 0.1)])], [], Consents(sarah: scopes.ToHashSet()));

        Assert.Empty(found);
    }

    [Fact]
    public void PersonEntry_WithoutAnyConsentRecord_DoesNotMatch()
    {
        var found = PlaybookMatcher.Match([Quiet(1)], [ActionModes], Id(1), Fresh, [new PersonHistory(Sarah, [Day(1, 0.1)])], [], new Dictionary<Guid, IReadOnlySet<ConsentScope>>());

        Assert.Empty(found);
    }

    [Fact]
    public void PatternsInTheLatestTwoSessions_Match()
    {
        var match = Assert.Single(MatchGroup(Complying(), 15, null, Team(1, true, 0), Team(8, true, 2), Team(15, true, 1)));

        Assert.Null(match.PersonId);
        Assert.Equal([8, 15], match.Sessions.Select(s => s.HeldOn.Day));
        Assert.Equal([2.0, 1.0], match.Sessions.Select(s => s.Values[0]));
    }

    [Theory]
    [InlineData(true, 0, 0)] // complete and none found: the condition fails
    [InlineData(false, 1, 15)] // partial, but already at least one: a lower bound is enough
    [InlineData(false, 0, 8)] // partial and below: can't tell, so skipped
    [InlineData(null, 0, 8)] // never looked: skipped
    public void PatternCounts_ArePartialOnlyAsALowerBound(bool? complete, int patterns, int firstDay)
    {
        var found = MatchGroup(Complying(), 22, null, Team(8, true, 1), Team(15, complete, patterns), Team(22, true, 1));

        Assert.Equal(firstDay == 0 ? [] : [firstDay, 22], found.SelectMany(m => m.Sessions).Select(s => s.HeldOn.Day));
    }

    [Fact]
    public void APatternNamingSomeoneWithoutGroupConsent_IsLeftOut_AndTheCountIsPartial()
    {
        var consents = Consents(tom: new HashSet<ConsentScope> { ConsentScope.RoleProfile });

        // Tom is in every pattern: each count is a partial 0, so no session can be evaluated.
        Assert.Empty(MatchGroup(Complying(), 8, consents, Team(1, true, 1), Team(8, true, 1)));

        // Sarah alone in another pattern still counts.
        var match = Assert.Single(MatchGroup(Complying(), 8, consents, Team(1, true, 1, people: [Sarah]), Team(8, true, 1, people: [Sarah])));
        Assert.Equal([1.0, 1.0], match.Sessions.Select(s => s.Values[0]));

        // A pattern with nobody stored in it has no one's consent behind it, so it is left out too.
        Assert.Empty(MatchGroup(Complying(), 8, null, Team(1, true, 1, people: []), Team(8, true, 1, people: [])));
    }

    [Fact]
    public void PatternsFromAnOlderLensVersion_AreSkipped()
    {
        Assert.Empty(MatchGroup(Complying(), 15, null, Team(1, true, 1, version: 1), Team(8, true, 1, version: 1), Team(15, true, 1)));
    }

    [Fact]
    public void ASessionWithoutTheLens_IsSkipped_ButNotWhenItIsTheCurrentOne()
    {
        var withoutLens = new GroupSessionHistory(Id(10), new DateOnly(2026, 10, 10), []);

        Assert.Single(MatchGroup(Complying(), 15, null, Team(8, true, 1), withoutLens, Team(15, true, 1)));
        Assert.Empty(MatchGroup(Complying(), 10, null, Team(1, true, 1), Team(8, true, 1), withoutLens));
    }

    [Fact]
    public void Matches_AreInEntryThenParticipantOrder_AndTheSameEveryTime()
    {
        PlaybookEntry[] entries = [Quiet(1), Complying(1, 1), Moves(1, 1)];
        PersonHistory[] people = [new(Tom, [Day(1, 0.1, lenses: Codes(4, 0))]), new(Sarah, [Day(1, 0.1, lenses: Codes(4, 0))])];
        GroupSessionHistory[] team = [Team(1, true, 1)];

        var first = PlaybookMatcher.Match(entries, [ActionModes], Id(1), Fresh, people, team, Consents());
        var second = PlaybookMatcher.Match([.. entries.Reverse()], [ActionModes], Id(1), Fresh, people, team, Consents());

        Assert.Equal(
            [("low-speaking-share", (Guid?)Tom), ("low-speaking-share", Sarah), ("mostly-moves", Tom), ("mostly-moves", Sarah), ("untested-agreement", null)],
            first.Select(m => (m.Entry.Id, m.PersonId)));
        Assert.Equal(first.Select(m => (m.Entry.Id, m.PersonId)), second.Select(m => (m.Entry.Id, m.PersonId)));
    }

    [Fact]
    public void ALensKeptFromAnEarlierRunOfTheCurrentSession_IsNoEvidence()
    {
        // A re-run without the lens keeps its stored run; it must not re-match the same streak.
        IReadOnlySet<string> none = new HashSet<string>(StringComparer.Ordinal);
        var team = new[] { Team(1, true, 1), Team(8, true, 1) };
        var person = new PersonHistory(Sarah, [Day(1, 0.4, 4, Codes(5, 0)), Day(8, 0.4, 4, Codes(5, 0))]);

        Assert.Equal(2, PlaybookMatcher.Match([Complying(), Moves()], [ActionModes], Id(8), Fresh, [person], team, Consents()).Count);
        Assert.Empty(PlaybookMatcher.Match([Complying(), Moves()], [ActionModes], Id(8), none, [person], team, Consents()));
    }

    [Fact]
    public void TwoLensesFindingTheSameDetector_TakeTheFirstThatRan_NeverASum()
    {
        var lite = ActionModes with { Id = "action-modes-lite" };
        GroupSessionHistory Both(int day) => new(Id(day), new DateOnly(2026, 10, day),
        [
            new LensPatternRun("action-modes", 2, "claude-sonnet-5-5", true, [new PatternPeople(Compliance, [Sarah])]),
            new LensPatternRun("action-modes-lite", 2, "claude-sonnet-5-5", true, [new PatternPeople(Compliance, [Sarah])]),
        ]);

        // action-modes-lite never ran for this team: it doesn't block the action-modes counts.
        var alone = Assert.Single(PlaybookMatcher.Match([Complying()], [ActionModes, lite], Id(8), Fresh, [], [Team(1, true, 1, people: [Sarah]), Team(8, true, 1, people: [Sarah])], Consents()));
        Assert.Equal([1.0, 1.0], alone.Sessions.Select(s => s.Values[0]));

        // Both ran: the action-modes count (first by id), not 2.
        var both = Assert.Single(PlaybookMatcher.Match([Complying()], [lite, ActionModes], Id(8), new HashSet<string>(StringComparer.Ordinal) { "action-modes", "action-modes-lite" }, [], [Both(1), Both(8)], Consents()));
        Assert.Equal([1.0, 1.0], both.Sessions.Select(s => s.Values[0]));
        Assert.Equal(["action-modes"], both.PatternLenses);
    }

    [Fact]
    public void AFinderNotAtItsLatestVersionHere_IsPassed_AndTheMatchNamesTheLensCounted()
    {
        // "abridged" sorts first, but a later meeting has it at version 3, so this meeting's version 2 isn't comparable.
        var abridged = ActionModes with { Id = "abridged" };
        GroupSessionHistory Both(int day, int abridgedVersion) => new(Id(day), new DateOnly(2026, 10, day),
        [
            new LensPatternRun("abridged", abridgedVersion, "claude-sonnet-5-5", true, []),
            new LensPatternRun("action-modes", 2, "claude-sonnet-5-5", true, [new PatternPeople(Compliance, [Sarah])]),
        ]);
        // The later meeting's run never looked for patterns, so it is skipped and doesn't end the streak.
        var later = new GroupSessionHistory(Id(30), new DateOnly(2026, 10, 30), [new LensPatternRun("abridged", 3, "claude-sonnet-5-5", null, [])]);
        IReadOnlySet<string> fresh = new HashSet<string>(StringComparer.Ordinal) { "action-modes", "abridged" };

        var match = Assert.Single(PlaybookMatcher.Match([Complying()], [abridged, ActionModes], Id(8), fresh, [], [Both(1, 2), Both(8, 2), later], Consents()));

        Assert.Equal(["action-modes"], match.PatternLenses);
    }

    [Theory]
    [InlineData(0.4, false)] // day 15 has no action-modes run, so the trigger skips it, but its speaking share would check a suggestion
    [InlineData(null, true)] // no timing on day 15 either: nothing could check it yet
    public void ALaterMeetingTheTriggerSkips_BlocksTheMatch_WhenTheSuccessCheckReadsIt(double? laterShare, bool matches)
    {
        var found = MatchPerson(Moves(), 8, Day(1, 0.4, 4, Codes(5, 0)), Day(8, 0.4, 4, Codes(5, 0)), Day(15, laterShare));

        Assert.Equal(matches, found.Count == 1);
    }

    [Theory]
    [InlineData("claude-sonnet-5-5", true)]
    [InlineData("claude-opus-5-5", false)] // a one-off --model streak: later default runs can never check it, so the look-back would close it
    public void AStreakTheLookBackWouldCloseAtOnce_DoesNotMatch(string model, bool matches)
    {
        var entry = Moves() with { SuccessCheck = new SuccessCheck(null, "action-modes", "move", null, CheckDirection.Decrease, 0.3) };

        var found = MatchPerson(entry, 8, Day(1, 0.4, 4, Codes(5, 0, model: model)), Day(8, 0.4, 4, Codes(5, 0, model: model)));

        Assert.Equal(matches, found.Count == 1);
    }

    [Fact]
    public void APersonMatch_RecordsNoPatternLenses()
    {
        Assert.Null(Assert.Single(MatchPerson(Quiet(), 15, Day(1, 0.1), Day(8, 0.1), Day(15, 0.1))).PatternLenses);
    }
}
