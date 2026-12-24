using Huddlefield.Core;

namespace Huddlefield.Reports.Tests;

public class LensSectionTests
{
    [Fact]
    public void TwoParticipantsWithTheSameLabel_StayTwoRows()
    {
        var session = new Session(
            "id", null, null, "same-label.vtt", "en",
            [
                new Participant("a1", "Alex", null, ConversationRole.Member),
                new Participant("a2", "Alex", null, ConversationRole.Member),
            ],
            [
                new Utterance("u0001", "a1", 0, 5, "Let's start.", false),
                new Utterance("u0002", "a2", 6, 10, "Agreed.", false),
                new Utterance("u0003", "a2", 11, 15, "And let's ship.", false),
            ],
            []);
        var lens = new LensDefinition("action-modes", "m", "medium", "p", "{}", LensRequirements.None, "Action modes", ["move", "follow"], ConsentScope.RoleProfile, 1);
        LensFinding[] findings =
        [
            new("move", ["a1"], ["u0001"], "Opens.", FindingConfidence.High),
            new("follow", ["a2"], ["u0002"], "Agrees.", FindingConfidence.High),
            new("move", ["a2"], ["u0003"], "Proposes shipping.", FindingConfidence.High),
        ];
        var analysis = new AnalysisResult([], TurnTakingMetrics.Calculate(session),
            [new LensResult("action-modes", LensStatus.Completed, findings, 0, 1, null)], []);

        var report = MarkdownReport.Render(session, analysis, [lens], "demo");

        Assert.Contains("| Alex | 1 (100.0 %) | 0 | 1 |", report, StringComparison.Ordinal);
        Assert.Contains("| Alex | 1 (50.0 %) | 1 (50.0 %) | 2 |", report, StringComparison.Ordinal);
        Assert.Contains("- 00:00.0 — Alex — move — Opens.", report, StringComparison.Ordinal);
    }

    [Fact]
    public void FindingsDroppedForWording_AreReported()
    {
        var session = new Session(
            "id", null, null, "x.vtt", "en",
            [new Participant("a1", "Alex", null, ConversationRole.Member)],
            [new Utterance("u0001", "a1", 0, 5, "Let's start.", false)],
            []);
        var lens = new LensDefinition("action-modes", "m", "medium", "p", "{}", LensRequirements.None, "Action modes", ["move"], ConsentScope.RoleProfile, 1);
        var analysis = new AnalysisResult([], TurnTakingMetrics.Calculate(session),
            [new LensResult("action-modes", LensStatus.Completed, [new LensFinding("move", ["a1"], ["u0001"], "Opens.", FindingConfidence.High)], 0, 1, null, DroppedForWording: 2)], []);

        var report = MarkdownReport.Render(session, analysis, [lens], "demo");

        Assert.Contains("2 finding(s) dropped for personality or diagnosis wording.", report, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("claude-sonnet-5-5", "- action-modes (claude-sonnet-5-5): 10 input tokens (0 from cache, 0 written to cache), 5 output tokens\n")]
    [InlineData("claude-opus-4-8", "- action-modes (claude-sonnet-5-5): 10 input tokens (0 from cache, 0 written to cache), 5 output tokens; answered by claude-opus-4-8 (refusal fallback)\n")]
    public void UsageLine_NamesTheModel_AndAFallbackThatAnswered(string answered, string line)
    {
        var session = new Session(
            "id", null, null, "x.vtt", "en",
            [new Participant("a1", "Alex", null, ConversationRole.Member)],
            [new Utterance("u0001", "a1", 0, 5, "Let's start.", false)],
            []);
        var lens = new LensDefinition("action-modes", "claude-sonnet-5-5", "medium", "p", "{}", LensRequirements.None, "Action modes", ["move"], ConsentScope.RoleProfile, 1);
        var analysis = new AnalysisResult([], TurnTakingMetrics.Calculate(session),
            [new LensResult("action-modes", LensStatus.Completed, [], 0, 1, null, new LensUsage(10, 0, 0, 5), Model: "claude-sonnet-5-5", AnsweredModel: answered)], []);

        var report = MarkdownReport.Render(session, analysis, [lens], "demo");

        Assert.Contains(line, report, StringComparison.Ordinal);
    }

    private static (Session Session, LensFinding[] Findings) TwoActs()
    {
        var session = new Session(
            "id", null, null, "x.vtt", "en",
            [new Participant("a1", "Alex", null, ConversationRole.Member), new Participant("b1", "Bea", null, ConversationRole.Member)],
            [new Utterance("u0001", "a1", 0, 5, "Let's start.", false), new Utterance("u0002", "b1", 6, 9, "Yes.", false)],
            []);
        return (session, [
            new LensFinding("move", ["a1"], ["u0001"], "Opens.", FindingConfidence.High),
            new LensFinding("follow", ["b1"], ["u0002", "u0001"], "Agrees.", FindingConfidence.High),
        ]);
    }

    [Theory]
    [InlineData(false, "")]
    [InlineData(true, "\nStuck patterns (found in code from the coded acts): none.\n")]
    public void SequenceView_ShowsTransitions_AndSaysWhenNoPatternWasFound(bool withDetectors, string patternLine)
    {
        var (session, findings) = TwoActs();
        var lens = new LensDefinition("action-modes", "m", "medium", "p", "{}", LensRequirements.None, "Action modes", ["move", "follow"], ConsentScope.RoleProfile, 1,
            [LensView.SequencePatterns], withDetectors ? ["action-modes.unanswered_proposals"] : null);
        var analysis = new AnalysisResult([], TurnTakingMetrics.Calculate(session),
            [new LensResult("action-modes", LensStatus.Completed, findings, 0, 1, null)], []);

        var report = MarkdownReport.Render(session, analysis, [lens], "demo");

        // The section is the report's last: no usage was reported.
        Assert.EndsWith(
            "## Lens: Action modes\n\nAct sequences: how often each act was directly followed by each act.\n\n"
            + "| Act | then move | then follow |\n|---|---:|---:|\n| move | 0 | 1 |\n| follow | 0 | 0 |\n" + patternLine,
            report, StringComparison.Ordinal);
        Assert.DoesNotContain("| Participant | move", report, StringComparison.Ordinal);
        Assert.DoesNotContain("— Opens.", report, StringComparison.Ordinal);
    }
}
