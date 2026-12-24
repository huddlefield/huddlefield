namespace Huddlefield.Core.Tests;

public class SuggestionCheckTests
{
    private const string Compliance = "action-modes.untested_agreement";

    private static readonly LensDefinition ActionModes = new(
        "action-modes", "claude-sonnet-5-5", "medium", "p", "{}", LensRequirements.None, "Action modes", ["move", "follow"], ConsentScope.RoleProfile, 2)
    {
        Patterns = [Compliance],
    };

    private static readonly Guid Sarah = Guid.NewGuid();
    private static readonly Guid Tom = Guid.NewGuid();

    private static readonly IReadOnlySet<ConsentScope> All = new HashSet<ConsentScope>
    {
        ConsentScope.Group, ConsentScope.RoleProfile, ConsentScope.Pairs, ConsentScope.SuggestionsAboutMe,
    };

    private static readonly Remedy[] Remedies = [new("a", RemedyAudience.Facilitator, "Do a.")];

    // Low speaking share: at most half an even share; checked against three quarters of it.
    private static readonly PlaybookEntry Quiet = new("low-speaking-share", 2, "Quiet", "Behaviour.", "F", "C",
        new PlaybookTrigger(3, new PersonConditions([new MetricCondition(TriggerMetric.SpeakingShareVsEven, ConditionOp.AtMost, 0.5)], []), null),
        Remedies, new SuccessCheck(TriggerMetric.SpeakingShareVsEven, null, null, null, CheckDirection.Increase, 0.75));

    // Mostly moves: at least 60 % moves over four or more acts; checked against at most 40 %.
    private static readonly PlaybookEntry Moves = new("mostly-moves", 1, "Moves", "Behaviour.", "F", "C",
        new PlaybookTrigger(2, new PersonConditions([], [new LensCodeCondition("action-modes", "move", ConditionOp.AtLeast, 0.6, 4)]), null),
        Remedies, new SuccessCheck(null, "action-modes", "move", null, CheckDirection.Decrease, 0.4));

    private static readonly PlaybookEntry Complying = new("untested-agreement", 1, "Complying", "Behaviour.", "F", "C",
        new PlaybookTrigger(2, null, new GroupConditions([new PatternCondition(Compliance, 1)])),
        Remedies, new SuccessCheck(null, null, null, Compliance, CheckDirection.Decrease, 0));

    private static Guid Id(int day) => new($"00000000-0000-0000-0000-{day:000000000000}");

    // Four people: an even share is 25 %, so a share of 0.1 is 0.4 of it.
    private static PersonSessionHistory Day(int day, double? share, params LensCodeCounts[] lenses) =>
        new(Id(day), new DateOnly(2026, 10, day), $"sync-{day:00}.vtt", 4, share, 10, 0, 0, 1, lenses);

    private static LensCodeCounts Codes(int moves, int follows, int version = 2, string model = "claude-sonnet-5-5") =>
        new("action-modes", version, new Dictionary<string, int> { ["move"] = moves, ["follow"] = follows }.Where(c => c.Value > 0).ToDictionary(), model);

    private static GroupSessionHistory Team(int day, bool? complete, int patterns, int version = 2, Guid[]? people = null) =>
        new(Id(day), new DateOnly(2026, 10, day),
            [new LensPatternRun("action-modes", version, "claude-sonnet-5-5", complete, [.. Enumerable.Range(0, patterns).Select(_ => new PatternPeople(Compliance, people ?? [Sarah, Tom]))])]);

    private static Dictionary<Guid, IReadOnlySet<ConsentScope>> Consents(IReadOnlySet<ConsentScope>? sarah = null) =>
        new() { [Sarah] = sarah ?? All, [Tom] = All };

    private static CheckOutcome? CheckPerson(
        PlaybookEntry entry, int day, IReadOnlySet<ConsentScope>? consent = null, int? version = null, LensDefinition? lens = null,
        params PersonSessionHistory[] sessions) =>
        SuggestionCheck.Evaluate(new SuggestionToCheck(Id(day), Sarah, entry.Id, version ?? entry.Version), entry, [lens ?? ActionModes], sessions, [], Consents(consent));

    private static CheckOutcome? CheckGroup(int day, IReadOnlySet<ConsentScope>? consent = null, LensDefinition? lens = null, params GroupSessionHistory[] sessions) =>
        SuggestionCheck.Evaluate(new SuggestionToCheck(Id(day), null, Complying.Id, Complying.Version), Complying, [lens ?? ActionModes], [], sessions, Consents(consent));

