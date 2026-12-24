using Huddlefield.Core;

namespace Huddlefield.Cli.Tests;

/// <summary>
/// Playbook trigger matching in <c>analyze</c> (M5 Step 4): matched in code over the stored history after the session
/// is stored, reported as a note, and never a reason for the run to fail.
/// </summary>
public sealed class PlaybookStepTests : IDisposable
{
    private static readonly string LensesRoot = Path.Combine(AppContext.BaseDirectory, "lenses");
    private static readonly string Playbook = Path.Combine(AppContext.BaseDirectory, "playbook");
    private static readonly string Offsite = Path.Combine(AppContext.BaseDirectory, "samples", "offsite-compliance.vtt");

    private readonly TempFolder temp = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => temp.Dispose();

    private sealed class RecordedRunner : ILensRunner
    {
        public Task<LensResult> RunAsync(LensDefinition lens, RedactedSession session, CancellationToken cancellationToken) =>
            Task.FromResult(AnalyzeCommandTests.RecordedActionModes(lens));
    }

    // A meeting written for the day: a NOTE line makes each a different file, so a new session.
    private async Task<PeopleCommandTests.Run> AnalyzeAsync(string transcript, int day, string[] lenses, string? playbook = null, string? lensesRoot = null)
    {
        var file = Path.Combine(temp.Path, $"meeting-{day:00}.vtt");
        await File.WriteAllTextAsync(file, transcript.Replace("WEBVTT", $"WEBVTT\n\nNOTE meeting {day}", StringComparison.Ordinal), Token);
        var request = new AnalyzeRequest(new FileInfo(file), "Alpha", lenses, lensesRoot ?? LensesRoot, temp.DatabasePath, $"2026-10-{day:00}",
            PlaybookFolder: playbook ?? Playbook);
        return await PeopleCommandTests.RunAsync((o, e) => AnalyzeCommand.RunAsync(request, o, e, () => new RecordedRunner(), Token));
    }

    private Task SetUpAsync() => ConsentedStore.CreateAsync(temp.DatabasePath, "Alpha", ["Alex Rivera", "Bea Novak", "Chen Wu"], Token);

    private async Task GrantAsync(string person, string scopes)
    {
        var run = await PeopleCommandTests.RunAsync((o, e) => ConsentCommand.VerbalAsync(
            "Alpha", person, scopes, "Fine by me.", "2026-10-21", "v2", ConsentCommandTests.TemplatesRoot, temp.DatabasePath, o, e, Token));
        Assert.True(run.ExitCode == 0, run.Error);
    }

    // Chen speaks 2 of 62 seconds: a third of an even share is far below half of it.
    private const string Quiet = """
        WEBVTT

        00:00:00.000 --> 00:00:30.000
        <v Alex Rivera>Let's go through the plan for the quarter, starting with hiring.

        00:00:30.000 --> 00:01:00.000
        <v Bea Novak>Hiring is on track, two offers are out and one more is coming.

        00:01:00.000 --> 00:01:02.000
        <v Chen Wu>Okay.
        """;

    [Fact]
    public async Task CompliancePatternTwice_MatchesTheGroupEntry()
    {
        await SetUpAsync();
        var transcript = await File.ReadAllTextAsync(Offsite, Token);

        var first = await AnalyzeAsync(transcript, 1, ["action-modes"]);
        var second = await AnalyzeAsync(transcript, 8, ["action-modes"]);

        Assert.Equal(0, first.ExitCode);
        Assert.DoesNotContain("## Suggestions", first.Output, StringComparison.Ordinal);
        Assert.Equal(0, second.ExitCode);
        Assert.Contains("- untested-agreement (team): run analyze with --suggest to pick remedies (paid).", second.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReRunWithoutTheLens_DoesNotMatchTheSameStreakAgain()
    {
        await SetUpAsync();
        var transcript = await File.ReadAllTextAsync(Offsite, Token);
        await AnalyzeAsync(transcript, 1, ["action-modes"]);
        await AnalyzeAsync(transcript, 8, ["action-modes"]);

        // The same file again, without --lens: its stored action-modes run is kept, but it isn't this run's evidence.
        var again = await AnalyzeAsync(transcript, 8, []);

        Assert.Equal(0, again.ExitCode);
        Assert.DoesNotContain("## Suggestions", again.Output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("group,role_profile,suggestions_about_me", true)]
    [InlineData("group,suggestions_about_me", false)]
    [InlineData("group,role_profile", false)]
    public async Task LowShareThreeTimes_MatchesOnlyAConsentingPerson(string scopes, bool listed)
    {
        await SetUpAsync();
        await GrantAsync("Chen Wu", scopes);

        await AnalyzeAsync(Quiet, 1, []);
        await AnalyzeAsync(Quiet, 8, []);
        var third = await AnalyzeAsync(Quiet, 15, []);

        Assert.Equal(0, third.ExitCode);
        Assert.Equal(listed, third.Output.Contains("- low-speaking-share (Chen Wu): run analyze with --suggest", StringComparison.Ordinal));
        Assert.DoesNotContain("(Alex Rivera):", third.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BrokenLensFolder_IsSkippedWithANote_AndTheRestStillMatches()
    {
        await SetUpAsync();
        await GrantAsync("Chen Wu", "group,role_profile,suggestions_about_me");
        var root = Path.Combine(temp.Path, "lenses");
        foreach (var file in Directory.EnumerateFiles(LensesRoot, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(root, Path.GetRelativePath(LensesRoot, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }

        Directory.CreateDirectory(Path.Combine(root, "broken"));
        await File.WriteAllTextAsync(Path.Combine(root, "broken", "lens.json"), "{ not json", Token);

        await AnalyzeAsync(Quiet, 1, []);
        await AnalyzeAsync(Quiet, 8, []);
        var third = await AnalyzeAsync(Quiet, 15, [], lensesRoot: root);

        Assert.Equal(0, third.ExitCode);
        Assert.Contains("Note: the playbook skips lens folder broken: ", third.Error, StringComparison.Ordinal);
        Assert.DoesNotContain("no playbook matches this run", third.Error, StringComparison.Ordinal);
        Assert.Contains("- low-speaking-share (Chen Wu): run analyze with --suggest", third.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BrokenPlaybook_IsANoteAndTheRunSucceeds()
    {
        await SetUpAsync();
        var broken = Path.Combine(temp.Path, "playbook");
        Directory.CreateDirectory(broken);
        File.Copy(Path.Combine(Playbook, "entry.schema.json"), Path.Combine(broken, "entry.schema.json"));
        await File.WriteAllTextAsync(Path.Combine(broken, "broken.json"), "{ not json", Token);

        var run = await AnalyzeAsync(Quiet, 1, [], broken);

        Assert.Equal(0, run.ExitCode);
        Assert.Contains("Note: no playbook matches this run: ", run.Error, StringComparison.Ordinal);
        Assert.Contains("Stored session ", run.Error, StringComparison.Ordinal);
    }
}
