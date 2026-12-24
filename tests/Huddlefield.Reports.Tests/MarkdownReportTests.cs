using Huddlefield.Core;
using Huddlefield.Ingest;

namespace Huddlefield.Reports.Tests;

public class MarkdownReportTests
{
    [Fact]
    public async Task Sample()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "samples", "team-sync.vtt");
        var session = await VttAdapter.ReadAsync(path, TestContext.Current.CancellationToken);

        var report = MarkdownReport.Render(session, TurnTakingMetrics.Calculate(session), "demo");

        await Verify(report, extension: "md");
    }

    [Fact]
    public void AdapterWarnings_AreListed()
    {
        var session = VttAdapter.Parse("WEBVTT\n\n00:00:01.000 --> 00:00:02.000\nWho said this?", "inline.vtt");

        var report = MarkdownReport.Render(session, TurnTakingMetrics.Calculate(session), "demo");

        Assert.Contains("## Warnings", report, StringComparison.Ordinal);
        Assert.Contains("- Cue at 00:00:01.000 has no speaker tag", report, StringComparison.Ordinal);
    }

    [Fact]
    public void NoInterruptions_SaysNone()
    {
        var session = VttAdapter.Parse("WEBVTT\n\n00:00:01.000 --> 00:00:02.000\n<v A>Hi.", "inline.vtt");

        var report = MarkdownReport.Render(session, TurnTakingMetrics.Calculate(session), "demo");

        Assert.Contains("## Interruptions\n\nNone.\n", report, StringComparison.Ordinal);
    }

    [Fact]
    public void InterruptionAfterOneHour_ShowsHours()
    {
        var session = VttAdapter.Parse(
            "WEBVTT\n\n01:02:03.000 --> 01:02:09.000\n<v A>Long meeting.\n\n01:02:05.500 --> 01:02:07.000\n<v B>Sorry—",
            "inline.vtt");

        var report = MarkdownReport.Render(session, TurnTakingMetrics.Calculate(session), "demo");

        Assert.Contains("- 1:02:05.5 — B interrupted A", report, StringComparison.Ordinal);
    }
}
