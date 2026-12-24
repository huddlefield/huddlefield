using Huddlefield.Core;

namespace Huddlefield.Reports.Tests;

public class SummaryTests
{
    private static readonly LensDefinition ActionModes = new(
        "action-modes", "claude-sonnet-5-5", "medium", "p", "{}", LensRequirements.None, "Action modes", ["move", "follow"], ConsentScope.RoleProfile, 2);

    private static readonly Session Planning = new(
        "s1", "Planning", null, "test", "en",
        [new Participant("dana", "Dana Lee", null, ConversationRole.Facilitator), new Participant("sam", "Sam Ortiz", null, ConversationRole.Member)],
        [
            new Utterance("u0001", "dana", 0, 5, "Let's ship on Friday.", false),
            new Utterance("u0002", "sam", 6, 9, "Friday works.", false),
            new Utterance("u0003", "dana", 75, 80, "And the notes too.", false),
        ],
        []);

    private static string Render(SynthesisResult summary)
    {
        var lens = new LensResult("action-modes", LensStatus.Completed, [new LensFinding("move", ["dana"], ["u0001"], "Dana Lee proposes.", FindingConfidence.High)], 0, 1, null);
        var analysis = new AnalysisResult([], TurnTakingMetrics.Calculate(Planning), [lens], [], summary);
        return MarkdownReport.Render(Planning, analysis, [ActionModes], "demo");
    }

    private static SynthesisResult Completed(params SynthesisObservation[] points) =>
        new(LensStatus.Completed, points, 0, 1, null, new LensUsage(900, 0, 0, 80), "claude-sonnet-5-5", "claude-sonnet-5-5", 1);

    [Fact]
    public void Summary_ComesBeforeTheLensSections_WithNamesMomentsAndPattern()
    {
        var report = Render(Completed(
            new SynthesisObservation("Dana Lee made the moves; Sam Ortiz followed each one.", ["dana", "sam"], ["u0001", "u0002"], "action-modes.untested_agreement"),
            new SynthesisObservation("Most acts were moves.", [], ["u0003"], null)));

        var summary = report.IndexOf("## Summary\n", StringComparison.Ordinal);
        Assert.InRange(summary, 0, report.IndexOf("## Lens:", StringComparison.Ordinal));
        Assert.Contains("Written by the model from the lens results below", report, StringComparison.Ordinal);
        Assert.Contains(
            "- Dana Lee made the moves; Sam Ortiz followed each one. (Dana Lee, Sam Ortiz; at 00:00.0, 00:06.0; pattern: Untested agreement)\n",
            report, StringComparison.Ordinal);
        Assert.Contains("- Most acts were moves. (at 01:15.0)\n", report, StringComparison.Ordinal);
        Assert.Contains("- summary v1 (claude-sonnet-5-5): 900 input tokens", report, StringComparison.Ordinal);
    }

    [Fact]
    public void SummaryWithoutAnAnswer_SaysWhy_AndTheLensSectionsStillShow()
    {
        var report = Render(new SynthesisResult(LensStatus.Inconclusive, [], 0, 2, "No valid answer after 2 attempts: x", null, "claude-sonnet-5-5", null, 1));

        Assert.Contains("Summary not available (inconclusive): No valid answer after 2 attempts: x\n", report, StringComparison.Ordinal);
        Assert.Contains("## Lens: Action modes", report, StringComparison.Ordinal);
    }

    [Fact]
    public void DroppedPoints_AreCounted()
    {
        var report = Render(Completed(new SynthesisObservation("Most acts were moves.", [], ["u0003"], null)) with { Dropped = 2 });

        Assert.Contains("2 point(s) dropped for citing what the summary wasn't given, or for their wording.", report, StringComparison.Ordinal);
    }

    [Fact]
    public void NoSummary_NoSection()
    {
        var analysis = new AnalysisResult([], TurnTakingMetrics.Calculate(Planning), [], []);

        Assert.DoesNotContain("## Summary", MarkdownReport.Render(Planning, analysis, [], "demo"), StringComparison.Ordinal);
    }
}
