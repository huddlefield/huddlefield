namespace Huddlefield.Core.Tests;

public class RemedySelectionTests
{
    private const string Compliance = "action-modes.untested_agreement";

    private static readonly Guid Current = Guid.NewGuid();
    private static readonly Guid Earlier = Guid.NewGuid();

    private static readonly LensDefinition ActionModes = new(
        "action-modes", "m", "medium", "p", "{}", LensRequirements.None, "Action modes", ["move", "follow"], ConsentScope.RoleProfile, 2, Patterns: [Compliance]);

    private static readonly Remedy[] Remedies =
    [
        new("ask", RemedyAudience.Facilitator, "Ask what would fail."),
        new("hold", RemedyAudience.Team, "Hold for an oppose."),
        new("round", RemedyAudience.Facilitator, "Do a round."),
    ];

    private sealed class Ids : IReidentifier
    {
        public string Reidentify(string text) => text;

        public string? ParticipantId(string pseudonym) => pseudonym switch { "P1" => "sarah", "P2" => "tom", _ => null };
    }

    // 45 lines; P2 speaks every third one (u0003, u0006, …: 15 lines), P1 the other 30.
    private static readonly RedactedSession Session = new(
        [new("P1", ConversationRole.Member), new("P2", ConversationRole.Member)],
        [.. Enumerable.Range(1, 45).Select(i => new RedactedUtterance($"u{i:0000}", i % 3 == 0 ? "P2" : "P1", i, i + 1, $"line {i}", false))]);

    private static PlaybookEntry Entry(PlaybookTrigger trigger) =>
        new("e", 1, "Entry", "What happens.", "Framework", "Citation", trigger, Remedies,
            new SuccessCheck(TriggerMetric.SpeakingShareVsEven, null, null, null, CheckDirection.Increase, 0.75));

    private static PlaybookMatch Match(PlaybookTrigger trigger, Guid? person, IReadOnlyList<string>? patternLenses = null) =>
        new(Entry(trigger), person, [new MatchedSession(Earlier, new DateOnly(2026, 10, 1), [0.41234]), new MatchedSession(Current, new DateOnly(2026, 10, 8), [0.2])],
            trigger.Group is null ? null : patternLenses ?? ["action-modes"]);

    private static readonly PlaybookTrigger Quiet =
        new(2, new PersonConditions([new MetricCondition(TriggerMetric.SpeakingShareVsEven, ConditionOp.AtMost, 0.5)], []), null);

    private static readonly PlaybookTrigger Moves =
        new(2, new PersonConditions([], [new LensCodeCondition("action-modes", "move", ConditionOp.AtLeast, 0.6, 4)]), null);

    private static readonly PlaybookTrigger Complying = new(2, null, new GroupConditions([new PatternCondition(Compliance, 1)]));

    private static SelectionInput Input(PlaybookTrigger trigger, string? subject, params (LensDefinition, LensResult)[] completed) =>
        Counted(trigger, subject, _ => true, completed);

    private static SelectionInput Counted(
        PlaybookTrigger trigger, string? subject, Func<string, bool> grantsGroup, params (LensDefinition, LensResult)[] completed) =>
        RemedySelection.BuildInput(Match(trigger, subject is null ? null : Guid.NewGuid()), Current, subject, Session, new Ids(), completed, grantsGroup);

    private static LensResult ActionModesRun(IReadOnlyList<LensFinding> findings, IReadOnlyList<DetectedPattern>? patterns = null) =>
        new("action-modes", LensStatus.Completed, findings, 0, 1, null, Patterns: patterns);

    [Fact]
    public void Conditions_ListMetricsThenLensCodes_InTriggerOrder()
    {
        var both = new PlaybookTrigger(2, new PersonConditions(
            [new MetricCondition(TriggerMetric.SpeakingShareVsEven, ConditionOp.AtMost, 0.5)],
            [new LensCodeCondition("action-modes", "move", ConditionOp.AtLeast, 0.6, 4)]), null);

        var conditions = RemedySelection.Conditions(both);

        Assert.Equal(2, conditions.Count);
        Assert.StartsWith("speaking_share_vs_even", conditions[0].Measure, StringComparison.Ordinal);
        Assert.Equal(new SelectionCondition("action-modes.move share of coded acts", ConditionOp.AtLeast, 0.6), conditions[1]);
    }

    [Fact]
    public void MetricCondition_WithoutALens_SendsOnlyTheSubjectsOwnLines()
    {
        // Rule 5: without a lens this run, nobody else in the meeting granted a scope that covers their words.
        var input = Input(Quiet, "tom");

        Assert.Equal("P2", input.Subject);
        Assert.Equal(15, input.Evidence.Count);
        Assert.All(input.Evidence, l => Assert.Equal("P2", l.Speaker));
        Assert.Equal(input.Evidence.OrderBy(l => l.Id, StringComparer.Ordinal), input.Evidence);
        var condition = Assert.Single(input.Conditions);
        Assert.StartsWith("speaking_share_vs_even", condition.Measure, StringComparison.Ordinal);
    }