    [Theory]
    [InlineData(0.1875, SuggestionStatus.Improved)] // 0.75 of an even share: the target, inclusive
    [InlineData(0.18, SuggestionStatus.Unchanged)] // better, short of the target
    [InlineData(0.1, SuggestionStatus.Unchanged)] // the same as the baseline
    [InlineData(0.09, SuggestionStatus.Worse)] // strictly below the baseline
    public void AMetric_IsComparedWithTheTargetAndTheBaseline(double share, SuggestionStatus status)
    {
        var outcome = CheckPerson(Quiet, 8, sessions: [Day(1, 0.05), Day(8, 0.1), Day(10, share), Day(15, 0.3)]);

        Assert.Equal(new CheckOutcome(status, Id(10), new DateOnly(2026, 10, 10), 0.4, share * 4), outcome);
    }

    [Fact]
    public void ASessionWithoutTiming_IsSkipped()
    {
        var outcome = CheckPerson(Quiet, 8, sessions: [Day(8, 0.1), Day(10, null), Day(15, 0.3)]);

        Assert.Equal((SuggestionStatus.Improved, 15), (outcome!.Status, outcome.CheckedOn!.Value.Day));
    }

    [Fact]
    public void NoLaterSession_StaysOpen()
    {
        var outcome = CheckPerson(Quiet, 8, sessions: [Day(1, 0.3), Day(8, 0.1), Day(10, null)]);

        Assert.Equal(new CheckOutcome(SuggestionStatus.Open, null, null, 0.4, null), outcome);
    }

    [Theory]
    [InlineData(2, 3, SuggestionStatus.Improved)] // 40 % moves: the target, inclusive
    [InlineData(4, 1, SuggestionStatus.Unchanged)] // 80 %, as the baseline
    [InlineData(5, 0, SuggestionStatus.Worse)] // 100 %
    public void ALensCode_IsComparedWithTheTargetAndTheBaseline(int moves, int follows, SuggestionStatus status)
    {
        var outcome = CheckPerson(Moves, 8, sessions: [Day(8, null, Codes(4, 1)), Day(10, null, Codes(moves, follows))]);

        Assert.Equal((status, 0.8, (double)moves / (moves + follows)), (outcome!.Status, outcome.Baseline!.Value, outcome.Value!.Value));
    }

    [Fact]
    public void ALensCode_SkipsRunsWithTooFewActsOrAnotherVersionOrModel()
    {
        var outcome = CheckPerson(Moves, 8, sessions:
        [
            Day(8, null, Codes(4, 1)),
            Day(10, null, Codes(0, 3)), // three acts: below min_acts
            Day(12, null, Codes(0, 5, version: 1)),
            Day(14, null, Codes(0, 5, model: "claude-opus-5-5")),
            Day(15, null, Codes(1, 4)),
        ]);

        Assert.Equal((SuggestionStatus.Improved, 15), (outcome!.Status, outcome.CheckedOn!.Value.Day));
    }

    [Theory]
    [InlineData(3, "claude-sonnet-5-5")]
    [InlineData(2, "claude-opus-5-5")]
    public void ALensThatMovedOnBeforeAnyCheck_Closes(int version, string model)
    {
        // The loaded lens is what every later default run uses: another version or default model can never compare.
        var outcome = CheckPerson(Moves, 8, lens: ActionModes with { Version = version, Model = model },
            sessions: [Day(8, null, Codes(4, 1)), Day(10, null, Codes(0, 5, version, model))]);

        Assert.Equal(SuggestionStatus.Closed, outcome!.Status);
    }

    [Fact]
    public void AOneOffRunOnAnotherModel_LeavesTheCheckOpen()
    {
        // `--model opus` on a later meeting: the next default run can still be compared with the baseline.
        var outcome = CheckPerson(Moves, 8, sessions: [Day(8, null, Codes(4, 1)), Day(10, null, Codes(0, 5, model: "claude-opus-5-5"))]);

        Assert.Equal(SuggestionStatus.Open, outcome!.Status);
    }

    [Fact]
    public void ABaselineAnsweredByAFallback_IsNotAMovedLens()
    {
        // The lens asked for its own model; a refusal fallback (or a dated snapshot id) answered (M5 close review).
        var fallback = Codes(4, 1, model: "claude-sonnet-5-5-20261001") with { RequestedModel = "claude-sonnet-5-5" };

        var outcome = CheckPerson(Moves, 8, sessions: [Day(8, null, fallback)]);

        Assert.Equal(SuggestionStatus.Open, outcome!.Status);
    }

