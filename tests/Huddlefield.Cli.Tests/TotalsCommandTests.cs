using System.Globalization;

namespace Huddlefield.Cli.Tests;

/// <summary><c>huddlefield totals</c> (ADR 0020), on invented meetings stored through <c>analyze</c>.</summary>
public sealed class TotalsCommandTests : IDisposable
{
    private static readonly string LensesRoot = Path.Combine(AppContext.BaseDirectory, "lenses");
    private static readonly string[] Speakers = ["Ana Lopez", "Ben Osei", "Cara Lind", "Dev Rao", "Eli Stone"];

    private readonly TempFolder temp = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => temp.Dispose();

    private Task SetUpAsync(string scopes = "group,share_totals") =>
        ConsentedStore.CreateAsync(temp.DatabasePath, "Alpha", Speakers, Token, scopes);

    // Ten minutes: one line per person, every two minutes; the first is a question.
    private async Task MeetingAsync(int day, int people = 5, string version = "")
    {
        var step = 10.0 / people;
        var cues = Speakers.Take(people).Select((name, i) =>
            $"{Time(i * step)} --> {Time((i + 1) * step)}\n<v {name}>{(i == 0 ? "Shall we start?" : "I have one update for today.")}\n");
        var file = Path.Combine(temp.Path, $"meeting-{day:00}{version}.vtt");
        await File.WriteAllTextAsync(file, $"WEBVTT\n\nNOTE meeting {day}{version}\n\n{string.Join('\n', cues)}", Token);
        var request = new AnalyzeRequest(new FileInfo(file), "Alpha", [], LensesRoot, temp.DatabasePath, $"2026-10-{day:00}");
        var run = await PeopleCommandTests.RunAsync((o, e) => AnalyzeCommand.RunAsync(request, o, e, () => throw new InvalidOperationException(), Token));
        Assert.True(run.ExitCode == 0, run.Error);
    }

    private static string Time(double minutes) => TimeSpan.FromMinutes(minutes).ToString(@"hh\:mm\:ss\.fff", CultureInfo.InvariantCulture);

    private Task<PeopleCommandTests.Run> TotalsAsync(string from = "2026-10-01", string to = "2026-10-31") =>
        PeopleCommandTests.RunAsync((o, e) => TotalsCommand.RunAsync("Alpha", from, to, temp.DatabasePath, o, e, Token));

    [Fact]
    public async Task ThreeMeetings_GiveAReportThatHoldsOnlyWhatMayBeShared()
    {
        await SetUpAsync();
        foreach (var day in new[] { 6, 13, 20 })
        {
            await MeetingAsync(day);
        }

        await MeetingAsync(27, people: 4);

        var run = await TotalsAsync();

        Assert.Equal(0, run.ExitCode);
        Assert.Contains("| Meeting length | 10 min |", run.Output, StringComparison.Ordinal);
        Assert.Contains("| Turns per 10 minutes | 5.0 |", run.Output, StringComparison.Ordinal);
        Assert.Contains("| Interruptions per 10 minutes | 0.0 |", run.Output, StringComparison.Ordinal);
        Assert.Contains("| Questions per 10 minutes | 1.0 |", run.Output, StringComparison.Ordinal);
        Assert.All(Speakers, name => Assert.DoesNotContain(name, run.Output, StringComparison.Ordinal));
        Assert.DoesNotMatch(@"\bP\d", run.Output);
        Assert.DoesNotMatch("2026-10-(06|13|20|27)", run.Output);
        Assert.DoesNotContain("eft out", run.Output, StringComparison.Ordinal);

        Assert.Contains("- Meetings that count: 2026-10-06, 2026-10-13, 2026-10-20", run.Error, StringComparison.Ordinal);
        Assert.Contains("- Left out, 2026-10-27: fewer than 5 people spoke", run.Error, StringComparison.Ordinal);
        Assert.DoesNotContain("Warning:", run.Error, StringComparison.Ordinal);
        Assert.Contains("Don't share reports whose periods overlap", run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ThePeriod_IncludesBothEndsAndNothingElse()
    {
        await SetUpAsync();
        foreach (var day in new[] { 6, 13, 20 })
        {
            await MeetingAsync(day);
        }

        var whole = await TotalsAsync("2026-10-06", "2026-10-20");
        Assert.Equal(0, whole.ExitCode);
        Assert.Contains("Warning: the period starts or ends on the day of a meeting", whole.Error, StringComparison.Ordinal);

        var run = await TotalsAsync("2026-10-07", "2026-10-20");

        Assert.Equal(1, run.ExitCode);
        Assert.Empty(run.Output);
        Assert.Contains("No report: it needs at least 3 meetings that count, on different days, and this period has 2 on 2 days.", run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CopiesOfOneTranscript_DoNotMakeUpTheMinimum()
    {
        await SetUpAsync();
        await MeetingAsync(6);
        await MeetingAsync(6, version: "b");
        await MeetingAsync(6, version: "c");

        var run = await TotalsAsync();

        Assert.Equal(1, run.ExitCode);
        Assert.Empty(run.Output);
        Assert.Contains("that meeting counts twice", run.Error, StringComparison.Ordinal);
        Assert.Contains("this period has 3 on 1 day.", run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithoutShareTotals_NothingIsReportedAndTheCoachSeesWhoIsMissing()
    {
        await SetUpAsync(scopes: "group");
        await MeetingAsync(6);

        var run = await TotalsAsync();

        Assert.Equal(1, run.ExitCode);
        Assert.Empty(run.Output);
        Assert.Contains("needs group and share_totals on form v4 or later, agreed by the person: P1 (Ana Lopez)", run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AfterAWithdrawal_TheirMeetingsNoLongerCount()
    {
        await SetUpAsync();
        foreach (var day in new[] { 6, 13, 20 })
        {
            await MeetingAsync(day);
        }

        var withdrawal = await PeopleCommandTests.RunAsync((o, e) =>
            ConsentCommand.WithdrawAsync("Alpha", "Eli Stone", null, "2026-10-21", temp.DatabasePath, o, e, Token));
        Assert.True(withdrawal.ExitCode == 0, withdrawal.Error);

        var run = await TotalsAsync();

        Assert.Equal(1, run.ExitCode);
        Assert.Empty(run.Output);
        Assert.Contains("someone in it has withdrawn", run.Error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("2026-10", "2026-10-31", "Invalid --from '2026-10': use yyyy-mm-dd")]
    [InlineData("2026-10-01", "31.10.2026", "Invalid --to '31.10.2026': use yyyy-mm-dd")]
    [InlineData("2026-10-31", "2026-10-01", "--from 2026-10-31 is after --to 2026-10-01.")]
    [InlineData("2026-10-01", "2999-01-01", "--to 2999-01-01 is in the future")]
    public async Task WrongDates_AreRefused(string from, string to, string message)
    {
        var run = await TotalsAsync(from, to);

        Assert.Equal(1, run.ExitCode);
        Assert.Empty(run.Output);
        Assert.Contains(message, run.Error, StringComparison.Ordinal);
    }
}
