using System.Text;
using Huddlefield.Core;
using Huddlefield.Ingest;
using Huddlefield.Store;

namespace Huddlefield.Cli.Tests;

/// <summary>
/// <c>analyze</c> stores each session's numbers and lens results in the workspace (M3 Step 6), never transcript text.
/// </summary>
public sealed class AnalyzeStoreTests : IDisposable
{
    private static readonly string LensesRoot = Path.Combine(AppContext.BaseDirectory, "lenses");
    private static readonly string Offsite = Path.Combine(AppContext.BaseDirectory, "samples", "offsite-compliance.vtt");

    private readonly TempFolder temp = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => temp.Dispose();

    // Answers every utterance with a "move" by its speaker, so findings are stored.
    private sealed class MovesRunner : ILensRunner
    {
        public Task<LensResult> RunAsync(LensDefinition lens, RedactedSession session, CancellationToken cancellationToken) =>
            Task.FromResult(new LensResult(lens.Id, LensStatus.Completed,
                [.. session.Utterances.Select(u => new LensFinding("move", [u.Pseudonym], [u.Id], "Proposes a direction.", FindingConfidence.High))],
                0, 1, null, new LensUsage(100, 0, 0, 20)));
    }

    private Task<PeopleCommandTests.Run> AnalyzeAsync(bool withLens = false, string? date = "2026-10-22")
    {
        var request = new AnalyzeRequest(new FileInfo(Offsite), "Alpha", withLens ? ["action-modes"] : [], LensesRoot, temp.DatabasePath, date);
        return PeopleCommandTests.RunAsync((o, e) => AnalyzeCommand.RunAsync(request, o, e, () => new MovesRunner(), Token));
    }

    private async Task<StoredSession> StoredAsync()
    {
        await using var database = await StoreDatabase.OpenAsync(temp.DatabasePath, Token);
        var workspace = (await WorkspaceStore.FindAsync(database, "Alpha", Token))!;
        var sha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(await File.ReadAllBytesAsync(Offsite, Token)));
        var id = await ResultStore.FindSessionAsync(database, workspace, sha, Token);
        return (await ResultStore.ReadSessionAsync(database, workspace, id!.Value, Token))!;
    }

    private async Task<Dictionary<string, Guid>> PeopleByNameAsync()
    {
        await using var database = await StoreDatabase.OpenAsync(temp.DatabasePath, Token);
        var workspace = (await WorkspaceStore.FindAsync(database, "Alpha", Token))!;
        return (await PersonStore.ListAsync(database, workspace, Token)).ToDictionary(p => p.DisplayName, p => p.Id);
    }

    private Task SetUpAsync() => ConsentedStore.CreateAsync(temp.DatabasePath, "Alpha", ["Alex Rivera", "Bea Novak", "Chen Wu"], Token);

    [Fact]
    public async Task Analyze_StoresTheSession_AndARerunReplacesIt()
    {
        await SetUpAsync();

        var first = await AnalyzeAsync();
        var second = await AnalyzeAsync();

        Assert.Equal(0, first.ExitCode);
        Assert.Equal($"Stored session 2026-10-22 (offsite-compliance.vtt) in workspace 'Alpha'.{Environment.NewLine}", first.Error);
        Assert.Contains("replacing its earlier results", second.Error, StringComparison.Ordinal);
        var stored = await StoredAsync();
        Assert.Equal(new DateOnly(2026, 10, 22), stored.HeldOn);
        Assert.Equal("offsite-compliance.vtt", stored.Source);
        Assert.Equal(3, stored.People.Count);
    }

    [Fact]
    public async Task StoredNumbers_AreTheNumbersTheReportShows()
    {
        await SetUpAsync();
        await AnalyzeAsync();
        var session = await VttAdapter.ReadAsync(Offsite, Token);
        var people = await PeopleByNameAsync();
        var personOf = session.Participants.ToDictionary(p => p.Id, p => people[p.DisplayLabel].ToString("D"));
        var metrics = TurnTakingMetrics.Calculate(session);

        var stored = await StoredAsync();

        Assert.Equal(metrics.TotalSpeakingSeconds, stored.TotalSpeakingSeconds);
        Assert.Equal(metrics.TotalWords, stored.TotalWords);
        Assert.Equal(
            metrics.Participants.Select(p => p with { ParticipantId = personOf[p.ParticipantId] }).OrderBy(p => p.ParticipantId, StringComparer.Ordinal),
            stored.People);
    }

    [Fact]
    public async Task LensResults_AreStoredWithVersionModelAndUsage_AndAPlainRerunKeepsThem()
    {
        await SetUpAsync();
        await AnalyzeAsync(withLens: true);

        await AnalyzeAsync();

        var run = Assert.Single((await StoredAsync()).LensRuns);
        Assert.Equal(("action-modes", 3, "claude-sonnet-5-5"), (run.LensId, run.LensVersion, run.Model));
        Assert.Equal(new LensUsage(100, 0, 0, 20), run.Usage);
        Assert.Equal(11, run.Findings.Count);
        var alex = (await PeopleByNameAsync())["Alex Rivera"];
        Assert.Equal(alex, Assert.Single(run.Findings[0].People));
    }

    [Fact]
    public async Task NoTranscriptTextOrRationale_EndsUpInTheDatabase()
    {
        await SetUpAsync();
        await AnalyzeAsync(withLens: true);
        var session = await VttAdapter.ReadAsync(Offsite, Token);

        var file = Encoding.UTF8.GetString(await File.ReadAllBytesAsync(temp.DatabasePath, Token));

        // SQLite keeps everything in the one file here (no write-ahead log), so scanning it covers all stored data.
        Assert.False(File.Exists(temp.DatabasePath + "-wal"));
        Assert.All(session.Utterances, u => Assert.DoesNotContain(u.Text, file, StringComparison.Ordinal));
        Assert.DoesNotContain("Proposes a direction", file, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Withdrawal_DeletesTheStoredHistory()
    {
        await SetUpAsync();
        await AnalyzeAsync(withLens: true);

        var run = await PeopleCommandTests.RunAsync((o, e) => ConsentCommand.WithdrawAsync(
            "Alpha", "Chen Wu", "Asked by email.", "2026-10-23", temp.DatabasePath, o, e, Token));

        Assert.Equal(0, run.ExitCode);
        Assert.Contains("Deleted their stored history: their numbers from 1 session, 0 pair rows, 3 findings, 1 pattern and 0 suggestions about them.", run.Output, StringComparison.Ordinal);
        var stored = await StoredAsync();
        Assert.Equal(2, stored.People.Count);
        Assert.Equal(8, Assert.Single(stored.LensRuns).Findings.Count);
    }

    [Fact]
    public async Task RerunWithoutADate_KeepsTheMeetingDate()
    {
        await SetUpAsync();
        await AnalyzeAsync(date: "2026-10-15");

        var rerun = await AnalyzeAsync(date: null);

        Assert.Contains("Stored session 2026-10-15", rerun.Error, StringComparison.Ordinal);
        Assert.Equal(new DateOnly(2026, 10, 15), (await StoredAsync()).HeldOn);
    }

    [Fact]
    public async Task InvalidDate_FailsBeforeAnythingRuns()
    {
        await SetUpAsync();

        var run = await AnalyzeAsync(date: "22.10.2026");

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("Invalid --date '22.10.2026'", run.Error, StringComparison.Ordinal);
        Assert.Empty(run.Output);
    }
}
