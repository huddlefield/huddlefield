using Huddlefield.Core;

namespace Huddlefield.Reports.Tests;

/// <summary>The page a coach may share (ADR 0020).</summary>
public class TotalsReportTests
{
    [Fact]
    public void Render_ShowsRoundedAveragesTheRulesAndTheIntendedUse()
    {
        var report = TotalsReport.Render(
            "Alpha", new DateOnly(2026, 10, 1), new DateOnly(2026, 12, 15), new TeamAverages(42.4, 31.26, 2.04, 0));

        Assert.StartsWith("# Team averages: Alpha\n\nPeriod: 2026-10-01 to 2026-12-15\n", report, StringComparison.Ordinal);
        Assert.Contains("| Meeting length | 42 min |", report, StringComparison.Ordinal);
        Assert.Contains("| Turns per 10 minutes | 31.3 |", report, StringComparison.Ordinal);
        Assert.Contains("| Interruptions per 10 minutes | 2.0 |", report, StringComparison.Ordinal);
        Assert.Contains("| Questions per 10 minutes | 0.0 |", report, StringComparison.Ordinal);
        Assert.Contains("at least 3 meetings", report, StringComparison.Ordinal);
        Assert.Contains("at least 5 people spoke", report, StringComparison.Ordinal);
        Assert.EndsWith(MarkdownReport.IntendedUse + "\n", report, StringComparison.Ordinal);
    }
}
