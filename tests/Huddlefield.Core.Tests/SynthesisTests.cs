namespace Huddlefield.Core.Tests;

public class SynthesisTests
{
    private static readonly RedactedSession Session = new(
        [new RedactedParticipant("P1", ConversationRole.Facilitator), new RedactedParticipant("P2", ConversationRole.Member)],
        [.. Enumerable.Range(1, 8).Select(i => new RedactedUtterance($"u{i:0000}", i % 2 == 1 ? "P1" : "P2", i * 10, i * 10 + 9, "Okay.", false))]);

    private static readonly TurnTakingResult TurnTaking = new(80, 40,
        [new ParticipantTurnTaking("dana", 50, 0.625, 25, 0.6, 4, 1, 0, 3), new ParticipantTurnTaking("sam", 30, 0.375, 15, 0.4, 4, 0, 1, 0)], []);

    private sealed class Map : IReidentifier
    {
        public string Reidentify(string text) => text.Replace("P1", "Dana", StringComparison.Ordinal).Replace("P2", "Sam", StringComparison.Ordinal);

        public string? ParticipantId(string pseudonym) => pseudonym switch { "P1" => "dana", "P2" => "sam", _ => null };
    }

    private static readonly LensDefinition ActionModes = new(
        "action-modes", "m", "medium", "p", "{}", LensRequirements.None, "Action modes", ["move", "follow"], ConsentScope.RoleProfile, 2);

    private static readonly LensDefinition Replies = ActionModes with
    {
        Id = "reply-relations",
        Framework = "Reply relations",
        Codes = ["builds_on"],
        ConsentScope = ConsentScope.Pairs,
        Shape = FindingShape.Replies,
        Views = [LensView.ReplyMatrix],
    };

    private static LensFinding Act(string code, string speaker, string utterance) => new(code, [speaker], [utterance], $"{speaker} acts.", FindingConfidence.High);

    // P1 moves four times; P2 follows the last move once; a pattern covers u0007–u0008.
    private static readonly LensResult ActionModesResult = new("action-modes", LensStatus.Completed,
        [Act("move", "P1", "u0001"), Act("move", "P1", "u0003"), Act("move", "P1", "u0005"), Act("move", "P1", "u0007"), Act("follow", "P2", "u0008")],
        0, 1, null, Patterns: [new DetectedPattern("action-modes.untested_agreement", ["u0007", "u0008"], ["P1", "P2"])]);

    private static readonly LensResult RepliesResult = new("reply-relations", LensStatus.Completed,
        [new LensFinding("builds_on", ["P2", "P1"], ["u0002", "u0001"], "P2 adds a reason.", FindingConfidence.High)], 0, 1, null);

    private static SynthesisInput Input() =>
        Synthesis.BuildInput(Session, TurnTaking, new Map(), [(ActionModes, ActionModesResult), (Replies, RepliesResult)], []);

    [Fact]
    public void Input_HasEveryonesNumbersByPseudonym_AndNoNamesOrIds()
    {
        var input = Input();

        Assert.Equal(
            [new SynthesisPerson("P1", "facilitator", 0.625, 4, 1, 0, 3), new SynthesisPerson("P2", "member", 0.375, 4, 0, 1, 0)],
            input.People);
    }

    [Theory]
    [InlineData(0.37723993483825935, 0.377)]
    [InlineData(0.0625, 0.063)]
    [InlineData(0.5005, 0.501)] // the report shows 50.1 %; rounding the double gives 0.5
    public void Input_RoundsTheSpeakingShareLikeTheReport(double share, double sent)
    {
        var turnTaking = TurnTaking with { Participants = [TurnTaking.Participants[0] with { SpeakingShare = share }, TurnTaking.Participants[1]] };

        var input = Synthesis.BuildInput(Session, turnTaking, new Map(), [(ActionModes, ActionModesResult)], []);

        Assert.Equal(sent, input.People[0].SpeakingShare);
    }