    [Fact]
    public void MatchedSessions_SendOnlyTheirCountAndThisMeetingsValues()
    {
        // Rule 2: no raw metrics history; the earlier session's 0.41234 is never sent.
        var input = Input(Quiet, "tom");

        Assert.Equal(2, input.MatchedSessions);
        Assert.Equal([0.2], input.CurrentValues);
        Assert.DoesNotContain("0.41", System.Text.Json.JsonSerializer.Serialize(input), StringComparison.Ordinal);
    }

    [Fact]
    public void MetricCondition_WithALens_SendsEachLineWithTheLineBefore()
    {
        var input = Input(Quiet, "tom", (ActionModes, ActionModesRun([])));

        Assert.Equal(15, input.Evidence.Count(l => l.Speaker == "P2"));
        Assert.Equal(30, input.Evidence.Count);
    }

    [Fact]
    public void MetricCondition_CapsTheSubjectsLinesEvenlySpaced()
    {
        // P1's 30 lines are more than the cap: every third of them is taken, from the first to near the last.
        var input = Input(Quiet, "sarah");
        var own = input.Evidence.Select(l => l.Id).ToList();

        Assert.Contains("u0001", own);
        Assert.Contains("u0043", own);
        Assert.Equal(RemedySelection.MaxSpeakerLines, own.Count);
    }

    [Fact]
    public void LensCodeCondition_SendsOnlyTheSubjectsFindingsWithTheCode()
    {
        LensFinding[] findings =
        [
            new("move", ["sarah"], ["u0001", "u0002"], "rationale with Sarah Lee", FindingConfidence.High),
            new("move", ["tom"], ["u0003"], "r", FindingConfidence.High),
            new("follow", ["sarah"], ["u0004"], "r", FindingConfidence.High),
        ];

        var input = Input(Moves, "sarah", (ActionModes, ActionModesRun(findings)));

        Assert.Equal(["u0001", "u0002"], input.Evidence.Select(l => l.Id));
        Assert.Equal("action-modes.move share of coded acts", Assert.Single(input.Conditions).Measure);
        Assert.DoesNotContain("Sarah Lee", System.Text.Json.JsonSerializer.Serialize(input), StringComparison.Ordinal);
    }

    [Fact]
    public void LensCodeCondition_WithoutFindings_FallsBackToTheSubjectsLines()
    {
        var input = Input(Moves, "tom", (ActionModes, ActionModesRun([])));

        Assert.Contains(input.Evidence, l => l.Speaker == "P2");
    }

    [Fact]
    public void GroupPattern_SendsBoundedPatternLines()
    {
        var patterns = Enumerable.Range(0, 5)
            .Select(p => new DetectedPattern(Compliance, [.. Enumerable.Range(1, 8).Select(i => $"u{p * 5 + i:0000}")], ["sarah", "tom"]))
            .ToList();

        var input = Input(Complying, null, (ActionModes, ActionModesRun([], patterns)));

        Assert.Null(input.Subject);
        Assert.Equal($"{Compliance} patterns in the meeting", Assert.Single(input.Conditions).Measure);
        // Patterns 0–2, their first 6 lines each: u0001–u0006, u0006–u0011, u0011–u0016.
        Assert.Equal([.. Enumerable.Range(1, 16).Select(i => $"u{i:0000}")], input.Evidence.Select(l => l.Id));
        Assert.Equal(input.Evidence.Select(l => l.Id).ToHashSet(), input.CitableIds);
    }

    [Fact]
    public void GroupPattern_SendsOnlyPatternsTheMatcherCounted()
    {
        // Rule 5, as in PlaybookMatcher: a pattern naming someone without group consent isn't counted, so it isn't cited.
        var patterns = new List<DetectedPattern>
        {
            new(Compliance, ["u0003", "u0004"], ["tom", "sarah"]),
            new(Compliance, ["u0010", "u0011"], ["sarah"]),
        };

        var input = Counted(Complying, null, p => p != "tom", (ActionModes, ActionModesRun([], patterns)));

        Assert.Equal(["u0010", "u0011"], input.Evidence.Select(l => l.Id));
    }

    [Fact]
    public void GroupPattern_CitesOnlyTheLensTheMatcherCounted()
    {
        // The matcher counted "action-modes" (an earlier finder by id wasn't comparable there); "abridged" saw the same stretch.
        var abridged = ActionModes with { Id = "abridged" };
        LensResult Found(string lens, string line) =>
            new(lens, LensStatus.Completed, [], 0, 1, null, Patterns: [new DetectedPattern(Compliance, [line], ["sarah"])]);

        var input = RemedySelection.BuildInput(Match(Complying, null, ["action-modes"]), Current, null, Session, new Ids(),
            [(abridged, Found("abridged", "u0020")), (ActionModes, Found("action-modes", "u0010"))], _ => true);

        Assert.Equal(["u0010"], input.Evidence.Select(l => l.Id));
    }