    [Fact]
    public void ALensThatIsNotLoaded_LeavesTheCheckOpen()
    {
        var outcome = CheckPerson(Moves, 8, lens: ActionModes with { Id = "other" }, sessions: [Day(8, null, Codes(4, 1))]);

        Assert.Equal(SuggestionStatus.Open, outcome!.Status);
    }

    [Fact]
    public void ALensThatMovedOnAfterTheCheck_KeepsTheResult()
    {
        var outcome = CheckPerson(Moves, 8, lens: ActionModes with { Version = 3 },
            sessions: [Day(8, null, Codes(4, 1)), Day(10, null, Codes(5, 0)), Day(15, null, Codes(0, 5, version: 3))]);

        Assert.Equal((SuggestionStatus.Worse, 10), (outcome!.Status, outcome.CheckedOn!.Value.Day));
    }

    [Fact]
    public void AnEntryGoneOrAtAnotherVersion_Closes()
    {
        var gone = SuggestionCheck.Evaluate(new SuggestionToCheck(Id(8), Sarah, Quiet.Id, Quiet.Version), null, [ActionModes], [Day(8, 0.1)], [], Consents());

        Assert.Equal(SuggestionStatus.Closed, gone!.Status);
        Assert.Equal(SuggestionStatus.Closed, CheckPerson(Quiet, 8, version: 1, sessions: [Day(8, 0.1), Day(10, 0.3)])!.Status);
    }

    [Theory]
    [InlineData(ConsentScope.Group, ConsentScope.RoleProfile)]
    [InlineData(ConsentScope.Group, ConsentScope.SuggestionsAboutMe)]
    public void APersonCheckWithoutBothScopes_IsLeftAsItIs(ConsentScope first, ConsentScope second)
    {
        Assert.Null(CheckPerson(Quiet, 8, new HashSet<ConsentScope> { first, second }, sessions: [Day(8, 0.1), Day(10, 0.3)]));
    }

    [Fact]
    public void ABaselineNoLongerStored_IsLeftAsItIs()
    {
        Assert.Null(CheckPerson(Quiet, 8, sessions: [Day(10, 0.3)]));
        Assert.Null(CheckGroup(8, sessions: [Team(10, true, 0)]));
    }

    [Theory]
    [InlineData(0, SuggestionStatus.Improved)]
    [InlineData(2, SuggestionStatus.Unchanged)]
    [InlineData(3, SuggestionStatus.Worse)]
    public void APatternCount_IsComparedWithTheTargetAndTheBaseline(int patterns, SuggestionStatus status)
    {
        var outcome = CheckGroup(8, sessions: [Team(8, true, 2), Team(10, true, patterns)]);

        Assert.Equal(new CheckOutcome(status, Id(10), new DateOnly(2026, 10, 10), 2, patterns), outcome);
    }

    [Fact]
    public void APatternCount_CountsOnlyFullCounts()
    {
        var outcome = CheckGroup(8, sessions:
        [
            Team(8, true, 2),
            Team(10, false, 0), // some patterns left out: 0 is a lower bound
            Team(12, null, 0), // never looked for patterns
            Team(14, true, 1, people: [Tom, Guid.NewGuid()]), // someone without group consent: left out
            Team(15, true, 1),
        ]);

        Assert.Equal((SuggestionStatus.Unchanged, 15), (outcome!.Status, outcome.CheckedOn!.Value.Day));
    }

    [Theory]
    [InlineData(0, SuggestionStatus.Improved)]
    [InlineData(3, SuggestionStatus.Unchanged)] // more than the 2 counted, but the real baseline may be higher: never worse
    public void APartialPatternBaseline_IsALowerBound(int patterns, SuggestionStatus status)
    {
        // The matcher also matches on a lower bound, so such a suggestion must still be checked.
        var outcome = CheckGroup(8, sessions: [Team(8, false, 2), Team(10, true, patterns)]);

        Assert.Equal(new CheckOutcome(status, Id(10), new DateOnly(2026, 10, 10), 2, patterns, BaselineIsLowerBound: true), outcome);
    }

