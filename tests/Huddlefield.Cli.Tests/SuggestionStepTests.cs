using System.Text.Json;
using Huddlefield.Core;
using Huddlefield.Store;

namespace Huddlefield.Cli.Tests;

/// <summary>
/// Remedy selection in <c>analyze --suggest</c> (M5 Step 5): only when asked, at most two calls per run, only
/// pseudonyms and redacted lines in the request (rule 2), the answer checked in code and stored as ids only, no second
/// suggestion while one is open, and never a reason for the run to fail.
/// </summary>
public sealed class SuggestionStepTests : IDisposable
{
    private static readonly string LensesRoot = Path.Combine(AppContext.BaseDirectory, "lenses");
    private static readonly string Playbook = Path.Combine(AppContext.BaseDirectory, "playbook");
    private static readonly string[] Names = ["Alex Rivera", "Bea Novak", "Chen Wu"];

    private readonly TempFolder temp = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => temp.Dispose();

    // Answers with the given remedy for the subject, citing the first line it was sent; records every input.
    private sealed class FakeSelection(string remedy = "open-with-go-around") : ISelectionRunner
    {
        public List<SelectionInput> Inputs { get; } = [];

        public Task<SelectionResult> RunAsync(SelectionDefinition selection, SelectionInput input, CancellationToken cancellationToken)
        {
            Inputs.Add(input);
            return Task.FromResult(new SelectionResult(
                LensStatus.Completed, [remedy], $"{input.Subject} spoke once, briefly.", [input.Evidence[0].Id], 1, null, null,
                selection.Model, selection.Model, selection.Version));
        }
    }

    private sealed class NoLens : ILensRunner
    {
        public Task<LensResult> RunAsync(LensDefinition lens, RedactedSession session, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("No lens runs in these tests.");
    }

    // Chen speaks 2 of 62 seconds: low-speaking-share matches on the third meeting.
    private const string Quiet = """
        WEBVTT

        00:00:00.000 --> 00:00:30.000
        <v Alex Rivera>Let's go through the plan for the quarter, starting with hiring.

        00:00:30.000 --> 00:01:00.000
        <v Bea Novak>Hiring is on track, two offers are out and one more is coming.

        00:01:00.000 --> 00:01:02.000
        <v Chen Wu>Okay.
        """;

    private async Task SetUpAsync()
    {
        await ConsentedStore.CreateAsync(temp.DatabasePath, "Alpha", Names, Token);
        var run = await PeopleCommandTests.RunAsync((o, e) => ConsentCommand.VerbalAsync(
            "Alpha", "Chen Wu", "group,role_profile,suggestions_about_me", "Fine by me.", "2026-10-21", "v2", ConsentCommandTests.TemplatesRoot, temp.DatabasePath, o, e, Token));
        Assert.True(run.ExitCode == 0, run.Error);
    }

    private async Task<PeopleCommandTests.Run> AnalyzeAsync(
        int day, bool suggest, Func<ISelectionRunner> selection, string? playbook = null, string transcript = Quiet)
    {
        var file = Path.Combine(temp.Path, $"meeting-{day:00}.vtt");
        await File.WriteAllTextAsync(file, transcript.Replace("WEBVTT", $"WEBVTT\n\nNOTE meeting {day}", StringComparison.Ordinal), Token);
        var request = new AnalyzeRequest(new FileInfo(file), "Alpha", [], LensesRoot, temp.DatabasePath, $"2026-10-{day:00}",
            PlaybookFolder: playbook ?? Playbook, Suggest: suggest);
        return await PeopleCommandTests.RunAsync((o, e) => AnalyzeCommand.RunAsync(request, o, e, () => new NoLens(), null, selection, Token));
    }

    // Two quiet meetings stored without --suggest, so the third one matches.
    private async Task<PeopleCommandTests.Run> ThirdAsync(bool suggest, Func<ISelectionRunner> selection, string? playbook = null)
    {
        await SetUpAsync();
        Func<ISelectionRunner> never = () => throw new InvalidOperationException("Not this run.");
        await AnalyzeAsync(1, false, never, playbook);
        await AnalyzeAsync(8, false, never, playbook);
        return await AnalyzeAsync(15, suggest, selection, playbook);
    }

