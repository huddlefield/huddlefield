using Huddlefield.Core;

namespace Huddlefield.Cli.Tests;

/// <summary>
/// Trends across stored sessions (M3 Step 7): <c>trend person</c> and the report's "Across sessions" section.
/// </summary>
public sealed class TrendCommandTests : IDisposable
{
    private static readonly string LensesRoot = Path.Combine(AppContext.BaseDirectory, "lenses");
    private static readonly string Offsite = Path.Combine(AppContext.BaseDirectory, "samples", "offsite-compliance.vtt");

    private readonly TempFolder temp = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => temp.Dispose();

    // Codes every utterance as a move by its speaker: Alex and Bea get 4 coded acts per meeting, Chen 3.
    private sealed class MovesRunner : ILensRunner
    {
        public Task<LensResult> RunAsync(LensDefinition lens, RedactedSession session, CancellationToken cancellationToken) =>
            Task.FromResult(new LensResult(lens.Id, LensStatus.Completed,
                [.. session.Utterances.Select(u => new LensFinding("move", [u.Pseudonym], [u.Id], "Proposes a direction.", FindingConfidence.High))],
                0, 1, null));
    }

    // The offsite meeting held again on another day: a NOTE line makes it a different file, so a new session.
    private async Task<PeopleCommandTests.Run> AnalyzeMeetingAsync(int day)
    {
        var file = Path.Combine(temp.Path, $"offsite-{day:00}.vtt");
        await File.WriteAllTextAsync(file, (await File.ReadAllTextAsync(Offsite, Token)).Replace("WEBVTT", $"WEBVTT\n\nNOTE meeting {day}", StringComparison.Ordinal), Token);
        var request = new AnalyzeRequest(new FileInfo(file), "Alpha", ["action-modes"], LensesRoot, temp.DatabasePath, $"2026-10-{day:00}");
        return await PeopleCommandTests.RunAsync((o, e) => AnalyzeCommand.RunAsync(request, o, e, () => new MovesRunner(), Token));
    }

    private Task<PeopleCommandTests.Run> TrendAsync(string person) =>
        PeopleCommandTests.RunAsync((o, e) => TrendCommand.PersonAsync("Alpha", person, temp.DatabasePath, o, e, Token));

    private Task SetUpAsync() => ConsentedStore.CreateAsync(temp.DatabasePath, "Alpha", ["Alex Rivera", "Bea Novak", "Chen Wu"], Token);

    [Fact]
    public async Task FirstReport_HasNoAcrossSessionsSection()
    {
        await SetUpAsync();

        var run = await AnalyzeMeetingAsync(1);

        Assert.Equal(0, run.ExitCode);
        Assert.DoesNotContain("## Across sessions", run.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SecondReport_ShowsEmergingLines()
    {
        await SetUpAsync();
        await AnalyzeMeetingAsync(1);

        var run = await AnalyzeMeetingAsync(8);

        Assert.Contains("## Across sessions", run.Output, StringComparison.Ordinal);
        Assert.Contains("### Alex Rivera (2 sessions)", run.Output, StringComparison.Ordinal);
        Assert.Contains("- Emerging: Most coded acts are 'move' (action-modes v3, claude-sonnet-5-5): latest 2 coded sessions (100 % of coded acts).", run.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("- Pattern:", run.Output, StringComparison.Ordinal);
        // The section comes before the consent footer.
        Assert.True(run.Output.IndexOf("## Across sessions", StringComparison.Ordinal) < run.Output.IndexOf("Consent: checked", StringComparison.Ordinal));
    }

    [Fact]
    public async Task FourMeetings_ShowPatternsInTheReportAndInTrendPerson()
    {
        await SetUpAsync();
        foreach (var day in new[] { 1, 8, 15 })
        {
            await AnalyzeMeetingAsync(day);
        }

        var report = await AnalyzeMeetingAsync(22);
        var trend = await TrendAsync("Alex Rivera");

        Assert.Contains("- Pattern: Most coded acts are 'move' (action-modes v3, claude-sonnet-5-5): 4 coded sessions in a row (100 % of coded acts).", report.Output, StringComparison.Ordinal);
        Assert.Equal(0, trend.ExitCode);
        Assert.StartsWith("Alex Rivera (P1), workspace 'Alpha', 4 stored sessions", trend.Output, StringComparison.Ordinal);
        Assert.Contains("| 2026-10-01 | offsite-01.vtt |", trend.Output, StringComparison.Ordinal);
        Assert.Contains("| 2026-10-22 | offsite-22.vtt |", trend.Output, StringComparison.Ordinal);
        Assert.Contains("action-modes v3: move 4 |", trend.Output, StringComparison.Ordinal);
        Assert.Contains("Patterns (held in each of the latest 3 or more sessions):", trend.Output, StringComparison.Ordinal);
        Assert.Contains("- Most coded acts are 'move' (action-modes v3, claude-sonnet-5-5): 4 coded sessions in a row (100 % of coded acts).", trend.Output, StringComparison.Ordinal);
        Assert.EndsWith(Huddlefield.Reports.MarkdownReport.IntendedUse + Environment.NewLine, trend.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithoutRoleProfileConsent_ThereIsNoPersonalTrend()
    {
        await ConsentedStore.CreateAsync(temp.DatabasePath, "Alpha", ["Alex Rivera", "Bea Novak"], Token);
        await PeopleCommandTests.RunAsync((o, e) => PeopleCommand.NewAsync("Alpha", "Chen Wu", null, temp.DatabasePath, o, e, Token));
        await PeopleCommandTests.RunAsync((o, e) => ConsentCommand.VerbalAsync("Alpha", "Chen Wu", "group", "Team numbers only.", "2026-10-01", "v2", ConsentCommandTests.TemplatesRoot, temp.DatabasePath, o, e, Token));
        await AnalyzeMeetingAsync(1);

        var report = await AnalyzeMeetingAsync(8);
        var trend = await TrendAsync("Chen Wu");

        // action-modes is skipped for everyone (Chen lacks role_profile), but talk-share trends still apply to the others.
        Assert.Contains("No personal trend without role_profile consent: Chen Wu.", report.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("### Chen Wu", report.Output, StringComparison.Ordinal);
        Assert.Equal(1, trend.ExitCode);
        Assert.Contains("P3 (Chen Wu) has no role_profile consent, so Huddlefield shows no personal trend for them.", trend.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StoreThatCannotBeWritten_StillPrintsTheReportWithoutTrends_AndFails()
    {
        await SetUpAsync();
        await AnalyzeMeetingAsync(1);
        File.SetAttributes(temp.DatabasePath, FileAttributes.ReadOnly);
        try
        {
            var run = await AnalyzeMeetingAsync(8);

            Assert.Equal(1, run.ExitCode);
            Assert.StartsWith("# Conversation report: Alpha", run.Output, StringComparison.Ordinal);
            Assert.DoesNotContain("## Across sessions", run.Output, StringComparison.Ordinal);
            Assert.Contains("Consent: checked per person before analysis.", run.Output, StringComparison.Ordinal);
            Assert.Contains("The report is complete, but storing it failed", run.Error, StringComparison.Ordinal);
        }
        finally
        {
            File.SetAttributes(temp.DatabasePath, FileAttributes.Normal);
        }
    }

    [Fact]
    public async Task PersonWithoutStoredSessions_SaysSo()
    {
        await SetUpAsync();

        var trend = await TrendAsync("P2");

        Assert.Equal(0, trend.ExitCode);
        Assert.Equal($"No stored sessions for P2 (Bea Novak) in workspace 'Alpha' yet.{Environment.NewLine}", trend.Output);
    }
}
