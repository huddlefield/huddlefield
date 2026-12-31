using Huddlefield.Core;

namespace Huddlefield.Cli.Tests;

/// <summary>
/// <c>analyze</c> with a workspace: speakers link to stored people before the pipeline runs (rule 6, ADR 0007).
/// </summary>
public sealed class AnalyzeIdentityTests : IDisposable
{
    private static readonly string Output = AppContext.BaseDirectory;
    private static readonly string LensesRoot = Path.Combine(Output, "lenses");
    private static readonly string Sample = Path.Combine(Output, "samples", "team-sync.vtt");
    private static readonly string Offsite = Path.Combine(Output, "samples", "offsite-compliance.vtt");

    private readonly TempFolder temp = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => temp.Dispose();

    // Records what reached the lens: the redacted session is all a model would see.
    private sealed class CapturingRunner : ILensRunner
    {
        public List<RedactedSession> Sessions { get; } = [];

        public Task<LensResult> RunAsync(LensDefinition lens, RedactedSession session, CancellationToken cancellationToken)
        {
            Sessions.Add(session);
            return Task.FromResult(new LensResult(lens.Id, LensStatus.Completed, [], 0, 1, null));
        }
    }

    private async Task<PeopleCommandTests.Run> AnalyzeAsync(string file, string team = "Alpha", ILensRunner? runner = null)
    {
        var lenses = runner is null ? Array.Empty<string>() : ["action-modes"];
        var request = new AnalyzeRequest(new FileInfo(file), team, lenses, LensesRoot, temp.DatabasePath);
        return await PeopleCommandTests.RunAsync((o, e) => AnalyzeCommand.RunAsync(
            request, o, e, () => runner ?? throw new InvalidOperationException("No runner expected."), Token));
    }

    private async Task SetUpAsync(params (string Label, string? Name)[] people)
    {
        await PeopleCommandTests.RunAsync((o, e) => WorkspaceCommand.InitAsync("Alpha", temp.DatabasePath, o, e, Token));
        foreach (var (label, name) in people)
        {
            // Everyone consents, so these tests reach the pipeline; AnalyzeConsentTests covers missing consent.
            await ConsentedStore.AddAsync(temp.DatabasePath, "Alpha", label, Token, name);
        }
    }

    private Task<PeopleCommandTests.Run> LinkAsync(string label, string person) =>
        PeopleCommandTests.RunAsync((o, e) => PeopleCommand.LinkAsync("Alpha", label, person, temp.DatabasePath, o, e, Token));