    [Fact]
    public void GroupPattern_CountedLensFoundNoneItCounts_CitesNoOtherLens()
    {
        // The counted lens's only pattern names nobody (the matcher doesn't count it) or someone without group; another
        // lens's patterns were never counted. Nothing is cited rather than falling back.
        var another = ActionModes with { Id = "another" };
        var input = Counted(Complying, null, p => p != "tom",
            (ActionModes, ActionModesRun([], [new DetectedPattern(Compliance, ["u0010"], []), new DetectedPattern(Compliance, ["u0011"], ["tom"])])),
            (another, new LensResult("another", LensStatus.Completed, [], 0, 1, null, Patterns: [new DetectedPattern(Compliance, ["u0020"], ["sarah"])])));

        Assert.Empty(input.Evidence);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GroupMatch_WithoutACountedLensPerCondition_ThrowsWhenMade(bool empty) =>
        Assert.Throws<ArgumentException>(() => new PlaybookMatch(Entry(Complying), null,
            [new MatchedSession(Current, new DateOnly(2026, 10, 8), [1])], empty ? [] : null));

    [Fact]
    public void PersonMatch_CopiedWithAGroupEntry_Throws()
    {
        var person = new PlaybookMatch(Entry(Quiet), Guid.NewGuid(), [new MatchedSession(Current, new DateOnly(2026, 10, 8), [1])]);

        Assert.Throws<ArgumentException>(() => person with { Entry = Entry(Complying) });
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("tom", false)]
    public void SubjectMustFitTheEntry(string? subject, bool personEntry)
    {
        Assert.Throws<ArgumentException>(() => Input(personEntry ? Quiet : Complying, subject));
    }

    [Fact]
    public void SubjectNotInTheSession_Throws() => Assert.Throws<ArgumentException>(() => Input(Quiet, "someone-else"));

    private static SelectionResult Answer(string[] remedies, string explanation, string[] evidence) =>
        new(LensStatus.Completed, remedies, explanation, evidence, 1, null, null, "m", "m", 1);

    [Fact]
    public void KeepSupported_KeepsAnAnswerCodeCanStandBehind()
    {
        var input = Input(Quiet, "tom");
        var answer = Answer(["ask", "hold"], "P2 agreed quickly in u0003; P1 moved on.", ["u0003"]);

        Assert.Same(answer, RemedySelection.KeepSupported(answer, input));
    }

    [Theory]
    [InlineData("", "P2 spoke little.", "u0003", "picked 0 remedies")]
    [InlineData("ask hold round", "P2 spoke little.", "u0003", "picked 3 remedies")]
    [InlineData("ask ask", "P2 spoke little.", "u0003", "picked a remedy twice")]
    [InlineData("pray", "P2 spoke little.", "u0003", "remedy 'pray' is not in the entry")]
    [InlineData("ask", "P2 spoke little.", "", "cited no evidence")]
    [InlineData("ask", "P2 spoke little.", "u0003 u0043", "evidence 'u0043' was not sent")]
    [InlineData("ask", "P7 spoke little.", "u0003", "names P7")]
    [InlineData("ask", "P2 seems narcissistic.", "u0003", "uses the word")]
    public void KeepSupported_DropsTheWholeAnswer(string remedies, string explanation, string evidence, string reason)
    {
        var input = Input(Quiet, "tom");
        var answer = Answer(remedies.Split(' ', StringSplitOptions.RemoveEmptyEntries), explanation, evidence.Split(' ', StringSplitOptions.RemoveEmptyEntries));

        var kept = RemedySelection.KeepSupported(answer, input);

        Assert.Equal(LensStatus.Inconclusive, kept.Status);
        Assert.Empty(kept.RemedyIds);
        Assert.Empty(kept.Explanation);
        Assert.Empty(kept.Evidence);
        Assert.Contains(reason, kept.Reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("u0003", true)]
    [InlineData("u0006", false)]
    public void KeepSupported_AllowsAnAbsentPseudonymOnlyFromACitedLine(string cited, bool kept)
    {
        // P7 is a workspace person who wasn't in the meeting, mentioned in u0003.
        var input = Input(Quiet, "tom");
        input = input with { Evidence = [.. input.Evidence.Select(l => l.Id == "u0003" ? l with { Text = "As P7 said last week." } : l)] };
        var answer = Answer(["ask"], "P2 referred to P7's point.", [cited]);

        Assert.Equal(kept, RemedySelection.KeepSupported(answer, input).Status == LensStatus.Completed);
    }

    [Fact]
    public void CitedSpeakers_AreTheDistinctSpeakersOfTheCitedLines()
    {
        var input = Input(Quiet, "tom", (ActionModes, ActionModesRun([])));

        Assert.Equal(["P1", "P2"], RemedySelection.CitedSpeakers(input, Answer(["ask"], "P2.", ["u0002", "u0003", "u0005", "u0006"])));
        Assert.Equal(["P2"], RemedySelection.CitedSpeakers(input, Answer(["ask"], "P2.", ["u0003"])));
    }

    [Fact]
    public void KeepSupported_LeavesAnUnansweredCallAlone()
    {
        var failed = new SelectionResult(LensStatus.Failed, [], "", [], 1, "overloaded", null, "m", null, 1);

        Assert.Same(failed, RemedySelection.KeepSupported(failed, Input(Quiet, "tom")));
    }
}
