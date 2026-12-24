using Huddlefield.Core;

namespace Huddlefield.Reports.Tests;

public class ReplyMatrixTests
{
    private static readonly LensDefinition Lens = new(
        "reply-relations", "m", "medium", "p", "{}", LensRequirements.None, "Reply relations",
        ["builds_on", "agrees", "challenges", "dismisses", "ignores"], ConsentScope.Pairs, 1, [LensView.ReplyMatrix], Shape: FindingShape.Replies);

    private static readonly Session Planning = new(
        "s1", "Planning", null, "test", "en",
        [
            new Participant("dana", "Dana | lead", null, ConversationRole.Facilitator),
            new Participant("sam", "Sam", null, ConversationRole.Member),
            new Participant("ari", "Ari", null, ConversationRole.Member),
        ],
        [
            new Utterance("u0001", "dana", 0, 5, "Can we ship on Friday?", false),
            new Utterance("u0002", "sam", 6, 9, "Friday works, and I can draft the notes.", false),
            new Utterance("u0003", "ari", 10, 14, "Friday is too early, the tests are red.", false),
            new Utterance("u0004", "dana", 15, 19, "Who owns the tests?", false),
            new Utterance("u0005", "sam", 20, 24, "Let's talk budget.", false),
            new Utterance("u0006", "ari", 25, 29, "The vendor quote came in this morning.", false),
        ],
        []);

    private static string Render(params LensFinding[] replies)
    {
        var analysis = new AnalysisResult([], TurnTakingMetrics.Calculate(Planning),
            [new LensResult("reply-relations", LensStatus.Completed, replies, 0, 1, null)], []);
        var report = MarkdownReport.Render(Planning, analysis, [Lens], "demo");
        return report[report.IndexOf("## Lens:", StringComparison.Ordinal)..];
    }

    private static LensFinding Reply(string code, string from, string to, string utterance, string target) =>
        new(code, [from, to], [utterance, target], "r", FindingConfidence.High);

    [Fact]
    public Task PairsAndUnansweredQuestions() =>
        Verify(
            Render(
                Reply("builds_on", "sam", "dana", "u0002", "u0001"),
                Reply("challenges", "ari", "dana", "u0003", "u0001"),
                Reply("ignores", "sam", "dana", "u0005", "u0004")),
            extension: "md");

    [Fact]
    public void DroppedReplies_SayWhyTheyCanBeDropped()
    {
        var analysis = new AnalysisResult([], TurnTakingMetrics.Calculate(Planning),
            [new LensResult("reply-relations", LensStatus.Completed, [Reply("agrees", "sam", "dana", "u0002", "u0001")], 2, 1, null)], []);

        var report = MarkdownReport.Render(Planning, analysis, [Lens], "demo");

        Assert.Contains(
            "2 finding(s) dropped for citing unknown utterances or participants, or a target that isn't an earlier utterance by someone else.",
            report, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryReplyDropped_StillShowsTheDropCountAndTheOpenQuestions()
    {
        // "Nobody replied" and "every reply failed validation" must not look the same.
        var analysis = new AnalysisResult([], TurnTakingMetrics.Calculate(Planning),
            [new LensResult("reply-relations", LensStatus.Completed, [], 16, 1, null)], []);

        var report = MarkdownReport.Render(Planning, analysis, [Lens], "demo");

        Assert.Contains("No findings.\n\nQuestions no coded reply took up (a reply coded ignores doesn't take one up):\n", report, StringComparison.Ordinal);
        Assert.Contains("16 finding(s) dropped for citing unknown utterances or participants, or a target", report, StringComparison.Ordinal);
    }

    [Fact]
    public void ActFindings_GetALineInsteadOfTheView()
    {
        var analysis = new AnalysisResult([], TurnTakingMetrics.Calculate(Planning),
            [new LensResult("reply-relations", LensStatus.Completed, [new LensFinding("agrees", ["sam"], ["u0002"], "r", FindingConfidence.High)], 0, 1, null)], []);

        var report = MarkdownReport.Render(Planning, analysis, [Lens with { Shape = FindingShape.Acts }], "demo");

        Assert.Contains("No reply view: this lens's findings are not replies.\n", report, StringComparison.Ordinal);
    }

    [Fact]
    public void CodeTable_CreditsOnlyTheReplier()
    {
        var lens = Lens with { Views = [LensView.CodeTable] };
        var analysis = new AnalysisResult([], TurnTakingMetrics.Calculate(Planning),
            [new LensResult("reply-relations", LensStatus.Completed, [Reply("agrees", "sam", "dana", "u0002", "u0001")], 0, 1, null)], []);

        var report = MarkdownReport.Render(Planning, analysis, [lens], "demo");

        Assert.Contains("| Sam | 0 | 1 (100.0 %) | 0 | 0 | 0 | 1 |", report, StringComparison.Ordinal);
        Assert.Contains("| Dana \\| lead | 0 | 0 | 0 | 0 | 0 | 0 |", report, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryQuestionTakenUp_SaysNone()
    {
        var report = Render(
            Reply("agrees", "sam", "dana", "u0002", "u0001"),
            Reply("builds_on", "sam", "dana", "u0005", "u0004"));

        Assert.Contains("Questions no coded reply took up: none.\n", report, StringComparison.Ordinal);
    }
}
