namespace Huddlefield.Core.Tests;

public class ActionModePatternsTests
{
    // One act per entry, coding utterances u0001, u0002… in order: "P1 move", or "P2 follow 1" to cite u0001.
    private static List<LensFinding> Acts(params string[] acts) =>
    [
        .. acts.Select((act, i) =>
        {
            var parts = act.Split(' ');
            List<string> evidence = [Id(i + 1), .. parts.Skip(2).Select(n => Id(int.Parse(n, System.Globalization.CultureInfo.InvariantCulture)))];
            return new LensFinding(parts[1], [parts[0]], evidence, "r", FindingConfidence.High);
        }),
    ];

    private static string Id(int n) => $"u{n:0000}";

    private static IReadOnlyList<DetectedPattern> Detect(PatternDetector detector, List<LensFinding> acts) => detector.Find(acts);

    [Fact]
    public void UntestedAgreement_IsSixMovesAndFollowsInARow()
    {
        var acts = Acts("P1 move", "P2 follow 1", "P1 move", "P2 follow 3", "P1 move", "P2 follow 5", "P3 bystand", "P3 oppose 5");

        var pattern = Assert.Single(Detect(ActionModePatterns.UntestedAgreement, acts));

        Assert.Equal(["u0001", "u0002", "u0003", "u0004", "u0005", "u0006"], pattern.Utterances);
        Assert.Equal(["P1", "P2"], pattern.Participants);
        Assert.Equal("6 acts in a row were moves and follows, with no oppose or bystand.", ActionModePatterns.UntestedAgreement.Describe(pattern));
    }

    [Theory]
    [InlineData("P1 move", "P2 follow 1", "P1 move", "P2 follow 3", "P1 move")]
    [InlineData("P1 move", "P2 follow 1", "P3 follow 1", "P2 follow 1", "P3 follow 1", "P2 follow 1")]
    [InlineData("P1 move", "P1 follow 1", "P1 move", "P1 follow 3", "P1 move", "P1 follow 5")]
    [InlineData("P1 move", "P2 follow 1", "P1 move", "P3 oppose 3", "P2 follow 3", "P1 move", "P2 follow 6")]
    public void UntestedAgreement_NeedsSixActsTwoMovesTwoFollowsAndTwoPeople(params string[] acts) =>
        Assert.Empty(Detect(ActionModePatterns.UntestedAgreement, Acts(acts)));

    [Fact]
    public void ProposalObjectionLoop_IsFourAlternatingMovesAndOpposes()
    {
        // The prompt's stuck example: dates proposed and opposed until a bystand names it.
        var acts = Acts("P1 move", "P2 oppose 1", "P1 move", "P2 oppose 3", "P3 bystand", "P2 move", "P1 follow 6");

        var pattern = Assert.Single(Detect(ActionModePatterns.ProposalObjectionLoop, acts));

        Assert.Equal(["u0001", "u0002", "u0003", "u0004"], pattern.Utterances);
        Assert.Equal("4 acts in a row alternated between moves and opposes, with no follow or bystand.", ActionModePatterns.ProposalObjectionLoop.Describe(pattern));
    }

    [Theory]
    [InlineData("P1 move", "P2 oppose 1", "P1 move")]
    [InlineData("P1 move", "P2 oppose 1", "P2 oppose 1", "P1 move")]
    [InlineData("P1 move", "P1 oppose 1", "P1 move", "P1 oppose 3")]
    public void ProposalObjectionLoop_NeedsFourAlternatingActsAndTwoPeople(params string[] acts) =>
        Assert.Empty(Detect(ActionModePatterns.ProposalObjectionLoop, Acts(acts)));

    [Fact]
    public void ProposalObjectionLoop_AfterARepeatedOppose_StartsAgain()
    {
        var acts = Acts("P1 move", "P2 oppose 1", "P3 oppose 1", "P1 move", "P2 oppose 4", "P1 move");

        var pattern = Assert.Single(Detect(ActionModePatterns.ProposalObjectionLoop, acts));

        Assert.Equal(["u0003", "u0004", "u0005", "u0006"], pattern.Utterances);
    }

    [Fact]
    public void UnansweredProposals_IsThreeMovesNobodyTakesUp()
    {
        var acts = Acts("P1 move", "P2 move", "P3 move", "P1 bystand");

        var pattern = Assert.Single(Detect(ActionModePatterns.UnansweredProposals, acts));

        Assert.Equal(["P1", "P2", "P3"], pattern.Participants);
        Assert.Equal("3 moves in a row, and nobody followed or opposed any of them.", ActionModePatterns.UnansweredProposals.Describe(pattern));
    }

