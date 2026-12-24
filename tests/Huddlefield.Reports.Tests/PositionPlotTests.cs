using Huddlefield.Core;

namespace Huddlefield.Reports.Tests;

public class PositionPlotTests
{
    private static readonly LensDefinition Lens = new(
        "interaction-field", "m", "medium", "p", "{}", LensRequirements.None, "Interaction field", ["AVE", "UF", "D"], ConsentScope.RoleProfile, 1,
        [LensView.PositionPlot]);

    // One utterance per act, 10 s apart; each act is (participant id, code).
    private static string Render(Participant[] participants, params (string Participant, string Code)[] acts)
    {
        var session = new Session(
            "id", null, null, "x.vtt", "en", participants,
            [.. acts.Select((a, i) => new Utterance($"u{i + 1:0000}", a.Participant, i * 10, i * 10 + 8, "…", false))],
            []);
        LensFinding[] findings = [.. acts.Select((a, i) => new LensFinding(a.Code, [a.Participant], [$"u{i + 1:0000}"], "r", FindingConfidence.High))];
        var analysis = new AnalysisResult([], TurnTakingMetrics.Calculate(session),
            [new LensResult("interaction-field", LensStatus.Completed, findings, 0, 1, null)], []);
        return MarkdownReport.Render(session, analysis, [Lens], "demo");
    }

    private static Participant Member(string id, string label) => new(id, label, null, ConversationRole.Member);

    // The gold labels of lenses/interaction-field/fixtures/01-launch-planning; the numbers are worked out in
    // InteractionFieldTests.
    [Fact]
    public Task LaunchPlanning()
    {
        var report = Render(
            [Member("maya", "Maya Brandt"), Member("omar", "Omar Haddad"), Member("lena", "Lena Fischer")],
            ("maya", "UF"), ("omar", "P"), ("lena", "B"), ("maya", "UF"), ("omar", "D"), ("lena", "NB"), ("omar", "DPF"),
            ("maya", "UF"), ("lena", "DF"), ("omar", "PF"), ("lena", "P"), ("maya", "UF"), ("omar", "AVE"), ("lena", "UB"),
            ("maya", "U"), ("lena", "UN"), ("omar", "DN"));

        return Verify(report[report.IndexOf("## Lens:", StringComparison.Ordinal)..], extension: "md");
    }

    [Fact]
    public void FewActs_AreTentativeAndLeftOutOfTheChart_AndNoActsShowsNoPosition()
    {
        var report = Render(
            [Member("a1", "Alex \"Al\" | lead"), Member("b1", "Bea"), Member("c1", "Cy")],
            ("a1", "UF"), ("b1", "D"), ("a1", "UF"), ("b1", "D"), ("a1", "UF"), ("a1", "UF"), ("a1", "AVE"));

        Assert.Contains("| Alex \"Al\" \\| lead | 5 | +80 % (U 4, D 0) | 0 % (P 0, N 0) | +80 % (F 4, B 0) |\n", report, StringComparison.Ordinal);
        Assert.Contains("| Bea | 2 (tentative) | −100 % (U 0, D 2) | 0 % (P 0, N 0) | 0 % (F 0, B 0) |\n", report, StringComparison.Ordinal);
        Assert.Contains("| Cy | 0 | – | – | – |\n", report, StringComparison.Ordinal);
        Assert.Contains("    \"Alex 'Al' | lead (floor +80 %)\": [0.50, 0.90]\n", report, StringComparison.Ordinal);
        Assert.DoesNotContain("\"Bea", report, StringComparison.Ordinal);
        Assert.Contains("Not in the chart (tentative, fewer than 5 acts): Bea.\n", report, StringComparison.Ordinal);
    }

    [Fact]
    public void SameLabel_GetsTwoChartPoints_AndALineBreakStaysOnOneLine()
    {
        var acts = Enumerable.Repeat(("a1", "UF"), 5).Concat(Enumerable.Repeat(("a2", "D"), 5)).Append(("b1", "D")).ToArray();

        var report = Render([Member("a1", "Alex"), Member("a2", "Alex"), Member("b1", "Bea\nLee")], acts);

        Assert.Contains("    \"Alex (floor +100 %)\": [0.50, 1.00]\n    \"Alex (2) (floor −100 %)\": [0.50, 0.50]\n", report, StringComparison.Ordinal);
        Assert.Contains("Not in the chart (tentative, fewer than 5 acts): Bea Lee.\n", report, StringComparison.Ordinal);
    }

    [Fact]
    public void ShareRoundingToZero_HasNoSign()
    {
        // One yielding act in 201: −0.5 % rounds to 0 %.
        var acts = Enumerable.Repeat(("a1", "AVE"), 200).Append(("a1", "D")).ToArray();

        var report = Render([Member("a1", "Alex")], acts);

        Assert.Contains("| Alex | 201 | 0 % (U 0, D 1) |", report, StringComparison.Ordinal);
    }

    [Fact]
    public void OnlyTentativePositions_LeaveOutTheChart()
    {
        var report = Render([Member("a1", "Alex")], ("a1", "UF"), ("a1", "D"));

        Assert.Contains("| Alex | 2 (tentative) | 0 % (U 1, D 1) | 0 % (P 0, N 0) | +50 % (F 1, B 0) |\n", report, StringComparison.Ordinal);
        Assert.DoesNotContain("```mermaid", report, StringComparison.Ordinal);
        Assert.Contains("No chart: every position is tentative (fewer than 5 acts).\n", report, StringComparison.Ordinal);
    }
}