    [Fact]
    public void APatternBaselineWithSomeoneWithoutGroupConsent_LeavesTheirPatternsOut()
    {
        var outcome = CheckGroup(8, sessions: [Team(8, true, 2), Team(8, true, 0) with { SessionId = Id(9), HeldOn = new DateOnly(2026, 10, 9) }],
            consent: new HashSet<ConsentScope> { ConsentScope.RoleProfile });

        Assert.Equal(new CheckOutcome(SuggestionStatus.Improved, Id(9), new DateOnly(2026, 10, 9), 0, 0, BaselineIsLowerBound: true), outcome);
    }

    [Fact]
    public void APatternFoundByTwoLenses_IsCheckedOnTheLensRunAgain()
    {
        // abridged comes first in id order but only has a stale run in the baseline session; action-modes ran again on day 10.
        var abridged = ActionModes with { Id = "abridged" };
        var baseline = Team(8, true, 2);
        baseline = baseline with { Lenses = [baseline.Lenses[0] with { LensId = "abridged" }, .. baseline.Lenses] };

        var outcome = SuggestionCheck.Evaluate(new SuggestionToCheck(Id(8), null, Complying.Id, Complying.Version), Complying, [abridged, ActionModes], [],
            [baseline, Team(10, true, 0)], Consents());

        Assert.Equal((SuggestionStatus.Improved, 10), (outcome!.Status, outcome.CheckedOn!.Value.Day));
    }

    [Theory]
    [InlineData("action-modes", SuggestionStatus.Unchanged)] // the counted lens decides, though abridged comes first by id
    [InlineData("abridged", SuggestionStatus.Improved)]
    [InlineData(null, SuggestionStatus.Improved)] // stored before migration 0009: lenses in id order, abridged first
    [InlineData("action-modes abridged", SuggestionStatus.Improved)] // a list that doesn't fit the trigger: id order too
    [InlineData("gone", null)] // the counted lens isn't loaded: nothing is decided
    public void AGroupSuggestion_IsCheckedOnTheLensItWasCountedFrom(string? counted, SuggestionStatus? expected)
    {
        // Both lenses ran fully in both meetings; on day 10 abridged found none and action-modes found two again.
        var abridged = ActionModes with { Id = "abridged" };
        GroupSessionHistory Both(int day, int abridgedPatterns)
        {
            var actionModes = Team(day, true, 2).Lenses[0];
            return new(Id(day), new DateOnly(2026, 10, day), [Team(day, true, abridgedPatterns).Lenses[0] with { LensId = "abridged" }, actionModes]);
        }

        var outcome = SuggestionCheck.Evaluate(
            new SuggestionToCheck(Id(8), null, Complying.Id, Complying.Version, counted?.Split(' ')), Complying, [abridged, ActionModes], [],
            [Both(8, 2), Both(10, 0)], Consents());

        Assert.Equal(expected, outcome?.Status);
    }

    [Fact]
    public void ACountedLensWhoseNewVersionDroppedTheDetector_ClosesTheSuggestion()
    {
        // action-modes v3 no longer lists the detector, so its later run never looked; the v2 baseline can't be compared again.
        var dropped = ActionModes with { Version = ActionModes.Version + 1, Patterns = [] };

        var outcome = SuggestionCheck.Evaluate(
            new SuggestionToCheck(Id(8), null, Complying.Id, Complying.Version, ["action-modes"]), Complying, [dropped], [],
            [Team(8, true, 2), Team(10, null, 0, version: 3)], Consents());

        Assert.Equal(SuggestionStatus.Closed, outcome?.Status);
    }

    [Fact]
    public void AChangedEntry_ClosesEvenWithoutConsent()
    {
        Assert.Equal(SuggestionStatus.Closed, CheckPerson(Quiet, 8, new HashSet<ConsentScope> { ConsentScope.Group }, version: 1)!.Status);
    }

    [Fact]
    public void APatternLensThatMovedOn_Closes()
    {
        Assert.Equal(SuggestionStatus.Closed, CheckGroup(8, lens: ActionModes with { Version = 3 }, sessions: [Team(8, true, 2), Team(10, true, 0, version: 3)])!.Status);
        Assert.Equal(SuggestionStatus.Open, CheckGroup(8, sessions: [Team(8, true, 2), Team(10, true, 0, version: 3)])!.Status);
        Assert.Equal(SuggestionStatus.Open, CheckGroup(8, sessions: [Team(8, true, 2), Team(10, false, 0)])!.Status);
    }
}
