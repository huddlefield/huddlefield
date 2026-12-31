using Huddlefield.Core;

namespace Huddlefield.Cli.Tests;

/// <summary>
/// <c>analyze</c> checks each person's consent before anything is redacted, measured or sent (rule 5).
/// </summary>
public sealed class AnalyzeConsentTests : IDisposable
{
    private static readonly string LensesRoot = Path.Combine(AppContext.BaseDirectory, "lenses");
    private static readonly string Offsite = Path.Combine(AppContext.BaseDirectory, "samples", "offsite-compliance.vtt");

    private readonly TempFolder temp = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => temp.Dispose();

    // Records whether anything reached a lens, i.e. a model.
    private sealed class CapturingRunner : ILensRunner
    {
        public List<RedactedSession> Sessions { get; } = [];

        public Task<LensResult> RunAsync(LensDefinition lens, RedactedSession session, CancellationToken cancellationToken)
        {
            Sessions.Add(session);
            return Task.FromResult(new LensResult(lens.Id, LensStatus.Completed, [], 0, 1, null));
        }
    }

    private Task<PeopleCommandTests.Run> AnalyzeAsync(CapturingRunner? runner = null, string file = "")
    {
        var request = new AnalyzeRequest(new FileInfo(file.Length == 0 ? Offsite : file), "Alpha", runner is null ? [] : ["action-modes"], LensesRoot, temp.DatabasePath);
        return PeopleCommandTests.RunAsync((o, e) => AnalyzeCommand.RunAsync(
            request, o, e, () => runner ?? throw new InvalidOperationException("No runner expected."), Token));
    }

    private static Task<PeopleCommandTests.Run> ConsentAsync(Func<TextWriter, TextWriter, Task<int>> command) => PeopleCommandTests.RunAsync(command);

    // Alex and Bea consent to group and role_profile; Chen is a person without any consent yet.
    private async Task SetUpAsync()
    {
        await ConsentedStore.CreateAsync(temp.DatabasePath, "Alpha", ["Alex Rivera", "Bea Novak"], Token);
        await PeopleCommandTests.RunAsync((o, e) => PeopleCommand.NewAsync("Alpha", "Chen Wu", null, temp.DatabasePath, o, e, Token));
    }

    [Fact]
    public async Task MissingConsent_StopsBeforeAnyModelCall()
    {
        await SetUpAsync();
        var runner = new CapturingRunner();

        var run = await AnalyzeAsync(runner);

        Assert.Equal(1, run.ExitCode);
        Assert.Empty(run.Output);
        Assert.Empty(runner.Sessions);
        Assert.Equal(
            string.Join(Environment.NewLine,
                "Consent is missing for 1 speaker in offsite-compliance.vtt (workspace 'Alpha'), so nothing was analysed:",
                "- P3 (Chen Wu): no consent recorded",
                $"Record consent with: huddlefield consent new | record | verbal | attest --person <P…> --team \"Alpha\" --db \"{temp.DatabasePath}\" (see huddlefield consent --help).",
                ""),
            run.Error);
    }

    [Fact]
    public async Task Withdrawal_StopsTheNextRun()
    {
        await SetUpAsync();
        await ConsentAsync((o, e) => ConsentCommand.VerbalAsync("Alpha", "P3", "group,role_profile", "Yes.", "2026-10-20", "v2", ConsentCommandTests.TemplatesRoot, temp.DatabasePath, o, e, Token));
        Assert.Equal(0, (await AnalyzeAsync()).ExitCode);

        await ConsentAsync((o, e) => ConsentCommand.WithdrawAsync("Alpha", "P3", null, "2026-10-21", temp.DatabasePath, o, e, Token));
        var run = await AnalyzeAsync();

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("- P3 (Chen Wu): withdrew on 2026-10-21", run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GroupOnlyConsent_SkipsTheLensButTurnTakingRuns()
    {
        await SetUpAsync();
        await ConsentAsync((o, e) => ConsentCommand.VerbalAsync("Alpha", "P3", "group", "Only the team numbers, please.", "2026-10-20", "v2", ConsentCommandTests.TemplatesRoot, temp.DatabasePath, o, e, Token));
        var runner = new CapturingRunner();

        var run = await AnalyzeAsync(runner);

        Assert.Equal(0, run.ExitCode);
        Assert.Empty(runner.Sessions);
        Assert.Contains("## Turn-taking", run.Output, StringComparison.Ordinal);
        Assert.Contains("Skipped: The lens needs role_profile consent from everyone; missing for Chen Wu.", run.Output, StringComparison.Ordinal);
        Assert.Contains("- Chen Wu: verbal (weaker evidence), given 2026-10-20 (group)", run.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CoachAttestedConsent_RunsAndTheFooterSaysItIsTheWeakest()
    {
        await SetUpAsync();
        await ConsentAsync((o, e) => ConsentCommand.AttestAsync("Alpha", ["P3"], "group,role_profile", "Coaching agreement with Acme, signed 2026-09-30",
            true, null, "2026-09-30", "v2", ConsentCommandTests.TemplatesRoot, temp.DatabasePath, o, e, Token));
        var runner = new CapturingRunner();

        var run = await AnalyzeAsync(runner);

        Assert.Equal(0, run.ExitCode);
        Assert.Single(runner.Sessions);
        Assert.Contains(
            "- Chen Wu: coach-attested (weakest evidence) under \"Coaching agreement with Acme, signed 2026-09-30\", given 2026-09-30 (group, role_profile)",
            run.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnknownSpeaker_StopsTheRun()
    {
        await ConsentedStore.CreateAsync(temp.DatabasePath, "Alpha", ["Alex Rivera"], Token);
        var meeting = Path.Combine(temp.Path, "meeting.vtt");
        await File.WriteAllTextAsync(meeting, string.Join("\n",
            "WEBVTT", "", "00:00:00.000 --> 00:01:00.000", "<v Alex Rivera>Let's start.", "",
            "00:01:01.000 --> 00:02:10.000", "Can everyone hear me?", ""), Token);

        var run = await AnalyzeAsync(file: meeting);

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("- P0 (Unknown speaker): speech without a speaker label belongs to no person", run.Error, StringComparison.Ordinal);
    }
}