    [Fact]
    public void Input_SendsTheCountsInFull_AndBoundsTheExamples()
    {
        var actionModes = Input().Lenses[0];

        Assert.Equal(("action-modes", "Action modes"), (actionModes.Lens, actionModes.Framework));
        Assert.Equal(4, actionModes.Codes["P1"]["move"]);
        Assert.Equal(1, actionModes.Codes["P2"]["follow"]);
        // The pattern's findings (u0007, u0008), then up to three moves of P1's: four moves exist, the fourth is u0007.
        Assert.Equal(["u0007", "u0008", "u0001", "u0003", "u0005"], actionModes.Examples.Select(f => f.Evidence[0]));
        Assert.Single(actionModes.Patterns);
        Assert.Empty(actionModes.Positions);
        Assert.Empty(actionModes.Replies);
    }

    [Fact]
    public void Input_GivesReplyPairsForAReplyLens()
    {
        var replies = Input().Lenses[1];

        var pair = Assert.Single(replies.Replies);
        Assert.Equal(("P2", "P1", 1), (pair.From, pair.To, pair.Codes["builds_on"]));
    }

    [Fact]
    public void ActNamingTwoPeople_CreditsBoth_AReplyOnlyItsReplier()
    {
        var shared = new LensFinding("move", ["P1", "P2"], ["u0001"], "Both act.", FindingConfidence.High);
        var acts = Synthesis.BuildInput(Session, TurnTaking, new Map(),
            [(ActionModes, new LensResult("action-modes", LensStatus.Completed, [shared], 0, 1, null))], []).Lenses[0];
        var replies = Input().Lenses[1];

        Assert.Equal(["P1", "P2"], acts.Codes.Keys);
        Assert.Equal(["P2"], replies.Codes.Keys);
    }

    [Fact]
    public void LensWithoutPersonScope_SendsOnlyTotals()
    {
        var group = ActionModes with { ConsentScope = ConsentScope.Group, Views = [LensView.PositionPlot], Codes = ["UPF", "DN"] };
        var acts = new LensResult("action-modes", LensStatus.Completed, [Act("UPF", "P1", "u0001"), Act("DN", "P2", "u0002")], 0, 1, null,
            Patterns: [new DetectedPattern("action-modes.untested_agreement", ["u0001"], ["P1"])]);

        var lens = Synthesis.BuildInput(Session, TurnTaking, new Map(), [(group, acts)], []).Lenses[0];

        Assert.Equal(new Dictionary<string, int> { ["DN"] = 1, ["UPF"] = 1 }, lens.CodeTotals);
        Assert.Equal(new Dictionary<string, int> { ["action-modes.untested_agreement"] = 1 }, lens.PatternCounts);
        Assert.Empty(lens.Codes);
        Assert.Empty(lens.Positions);
        Assert.Empty(lens.Replies);
        Assert.Empty(lens.Patterns);
        Assert.Empty(lens.Examples);
    }

    [Fact]
    public void LensesWithoutAResult_AreNamedByIdAndStatus_NeverByReason()
    {
        var skipped = new LensResult("reply-relations", LensStatus.Skipped, [], 0, 0, "Dana has not consented.");

        var input = Synthesis.BuildInput(Session, TurnTaking, new Map(), [(ActionModes, ActionModesResult)], [(Replies, skipped)]);

        Assert.Equal([new SynthesisNotCompleted("reply-relations", "skipped")], input.NotCompleted);
    }

    [Fact]
    public void Input_SaysWhatMayBeCited()
    {
        var input = Input();

        Assert.Equal(["u0001", "u0002", "u0003", "u0005", "u0007", "u0008"], input.CitableIds.Order(StringComparer.Ordinal));
        Assert.Equal(["action-modes.untested_agreement"], input.DetectedPatterns);
    }

    private static SynthesisResult Answer(params SynthesisObservation[] observations) =>
        new(LensStatus.Completed, observations, 0, 1, null, null, "m", null, 1);

    public static TheoryData<SynthesisObservation> Unsupported => new()
    {
        new SynthesisObservation("P1 led.", ["P1"], ["u0004"], null), // u0004 was never sent
        new SynthesisObservation("P1 led.", ["P1"], [], null), // cites nothing
        new SynthesisObservation("P3 led.", ["P3"], ["u0001"], null), // no such person
        new SynthesisObservation("P1 led.", ["P1"], ["u0001"], "action-modes.proposal_objection_loop"), // not detected
        new SynthesisObservation("P1 is a narcissist.", ["P1"], ["u0001"], null), // rule 4
        new SynthesisObservation("P2 moved first.", ["P2"], ["u0001"], null), // u0001 is P1's: nothing cited shows P2
        new SynthesisObservation("P1 moved; P2 agreed.", ["P1"], ["u0001"], null), // the text names P2, the point doesn't
        new SynthesisObservation("P1 moved.", ["P1"], ["u0001"], "action-modes.untested_agreement"), // detected, but not at u0001
    };