    // Every stored suggestion's columns as text, and who it names, by entry.
    private async Task<List<(string Entry, string Remedies, string Status, string[] Columns, string[] People)>> StoredAsync()
    {
        await using var database = await StoreDatabase.OpenAsync(temp.DatabasePath, Token);
        var people = (await PersonStore.ListAsync(database, (await WorkspaceStore.FindAsync(database, "Alpha", Token))!, Token))
            .ToDictionary(p => p.Id.ToString("D"), p => p.DisplayName);
        var rows = new List<(string, string, string, string[], string[])>();
        using var command = database.Connection.CreateCommand();
        command.CommandText = "SELECT id, session_id, workspace_id, person_id, entry_id, entry_version, remedies, evidence, selection_version, model, "
            + "answered_model, status, created_at, pattern_lenses FROM suggestion ORDER BY entry_id";
        using var reader = await command.ExecuteReaderAsync(Token);
        while (await reader.ReadAsync(Token))
        {
            var columns = Enumerable.Range(0, reader.FieldCount).Select(i => reader.IsDBNull(i) ? "" : Convert.ToString(reader.GetValue(i), System.Globalization.CultureInfo.InvariantCulture)!).ToArray();
            using var named = database.Connection.CreateCommand();
            named.CommandText = "SELECT person_id FROM suggestion_participant WHERE suggestion_id = $id ORDER BY person_id";
            named.Parameters.AddWithValue("$id", columns[0]);
            var names = new List<string>();
            using (var participants = await named.ExecuteReaderAsync(Token))
            {
                while (await participants.ReadAsync(Token))
                {
                    names.Add(people[participants.GetString(0)]);
                }
            }

            rows.Add((columns[4], columns[6], columns[11], columns, [.. names.Order(StringComparer.Ordinal)]));
        }

        return rows;
    }