    [Theory]
    [InlineData("P1 move", "P2 move", "P3 move", "P1 follow 2")]
    [InlineData("P1 move", "P2 move", "P3 move", "P1 oppose 3")]
    [InlineData("P1 move", "P2 move")]
    [InlineData("P1 move", "P1 move", "P1 move")]
    public void UnansweredProposals_EndsWhenAMoveIsTakenUp_AndNeedsThreeMovesAndTwoPeople(params string[] acts) =>
        Assert.Empty(Detect(ActionModePatterns.UnansweredProposals, Acts(acts)));

    [Fact]
    public void UnansweredProposals_StillCountsTheUnansweredMovesBeforeOneThatIsTakenUp()
    {
        // u0004 is followed, so it ends the run; u0001–u0003 were three ignored moves by three people.
        var acts = Acts("P1 move", "P2 move", "P3 move", "P1 move", "P2 follow 4");

        var pattern = Assert.Single(Detect(ActionModePatterns.UnansweredProposals, acts));

        Assert.Equal(["u0001", "u0002", "u0003"], pattern.Utterances);
    }

    [Fact]
    public void PassedOverObservation_IsABystandTheSameSequenceRunsPast()
    {
        var acts = Acts("P1 move", "P2 follow 1", "P1 move", "P3 bystand", "P2 follow 3", "P1 move", "P2 follow 6");

        var pattern = Assert.Single(Detect(ActionModePatterns.PassedOverObservation, acts));

        Assert.Equal(["u0001", "u0002", "u0003", "u0004", "u0005", "u0006", "u0007"], pattern.Utterances);
        Assert.Equal(["P1", "P2", "P3"], pattern.Participants);
    }

    [Fact]
    public void PassedOverObservation_AlsoMatchesProposalObjectionLoopOnBothSides()
    {
        var acts = Acts("P1 move", "P2 oppose 1", "P1 move", "P3 bystand", "P2 oppose 3", "P1 move", "P2 oppose 6");

        Assert.Single(Detect(ActionModePatterns.PassedOverObservation, acts));
    }

    [Theory]
    [InlineData("P1 move", "P2 follow 1", "P1 move", "P3 bystand", "P2 oppose 3", "P1 move", "P2 follow 6")]
    [InlineData("P1 move", "P2 follow 1", "P3 bystand", "P2 follow 1", "P1 move", "P2 follow 5")]
    [InlineData("P1 move", "P2 follow 1", "P1 move", "P3 bystand", "P2 follow 4", "P1 move", "P2 follow 6")]
    [InlineData("P1 move", "P2 move", "P1 move", "P3 bystand", "P2 move", "P1 move", "P2 move")]
    public void PassedOverObservation_NotWhenTheSequenceChangesIsShortOrTheBystandIsTakenUp(params string[] acts) =>
        Assert.Empty(Detect(ActionModePatterns.PassedOverObservation, Acts(acts)));

    [Fact]
    public void Catalogue_FindsDetectorsByIdAndRunsThemInTheGivenOrder()
    {
        var acts = Acts("P1 move", "P2 move", "P3 move", "P1 oppose 3");

        var patterns = PatternDetectors.Detect(["action-modes.proposal_objection_loop", "action-modes.unanswered_proposals"], acts);

        Assert.Equal(ActionModePatterns.ProposalObjectionLoop, PatternDetectors.Find("action-modes.proposal_objection_loop"));
        Assert.Null(PatternDetectors.Find("action-modes.covert_opposition"));
        Assert.Empty(patterns);
        Assert.Throws<ArgumentException>(() => PatternDetectors.Detect(["nope"], acts));
    }

    [Fact]
    public void Transitions_CountWhatActFollowsWhat()
    {
        var acts = Acts("P1 move", "P2 follow 1", "P1 move", "P2 follow 3", "P3 oppose 3");

        var transitions = ActSequence.Transitions(acts);

        Assert.Equal(2, transitions[("move", "follow")]);
        Assert.Equal(1, transitions[("follow", "move")]);
        Assert.Equal(1, transitions[("follow", "oppose")]);
        Assert.Equal(3, transitions.Count);
    }

    [Fact]
    public void Order_IsTranscriptOrderOfTheCodedUtterance()
    {
        var acts = Acts("P1 move", "P2 follow 1", "P3 bystand");

        var ordered = ActSequence.Order(["u0001", "u0002", "u0003"], [acts[2], acts[0], acts[1]]);

        Assert.Equal(["move", "follow", "bystand"], ordered.Select(a => a.Code));
    }
}
