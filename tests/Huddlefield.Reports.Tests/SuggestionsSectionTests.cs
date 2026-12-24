using Huddlefield.Core;

namespace Huddlefield.Reports.Tests;

public class SuggestionsSectionTests
{
    private static readonly Session Meeting = new(
        "id", null, null, "meeting.vtt", "en",
        [new Participant("a1", "Chen Wu", null, ConversationRole.Member)],
        [new Utterance("u0001", "a1", 5, 6, "Okay.", false), new Utterance("u0002", "a1", 65.5, 66, "Fine.", false)],
        []);

    private static readonly PlaybookEntry Entry = new(
        "low-speaking-share", 1, "Low speaking share", "d", "f", "c", new PlaybookTrigger(3, null, null),
        [
            new Remedy("open-with-go-around", RemedyAudience.Facilitator, "Open each topic with a go-around."),
            new Remedy("bring-one-point", RemedyAudience.Person, "Bring one prepared point."),
        ],
        new SuccessCheck(TriggerMetric.SpeakingShareVsEven, null, null, null, CheckDirection.Increase, 0.75));

    [Fact]
    public void NothingToShow_IsNoSection() =>
        Assert.Equal("", MarkdownReport.RenderSuggestions(Meeting, [], [], 0, []));

    [Fact]
    public void ASuggestion_ShowsItsRemediesExplanationTimestampsAndCheck()
    {
        var section = MarkdownReport.RenderSuggestions(Meeting,
            [new SuggestionShown(Entry, "Chen Wu", ["open-with-go-around", "bring-one-point"], "Chen Wu spoke\ntwice.", ["u0001", "u0002"])], [], 0, []);

        Assert.Equal(
            "\n## Suggestions\n\nFor the coach only: not shared with participants. Remedies come from the reviewed playbook; "
            + "checks are computed from stored numbers, not by a model.\n"
            + "\n### New this run\n\n**Low speaking share: Chen Wu** (low-speaking-share v1)\n\n"
            + "- Try (facilitator): Open each topic with a go-around. (open-with-go-around)\n"
            + "- Try (Chen Wu): Bring one prepared point. (bring-one-point)\n"
            + "- Why: Chen Wu spoke twice. (at 00:05.0, 01:05.5)\n"
            + "- Check next session: Chen Wu's speaking share against an even share at least 0.75.\n",
            section);
    }

    [Theory]
    [InlineData(SuggestionStatus.Improved, false, "improved on 2026-10-22 (0.1 → 1.45, target 0.75)")]
    [InlineData(SuggestionStatus.Worse, true, "worse on 2026-10-22 (at least 0.1 → 1.45, target 0.75)")]
    [InlineData(SuggestionStatus.Open, false, "open: no later stored session can be checked yet")]
    [InlineData(SuggestionStatus.Closed, false, "closed: its playbook entry or lens changed, so it can't be checked like for like")]
    public void ACheck_ReadsAsItsStatus(SuggestionStatus status, bool lowerBound, string expected)
    {
        var outcome = status is SuggestionStatus.Open or SuggestionStatus.Closed
            ? new CheckOutcome(status, null, null, null, null)
            : new CheckOutcome(status, Guid.NewGuid(), new DateOnly(2026, 10, 22), 0.1, 1.45, lowerBound);

        var section = MarkdownReport.RenderSuggestions(Meeting, [],
            [new CheckShown("low-speaking-share", "Chen Wu", new DateOnly(2026, 10, 15), status, outcome, 0.75)], 0, []);

        Assert.EndsWith($"\n### Last time's checks\n\n- low-speaking-share (Chen Wu), suggested 2026-10-15: {expected}.\n", section, StringComparison.Ordinal);
        Assert.DoesNotContain("### New this run", section, StringComparison.Ordinal);
    }

    [Fact]
    public void ACheckLeftAsItIs_ShowsOnlyItsStoredStatus()
    {
        var section = MarkdownReport.RenderSuggestions(Meeting, [],
            [new CheckShown("untested-agreement", "team", new DateOnly(2026, 10, 15), SuggestionStatus.Unchanged, null, null)], 0, []);

        Assert.Contains("- untested-agreement (team), suggested 2026-10-15: unchanged (checked earlier).\n", section, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1, "- 1 earlier suggestion is not shown: ")]
    [InlineData(2, "- 2 earlier suggestions are not shown: ")]
    public void HiddenChecks_AreOnlyCounted(int hidden, string expected)
    {
        var section = MarkdownReport.RenderSuggestions(Meeting, [], [], hidden, []);

        Assert.Contains("### Last time's checks\n\n" + expected, section, StringComparison.Ordinal);
    }

    [Fact]
    public void AMatchWithoutASuggestion_IsListedWithItsReason()
    {
        var section = MarkdownReport.RenderSuggestions(Meeting, [], [], 0,
            [new NotSuggested("low-speaking-share", "Chen Wu", "run analyze with --suggest to pick remedies (paid)")]);

        Assert.EndsWith("\n### Matched, not suggested\n\n- low-speaking-share (Chen Wu): run analyze with --suggest to pick remedies (paid).\n",
            section, StringComparison.Ordinal);
    }
}