    [Fact]
    public async Task WithoutSuggest_NoCallIsMade()
    {
        var created = 0;

        var run = await ThirdAsync(false, () => { created++; return new FakeSelection(); });

        Assert.Equal(0, run.ExitCode);
        Assert.Equal(0, created);
        Assert.Contains("### Matched, not suggested\n\n- low-speaking-share (Chen Wu): run analyze with --suggest to pick remedies (paid).\n",
            run.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("### New this run", run.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithSuggest_ReportsTheCheckedSuggestion_AndSendsNoName()
    {
        var fake = new FakeSelection();

        var run = await ThirdAsync(true, () => fake);

        Assert.Equal(0, run.ExitCode);
        var input = Assert.Single(fake.Inputs);
        Assert.Equal("low-speaking-share", input.Entry.Id);
        Assert.Equal(3, input.MatchedSessions);
        Assert.All(input.Evidence, l => Assert.Equal(input.Subject, l.Speaker));
        Assert.Contains(input.Evidence, l => l.Speaker == input.Subject && l.Text == "Okay.");
        var sent = JsonSerializer.Serialize(input);
        Assert.All(Names.SelectMany(n => n.Split(' ')), name => Assert.DoesNotContain(name, sent, StringComparison.OrdinalIgnoreCase));
        // The coach-only section, above the consent footer; the explanation is not on stderr.
        var section = run.Output[run.Output.IndexOf("## Suggestions", StringComparison.Ordinal)..run.Output.IndexOf("Consent: checked", StringComparison.Ordinal)];
        Assert.StartsWith("## Suggestions\n\nFor the coach only: not shared with participants.", section, StringComparison.Ordinal);
        Assert.Contains("""
            ### New this run

            **Low speaking share: Chen Wu** (low-speaking-share v1)

            - Try (facilitator): Open each topic with a go-around so everyone speaks once before open discussion. (open-with-go-around)
            - Why: Chen Wu spoke once, briefly. (at
            """.ReplaceLineEndings("\n"), section, StringComparison.Ordinal);
        Assert.Contains("- Check next session: Chen Wu's speaking share against an even share at least 0.75.\n", section, StringComparison.Ordinal);
        Assert.DoesNotContain("--:--", section, StringComparison.Ordinal);
        Assert.DoesNotContain(input.Evidence[0].Id, section, StringComparison.Ordinal);
        Assert.DoesNotContain("spoke once", run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CompletedSuggestion_IsStoredAsIdsOnly()
    {
        var fake = new FakeSelection();

        await ThirdAsync(true, () => fake);

        var stored = Assert.Single(await StoredAsync());
        Assert.Equal(("low-speaking-share", "open-with-go-around", "open"), (stored.Entry, stored.Remedies, stored.Status));
        Assert.Equal(["Chen Wu"], stored.People);
        Assert.Equal(fake.Inputs[0].Evidence[0].Id, stored.Columns[7]);
        // Neither a name nor the explanation is in any column. Id columns are random hex, so a short name such as "Bea"
        // would match one by chance; they can't hold a name.
        Assert.All(stored.Columns.Where(column => !Guid.TryParse(column, out _)), column =>
        {
            Assert.All(Names.SelectMany(n => n.Split(' ')), name => Assert.DoesNotContain(name, column, StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain("spoke", column, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnEarlierMeetingAnalysedLate_DoesNotMatch(bool suggest)
    {
        await ThirdAsync(true, () => new FakeSelection());
        var created = 0;

        // An earlier meeting analysed late: the 15th was held after it, so a suggestion made now would be judged by a
        // meeting that took place before the remedy could be tried (M5 close).
        var run = await AnalyzeAsync(10, suggest, () => { created++; return new FakeSelection(); });

        Assert.Equal(0, run.ExitCode);
        Assert.Equal(0, created);
        Assert.DoesNotContain("- low-speaking-share (Chen Wu)", run.Output, StringComparison.Ordinal);
        // The suggestion was made after this meeting, so it is not "last time's".
        Assert.DoesNotContain("### Last time's checks", run.Output, StringComparison.Ordinal);
        Assert.Single(await StoredAsync());
    }

    [Fact]
    public async Task ConsentChangedDuringTheCall_TheSuggestionIsNeitherShownNorStored()
    {
        // Chen drops suggestions_about_me while the call is in flight: the store refuses it, and the report mustn't show it.
        var fake = new ConsentChangingSelection(temp.DatabasePath);

        var run = await ThirdAsync(true, () => fake);

        Assert.Equal(0, run.ExitCode);
        Assert.DoesNotContain("- Why: ", run.Output, StringComparison.Ordinal);
        Assert.Contains("- low-speaking-share (Chen Wu): the consent it relies on changed during this run.", run.Output, StringComparison.Ordinal);
        Assert.Contains("was not shown or stored", run.Error, StringComparison.Ordinal);
        Assert.Empty(await StoredAsync());
    }

    private sealed class ConsentChangingSelection(string database) : ISelectionRunner
    {
        public async Task<SelectionResult> RunAsync(SelectionDefinition selection, SelectionInput input, CancellationToken cancellationToken)
        {
            var changed = await PeopleCommandTests.RunAsync((o, e) => ConsentCommand.VerbalAsync(
                "Alpha", "Chen Wu", "group,role_profile", "Not about me, please.", "2026-10-21", "v2", ConsentCommandTests.TemplatesRoot, database, o, e, cancellationToken));
            Assert.True(changed.ExitCode == 0, changed.Error);
            return await new FakeSelection().RunAsync(selection, input, cancellationToken);
        }
    }

    [Fact]
    public async Task SuggestAgain_ForTheSameFile_ReplacesItsSuggestion()
    {
        await ThirdAsync(true, () => new FakeSelection());

        var run = await AnalyzeAsync(15, true, () => new FakeSelection("write-first"));

        Assert.Contains("(write-first)\n- Why: ", run.Output, StringComparison.Ordinal);
        // The replaced suggestion is this meeting's own, not last time's.
        Assert.DoesNotContain("### Last time's checks", run.Output, StringComparison.Ordinal);
        Assert.Equal("write-first", Assert.Single(await StoredAsync()).Remedies);
    }

    [Fact]
    public async Task SuggestAgain_WithADroppedAnswer_KeepsTheEarlierSuggestion()
    {
        await ThirdAsync(true, () => new FakeSelection());

        await AnalyzeAsync(15, true, () => new FakeSelection("pray"));

        Assert.Equal("open-with-go-around", Assert.Single(await StoredAsync()).Remedies);
    }

    [Fact]
    public async Task UnsupportedAnswer_IsDroppedAsANote()
    {
        var run = await ThirdAsync(true, () => new FakeSelection("pray"));

        Assert.Equal(0, run.ExitCode);
        Assert.Contains("Note: no suggestion for low-speaking-share (Chen Wu) (inconclusive): The answer was dropped: remedy 'pray' is not in the entry.",
            run.Error, StringComparison.Ordinal);
        Assert.Contains("- low-speaking-share (Chen Wu): no suggestion this run (see the note on stderr).", run.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("### New this run", run.Output, StringComparison.Ordinal);
        Assert.Empty(await StoredAsync());
    }

    [Fact]
    public async Task NoApiKey_IsANote()
    {
        var run = await ThirdAsync(true, () => throw new InvalidOperationException("Set HUDDLEFIELD_ANTHROPIC_API_KEY."));

        Assert.Equal(0, run.ExitCode);
        Assert.Contains("Note: no suggestions this run: Set HUDDLEFIELD_ANTHROPIC_API_KEY.", run.Error, StringComparison.Ordinal);
        Assert.Empty(await StoredAsync());
    }

    private sealed class RecordedActionModes : ILensRunner
    {
        public Task<LensResult> RunAsync(LensDefinition lens, RedactedSession session, CancellationToken cancellationToken) =>
            Task.FromResult(AnalyzeCommandTests.RecordedActionModes(lens));
    }

    [Fact]
    public async Task GroupEntry_SendsThePatternLinesOfThisRun()
    {
        await ConsentedStore.CreateAsync(temp.DatabasePath, "Alpha", Names, Token);
        var offsite = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "samples", "offsite-compliance.vtt"), Token);
        var fake = new FakeSelection("ask-what-would-fail");
        async Task<PeopleCommandTests.Run> ActionModes(int day, bool suggest)
        {
            var file = Path.Combine(temp.Path, $"offsite-{day:00}.vtt");
            await File.WriteAllTextAsync(file, offsite.Replace("WEBVTT", $"WEBVTT\n\nNOTE meeting {day}", StringComparison.Ordinal), Token);
            var request = new AnalyzeRequest(new FileInfo(file), "Alpha", ["action-modes"], LensesRoot, temp.DatabasePath, $"2026-10-{day:00}",
                PlaybookFolder: Playbook, Suggest: suggest);
            return await PeopleCommandTests.RunAsync((o, e) => AnalyzeCommand.RunAsync(request, o, e, () => new RecordedActionModes(), null, () => fake, Token));
        }

        await ActionModes(1, false);
        var run = await ActionModes(8, true);

        Assert.Equal(0, run.ExitCode);
        var input = Assert.Single(fake.Inputs);
        Assert.Equal(("untested-agreement", null), (input.Entry.Id, input.Subject));
        Assert.NotEmpty(input.Evidence);
        Assert.Contains("**Untested agreement: team** (untested-agreement v", run.Output, StringComparison.Ordinal);
        Assert.Contains("(ask-what-would-fail)\n", run.Output, StringComparison.Ordinal);
        // A group suggestion has no target; it names the speakers of the lines it cites.
        var stored = Assert.Single(await StoredAsync());
        // It also keeps the lens its pattern condition was counted from, for the later check (C11).
        Assert.Equal(("untested-agreement", "", "action-modes"), (stored.Entry, stored.Columns[3], stored.Columns[13]));
        Assert.NotEmpty(stored.People);
    }

    [Fact]
    public async Task ThreeMatches_OnlyTheFirstTwoAreSuggested()
    {
        // The same entry three times under other ids: ids sort, so low-a and low-b come first.
        var playbook = EmptyPlaybook();
        var entry = await File.ReadAllTextAsync(Path.Combine(Playbook, "low-speaking-share.json"), Token);
        foreach (var id in new[] { "low-a", "low-b", "low-c" })
        {
            await File.WriteAllTextAsync(Path.Combine(playbook, id + ".json"),
                entry.Replace("\"id\": \"low-speaking-share\"", $"\"id\": \"{id}\"", StringComparison.Ordinal), Token);
        }

        var fake = new FakeSelection();

        var run = await ThirdAsync(true, () => fake, playbook);

        Assert.Equal(0, run.ExitCode);
        Assert.Equal(["low-a", "low-b"], fake.Inputs.Select(i => i.Entry.Id));
        Assert.Contains("- low-c (Chen Wu): not suggested this run (at most 2 per run).", run.Output, StringComparison.Ordinal);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Count(run.Output, @"^- Why: ", System.Text.RegularExpressions.RegexOptions.Multiline));
    }

    // A playbook folder with the shipped schema and selection call but no entries.
    private string EmptyPlaybook()
    {
        var playbook = Path.Combine(temp.Path, "playbook");
        Directory.CreateDirectory(Path.Combine(playbook, "selection"));
        File.Copy(Path.Combine(Playbook, "entry.schema.json"), Path.Combine(playbook, "entry.schema.json"));
        foreach (var file in Directory.EnumerateFiles(Path.Combine(Playbook, "selection")))
        {
            File.Copy(file, Path.Combine(playbook, "selection", Path.GetFileName(file)));
        }

        return playbook;
    }

    // Chen speaks 30 of 62 seconds: almost half, far past three quarters of an even share.
    private const string Talkative = """
        WEBVTT

        00:00:00.000 --> 00:00:30.000
        <v Alex Rivera>Let's go through the plan for the quarter, starting with hiring.

        00:00:30.000 --> 00:00:32.000
        <v Bea Novak>On track.

        00:00:32.000 --> 00:01:02.000
        <v Chen Wu>Two offers are out, and I'd like us to agree today on the third role before the budget review.
        """;

    [Fact]
    public async Task NextMeeting_ChecksTheSuggestion_AndARerunShowsTheSameCheck()
    {
        await ThirdAsync(true, () => new FakeSelection());

        var next = await AnalyzeAsync(22, false, () => throw new InvalidOperationException("Not this run."), transcript: Talkative);
        var again = await AnalyzeAsync(22, false, () => throw new InvalidOperationException("Not this run."), transcript: Talkative);

        Assert.Equal(0, next.ExitCode);
        const string Line = "- low-speaking-share (Chen Wu), suggested 2026-10-15: improved on 2026-10-22 (0.1 → 1.45, target 0.75).";
        Assert.Contains(Line, next.Output, StringComparison.Ordinal);
        Assert.Equal("improved", Assert.Single(await StoredAsync()).Status);
        Assert.Equal(0, again.ExitCode);
        Assert.Contains(Line, again.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACheckedSuggestion_NoLongerBlocksANewOne()
    {
        await ThirdAsync(true, () => new FakeSelection());
        var fake = new FakeSelection("write-first");

        // Still quiet: the check is unchanged, the streak still holds, and the entry can be suggested again.
        var next = await AnalyzeAsync(22, true, () => fake);

        Assert.Equal(0, next.ExitCode);
        Assert.Contains("- low-speaking-share (Chen Wu), suggested 2026-10-15: unchanged on 2026-10-22 (0.1 → 0.1, target 0.75).",
            next.Output, StringComparison.Ordinal);
        Assert.Single(fake.Inputs);
        Assert.Equal([("open-with-go-around", "unchanged"), ("write-first", "open")],
            (await StoredAsync()).Select(s => (s.Remedies, s.Status)).Order());
    }

    [Fact]
    public async Task WithoutTheTargetsRoleProfile_TheCheckIsLeftAsItIs()
    {
        await ThirdAsync(true, () => new FakeSelection());
        var consent = await PeopleCommandTests.RunAsync((o, e) => ConsentCommand.VerbalAsync(
            "Alpha", "Chen Wu", "group,suggestions_about_me", "Not my trend.", "2026-10-21", "v2", ConsentCommandTests.TemplatesRoot, temp.DatabasePath, o, e, Token));
        Assert.True(consent.ExitCode == 0, consent.Error);

        var next = await AnalyzeAsync(22, false, () => throw new InvalidOperationException("Not this run."), transcript: Talkative);

        Assert.Equal(0, next.ExitCode);
        // Rule 5: the coach sees that one is hidden, not whose or which.
        Assert.Contains("- 1 earlier suggestion is not shown: consent doesn't cover suggestions_about_me and role_profile for the person, or they are no longer in the workspace.",
            next.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("low-speaking-share", next.Output, StringComparison.Ordinal);
        Assert.Equal("open", Assert.Single(await StoredAsync()).Status);

        // The trend is still not read, but a changed entry closes the suggestion: that needs no data about them.
        var playbook = EmptyPlaybook();
        var entry = await File.ReadAllTextAsync(Path.Combine(Playbook, "low-speaking-share.json"), Token);
        await File.WriteAllTextAsync(Path.Combine(playbook, "low-speaking-share.json"),
            entry.Replace("\"version\": 1,", "\"version\": 2,", StringComparison.Ordinal), Token);
        var changed = await AnalyzeAsync(22, false, () => throw new InvalidOperationException("Not this run."), playbook, Talkative);

        Assert.Contains("- 1 earlier suggestion is not shown", changed.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("closed", changed.Output, StringComparison.Ordinal);
        Assert.Equal("closed", Assert.Single(await StoredAsync()).Status);
    }

    // Codes the last speaker's line as a move: in Quiet that is Chen, so Chen's acts are all moves.
    // Quiet over 186 s, past the lens's 120 s minimum: Chen still speaks last and least.
    private const string LongQuiet = """
        WEBVTT

        00:00:00.000 --> 00:01:30.000
        <v Alex Rivera>Let's go through the plan for the quarter, starting with hiring.

        00:01:30.000 --> 00:03:00.000
        <v Bea Novak>Hiring is on track, two offers are out and one more is coming.

        00:03:00.000 --> 00:03:06.000
        <v Chen Wu>Let's book the interviews.
        """;

    private sealed class LastSpeakerMoves : ILensRunner
    {
        public Task<LensResult> RunAsync(LensDefinition lens, RedactedSession session, CancellationToken cancellationToken)
        {
            var line = session.Utterances[^1];
            return Task.FromResult(new LensResult(lens.Id, LensStatus.Completed,
                [new LensFinding("move", [line.Pseudonym], [line.Id], "Proposes a next step.", FindingConfidence.High)], 0, 1, null));
        }
    }

    [Fact]
    public async Task AnOlderMeetingAnalysedLate_IsNotSuggested_WhenALaterOneWouldCheckIt()
    {
        // A trigger with a lens code: the later meeting (15), analysed without the lens, can't be evaluated for the
        // trigger, so the streak skips it; but it would check the suggestion by its metric at once. No paid call.
        var playbook = EmptyPlaybook();
        var entry = await File.ReadAllTextAsync(Path.Combine(Playbook, "low-speaking-share.json"), Token);
        await File.WriteAllTextAsync(Path.Combine(playbook, "quiet-mover.json"), entry
            .Replace("\"id\": \"low-speaking-share\"", "\"id\": \"quiet-mover\"", StringComparison.Ordinal)
            .Replace("\"sessions\": 3,", "\"sessions\": 2,", StringComparison.Ordinal)
            .Replace("\"value\": 0.5 }] }", "\"value\": 0.5 }], \"lens_codes\": [{ \"lens\": \"action-modes\", \"code\": \"move\", \"op\": \"at_least\", \"share\": 0.5, \"min_acts\": 1 }] }", StringComparison.Ordinal),
            Token);
        await SetUpAsync();
        var fake = new FakeSelection();
        async Task<PeopleCommandTests.Run> WithActionModesAsync(int day, bool suggest)
        {
            var file = Path.Combine(temp.Path, $"meeting-{day:00}.vtt");
            await File.WriteAllTextAsync(file, LongQuiet.Replace("WEBVTT", $"WEBVTT\n\nNOTE meeting {day}", StringComparison.Ordinal), Token);
            var request = new AnalyzeRequest(new FileInfo(file), "Alpha", ["action-modes"], LensesRoot, temp.DatabasePath, $"2026-10-{day:00}",
                PlaybookFolder: playbook, Suggest: suggest);
            return await PeopleCommandTests.RunAsync((o, e) => AnalyzeCommand.RunAsync(request, o, e, () => new LastSpeakerMoves(), null, () => fake, Token));
        }

        await WithActionModesAsync(1, false);
        await AnalyzeAsync(15, false, () => throw new InvalidOperationException("Not this run."), playbook, Talkative);
        var late = await WithActionModesAsync(8, true);

        Assert.True(late.ExitCode == 0, late.Error);
        Assert.Empty(fake.Inputs);
        Assert.DoesNotContain("quiet-mover", late.Output, StringComparison.Ordinal);
        Assert.Empty(await StoredAsync());
    }

    [Fact]
    public async Task AnEntryAtANewVersion_ClosesItsOpenSuggestion()
    {
        await ThirdAsync(true, () => new FakeSelection());
        var playbook = EmptyPlaybook();
        var entry = await File.ReadAllTextAsync(Path.Combine(Playbook, "low-speaking-share.json"), Token);
        await File.WriteAllTextAsync(Path.Combine(playbook, "low-speaking-share.json"),
            entry.Replace("\"version\": 1,", "\"version\": 2,", StringComparison.Ordinal), Token);

        var next = await AnalyzeAsync(22, false, () => throw new InvalidOperationException("Not this run."), playbook);

        Assert.Equal(0, next.ExitCode);
        Assert.Contains("- low-speaking-share (Chen Wu), suggested 2026-10-15: closed: its playbook entry or lens changed",
            next.Output, StringComparison.Ordinal);
        Assert.Equal("closed", Assert.Single(await StoredAsync()).Status);
    }
}