    [Fact]
    public async Task SecondSession_ReusesTheSamePeopleAndPseudonyms()
    {
        // Created in a different order from speaking order (Alex speaks first), so speaking-order numbering would differ.
        await SetUpAsync(("Chen Wu", null), ("Bea Novak", null), ("Alex Rivera", null));
        var runner = new CapturingRunner();

        var first = await AnalyzeAsync(Offsite, runner: runner);
        var second = await AnalyzeAsync(Offsite, runner: runner);

        Assert.Equal(0, first.ExitCode);
        Assert.Equal(0, second.ExitCode);
        Assert.Equal(2, runner.Sessions.Count);
        foreach (var session in runner.Sessions)
        {
            Assert.Equal(["P1", "P2", "P3"], session.Participants.Select(p => p.Pseudonym));
            Assert.Equal("P3", session.Utterances[0].Pseudonym);
        }

        var list = await PeopleCommandTests.RunAsync((o, e) => PeopleCommand.ListAsync("Alpha", temp.DatabasePath, o, e, Token));
        Assert.Contains("3 people", list.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DifferentSession_KeepsEachPersonsPseudonym()
    {
        await SetUpAsync(("Chen Wu", null), ("Bea Novak", null), ("Alex Rivera", null));
        // Chen is absent and Bea speaks first. Over two minutes, so the lens runs.
        var followUp = Path.Combine(temp.Path, "follow-up.vtt");
        await File.WriteAllTextAsync(followUp, string.Join("\n",
            "WEBVTT",
            "",
            "00:00:00.000 --> 00:00:40.000",
            "<v Bea Novak>I booked the lake hotel for the offsite.",
            "",
            "00:00:41.000 --> 00:02:10.000",
            "<v Alex Rivera>Good, let's confirm the agenda next week.",
            ""), Token);
        var runner = new CapturingRunner();

        var run = await AnalyzeAsync(followUp, runner: runner);

        Assert.Equal(0, run.ExitCode);
        var session = Assert.Single(runner.Sessions);
        Assert.Equal(["P2", "P3"], session.Participants.Select(p => p.Pseudonym));
        Assert.Equal(["P2", "P3"], session.Utterances.Select(u => u.Pseudonym));
    }

    [Fact]
    public async Task LinkedNamesThatAreNotTheLabel_NeverReachTheModel()
    {
        // Rule 2: the label is "Speaker 2", but the coach recorded the real name with --name and another alias.
        await SetUpAsync(("Speaker 2", "Dana Lee"), ("Alex Rivera", null));
        await LinkAsync("D. Lee", "P1");
        var meeting = Path.Combine(temp.Path, "meeting.vtt");
        await File.WriteAllTextAsync(meeting, string.Join("\n",
            "WEBVTT",
            "",
            "00:00:00.000 --> 00:01:00.000",
            "<v Alex Rivera>Dana, can you take the notes? Lee is the best at it.",
            "",
            "00:01:01.000 --> 00:02:10.000",
            "<v Speaker 2>Sure, Alex.",
            ""), Token);
        var runner = new CapturingRunner();

        var run = await AnalyzeAsync(meeting, runner: runner);

        Assert.Equal(0, run.ExitCode);
        var json = System.Text.Json.JsonSerializer.Serialize(Assert.Single(runner.Sessions));
        Assert.DoesNotContain("Dana", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Lee", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Alex", json, StringComparison.Ordinal);
        Assert.Equal("P1, can you take the notes? P1 is the best at it.", runner.Sessions[0].Utterances[0].Text);
    }

    [Fact]
    public async Task WorkspacePeopleWhoDidNotSpeak_NeverReachTheModelByName()
    {
        // Rule 2, M4 Step 0: Priya is in the workspace (with an alias) but not in this meeting; she is talked about.
        await SetUpAsync(("Alex Rivera", null), ("Priya Nair", null), ("Bea Novak", null), ("Chen Wu", null));
        await LinkAsync("P. Nair", "Priya Nair");
        var runner = new CapturingRunner();

        var meeting = Path.Combine(temp.Path, "meeting.vtt");
        await File.WriteAllTextAsync(meeting, string.Join("\n",
            "WEBVTT", "",
            "00:00:00.000 --> 00:01:00.000", "<v Alex Rivera>Priya Nair sent the budget; ask P. Nair or NAIR's team.", "",
            "00:01:01.000 --> 00:02:10.000", "<v Bea Novak>Agreed, Priya knows it best.", ""), Token);

        var run = await AnalyzeAsync(meeting, runner: runner);

        Assert.Equal(0, run.ExitCode);
        var session = Assert.Single(runner.Sessions);
        var json = System.Text.Json.JsonSerializer.Serialize(session);
        Assert.DoesNotContain("Priya", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Nair", json, StringComparison.OrdinalIgnoreCase);
        // Priya keeps her own workspace pseudonym (P2) in the text, but is no participant.
        Assert.Equal("P2 sent the budget; ask P2 or P2's team.", session.Utterances[0].Text);
        Assert.Equal(["P1", "P3"], session.Participants.Select(p => p.Pseudonym));
    }

    [Fact]
    public async Task AllLinked_RunsAndStoresTheSession()
    {
        await SetUpAsync(("Dana Lee", null), ("Sam Ortiz", null), ("Priya Nair", null));

        var run = await AnalyzeAsync(Sample, team: "alpha");

        Assert.Equal(0, run.ExitCode);
        Assert.StartsWith("Stored session ", run.Error, StringComparison.Ordinal);
        Assert.StartsWith("# ", run.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnknownLabel_StopsWithTheListAndTheCommands()
    {
        await SetUpAsync(("Alex Rivera", null), ("Rivera, Bea", "Novak, Bea"));

        var run = await AnalyzeAsync(Offsite);

        Assert.Equal(1, run.ExitCode);
        Assert.Empty(run.Output);
        Assert.Equal(
            string.Join(Environment.NewLine,
                "2 speaker labels in offsite-compliance.vtt are not linked to a person in workspace 'Alpha':",
                "- \"Bea Novak\": maybe P2 (Novak, Bea)",
                $"    huddlefield people link \"Bea Novak\" --to P2 --team \"Alpha\" --db \"{temp.DatabasePath}\"",
                $"    or, if this is someone new: huddlefield people new \"Bea Novak\" --team \"Alpha\" --db \"{temp.DatabasePath}\" --name \"<real name>\"",
                "- \"Chen Wu\": no match",
                $"    huddlefield people new \"Chen Wu\" --team \"Alpha\" --db \"{temp.DatabasePath}\" --name \"<real name>\"",
                "Then run analyze again.",
                ""),
            run.Error);
    }

    [Fact]
    public async Task UnknownLabel_StopsBeforeAnyModelCall()
    {
        await SetUpAsync(("Alex Rivera", null));
        var runner = new CapturingRunner();

        var run = await AnalyzeAsync(Offsite, runner: runner);

        Assert.Equal(1, run.ExitCode);
        Assert.Empty(runner.Sessions);
    }

    [Fact]
    public async Task TwoLabelsForOnePerson_StopsTheRun()
    {
        await SetUpAsync(("Alex Rivera", null), ("Chen Wu", null));
        await LinkAsync("Bea Novak", "P1");

        var run = await AnalyzeAsync(Offsite);

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("\"Alex Rivera\" and \"Bea Novak\" are both linked to P1 (Alex Rivera)", run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NoWorkspace_StopsAndSaysHowToSetTheTeamUp()
    {
        await SetUpAsync();

        var run = await AnalyzeAsync(Sample, team: "Beta");

        Assert.Equal(1, run.ExitCode);
        Assert.Empty(run.Output);
        Assert.StartsWith("No workspace 'Beta'", run.Error, StringComparison.Ordinal);
        Assert.Contains("checks each person's consent before any analysis", run.Error, StringComparison.Ordinal);
        var store = $"--db \"{temp.DatabasePath}\"";
        Assert.Contains($"huddlefield workspace init \"Beta\" {store}", run.Error, StringComparison.Ordinal);
        Assert.Contains($"huddlefield people new \"<speaker label>\" --team \"Beta\" {store}", run.Error, StringComparison.Ordinal);
        Assert.Contains($"huddlefield consent new --person <P1> --team \"Beta\" {store}", run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NoStore_StopsAndCreatesNoFile()
    {
        var run = await AnalyzeAsync(Sample);

        Assert.Equal(1, run.ExitCode);
        Assert.StartsWith("No workspace 'Alpha'", run.Error, StringComparison.Ordinal);
        Assert.False(File.Exists(temp.DatabasePath));
    }
}