    [Fact]
    public void AbsentPersonMentionedInACitedUtterance_MayBeNamedInTheText()
    {
        // P3 isn't a participant: a workspace person who wasn't there, scrubbed to P3 in u0001's text (M4 Step 0).
        var session = Session with { Utterances = [Session.Utterances[0] with { Text = "Let's ask P3 for the budget." }, .. Session.Utterances.Skip(1)] };
        var point = new SynthesisObservation("P1 proposed asking P3 for the budget.", ["P1"], ["u0001"], null);
        var unmentioned = new SynthesisObservation("P1 proposed asking P4.", ["P1"], ["u0001"], null);

        var kept = Synthesis.KeepSupported(Answer(point, unmentioned), Input(), session);

        Assert.Same(point, Assert.Single(kept.Observations));
        Assert.Equal(1, kept.Dropped);
    }

    [Fact]
    public void Positions_AreSentAsNetShares_AndCodeTotalsInFull()
    {
        var field = ActionModes with { Id = "interaction-field", Views = [LensView.PositionPlot] };
        var acts = new LensResult("interaction-field", LensStatus.Completed,
            [Act("UPF", "P1", "u0001"), Act("U", "P1", "u0003"), Act("DN", "P2", "u0002")], 0, 1, null);

        var lens = Synthesis.BuildInput(Session, TurnTaking, new Map(), [(field, acts)], []).Lenses[0];

        Assert.Equal(new SynthesisPosition("P1", 2, true, 1, 0.5, 0.5), lens.Positions[0]);
        Assert.Equal(new SynthesisPosition("P2", 1, true, -1, -1, 0), lens.Positions[1]);
        Assert.Equal(new Dictionary<string, int> { ["DN"] = 1, ["U"] = 1, ["UPF"] = 1 }, lens.CodeTotals);
    }

    [Fact]
    public void ReplyTarget_IsShownByTheCitedReply()
    {
        // u0002 is P2's reply to P1: citing it shows both.
        var reply = new SynthesisObservation("P2 built on P1's opening.", ["P2", "P1"], ["u0002"], null);

        Assert.Same(reply, Assert.Single(Synthesis.KeepSupported(Answer(reply), Input(), Session).Observations));
    }

    [Fact]
    public void Examples_TakeOnlyTheFirstPatternsOfADetector_ButEveryPatternIsSent()
    {
        // Five compliance patterns on u0001–u0005 alone: only the first three bring their findings along.
        var acts = Enumerable.Range(1, 5).Select(i => Act("move", "P1", $"u{i:0000}")).ToList();
        var patterns = Enumerable.Range(1, 5).Select(i => new DetectedPattern("action-modes.untested_agreement", [$"u{i:0000}"], ["P1"])).ToList();
        var result = new LensResult("action-modes", LensStatus.Completed, acts, 0, 1, null, Patterns: patterns);

        var actionModes = Synthesis.BuildInput(Session, TurnTaking, new Map(), [(ActionModes, result)], []).Lenses[0];

        Assert.Equal(Synthesis.MaxPatternsWithExamples, actionModes.Examples.Count); // the pattern findings are also P1's first three moves
        Assert.Equal(5, actionModes.Patterns.Count);
    }

    [Theory]
    [MemberData(nameof(Unsupported))]
    public void UnsupportedObservation_IsDroppedAndCounted(SynthesisObservation observation)
    {
        var supported = new SynthesisObservation("P1 made four moves; P2 followed the last one.", ["P1", "P2"], ["u0007", "u0008"], "action-modes.untested_agreement");

        var kept = Synthesis.KeepSupported(Answer(supported, observation), Input(), Session);

        Assert.Same(supported, Assert.Single(kept.Observations));
        Assert.Equal(1, kept.Dropped);
    }

    [Fact]
    public void ObservationAboutTheGroup_NeedsNoParticipants()
    {
        var group = new SynthesisObservation("Most acts were moves.", [], ["u0001"], null);

        Assert.Single(Synthesis.KeepSupported(Answer(group), Input(), Session).Observations);
    }
}
