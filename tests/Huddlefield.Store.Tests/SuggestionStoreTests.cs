using Huddlefield.Core;

namespace Huddlefield.Store.Tests;

public sealed class SuggestionStoreTests : IAsyncLifetime
{
    private static readonly DateOnly October22 = new(2026, 10, 22);
    private static readonly DateOnly October29 = new(2026, 10, 29);

    private static readonly TurnTakingResult TurnTaking = new(
        60, 30,
        [
            new ParticipantTurnTaking("s1", 50, 50 / 60.0, 25, 25 / 30.0, 3, 0, 0, 1),
            new ParticipantTurnTaking("s2", 10, 10 / 60.0, 5, 5 / 30.0, 2, 0, 0, 0),
        ],
        []);

    private readonly TempDatabase temp = new();
    private StoreDatabase database = null!;
    private Workspace alpha = null!;
    private Person sarah = null!;
    private Person tom = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        database = await StoreDatabase.OpenAsync(temp.Path, Token);
        alpha = await WorkspaceStore.CreateAsync(database, "Alpha", Token);
        sarah = await PersonStore.CreateAsync(database, alpha, "Sarah Chen", "Sarah Chen", Token);
        tom = await PersonStore.CreateAsync(database, alpha, "Tom Ruiz", "Tom Ruiz", Token);
        await ConsentAsync(sarah);
        await ConsentAsync(tom);
    }

    public async ValueTask DisposeAsync()
    {
        await database.DisposeAsync();
        temp.Dispose();
    }

    private async Task<Guid> SessionAsync(string sha, DateOnly heldOn, Person? first = null, Person? second = null)
    {
        var outcome = await ResultStore.SaveAsync(database, alpha, new SessionToStore(
            sha, "team-sync.vtt", heldOn, TurnTaking,
            new Dictionary<string, Guid> { ["s1"] = (first ?? tom).Id, ["s2"] = (second ?? sarah).Id }, new HashSet<string>(), []), Token);
        return outcome.SessionId;
    }

    // Tom (the target) cited with one of Sarah's lines.
    private SuggestionToStore AboutTom(Guid session, string remedy = "open-with-go-around", Guid? target = null) => new(
        session, target ?? tom.Id, "low-speaking-share", 1, [remedy], ["u0002", "u0003"], 1, "claude-sonnet-5-5", "claude-sonnet-5-5-20261001",
        [target ?? tom.Id, sarah.Id]);

    private SuggestionToStore ForTheTeam(Guid session) => new(
        session, null, "stuck-loop", 2, ["name-the-loop", "time-box"], ["u0004"], 1, "claude-sonnet-5-5", null, [sarah.Id]);

    private async Task<List<(string? Person, int EntryVersion, string Remedies, string Evidence, string Model, string? Answered, string Status)>> RowsAsync()
    {
        var rows = new List<(string?, int, string, string, string, string?, string)>();
        using var command = SqlCommands.Create(database, null,
            "SELECT person_id, entry_version, remedies, evidence, model, answered_model, status FROM suggestion ORDER BY entry_id, created_at");
        using var reader = await command.ExecuteReaderAsync(Token);
        while (await reader.ReadAsync(Token))
        {
            rows.Add((SqlCommands.NullableString(reader, 0), reader.GetInt32(1), reader.GetString(2), reader.GetString(3), reader.GetString(4),
                SqlCommands.NullableString(reader, 5), reader.GetString(6)));
        }

        return rows;
    }

    private async Task<List<string>> ParticipantsAsync()
    {
        var people = new List<string>();
        using var command = SqlCommands.Create(database, null, "SELECT person_id FROM suggestion_participant ORDER BY person_id");
        using var reader = await command.ExecuteReaderAsync(Token);
        while (await reader.ReadAsync(Token))
        {
            people.Add(reader.GetString(0));
        }

        return people;
    }

    // Consent to a suggestion about them by default, as PlaybookStep requires before it matches a person entry.
    private Task<ConsentRecord> ConsentAsync(Person person, params ConsentScope[] scopes) => ConsentStore.AddAsync(database, alpha, person,
        new NewConsent(ConsentMethod.Verbal,
            (scopes.Length == 0 ? [ConsentScope.Group, ConsentScope.RoleProfile, ConsentScope.SuggestionsAboutMe] : scopes).ToHashSet(),
            October22, "coach", Statement: "Yes."), Token);

    private Task<(ConsentRecord Record, HistoryDeleted Deleted)> WithdrawAsync(Person person) => ConsentStore.WithdrawAsync(database, alpha, person,
        new NewConsent(ConsentMethod.Withdrawal, new HashSet<ConsentScope>(), October22, "coach"), Token);

    [Fact]
    public async Task Save_StoresIdsVersionsAndModels_AsOpen()
    {
        var session = await SessionAsync("a", October22);

        Assert.Equal(SuggestionSaved.Stored, await SuggestionStore.SaveAsync(database, alpha, AboutTom(session), Token));
        Assert.Equal(SuggestionSaved.Stored, await SuggestionStore.SaveAsync(database, alpha, ForTheTeam(session), Token));

        Assert.Equal(
            [
                (tom.Id.ToString("D"), 1, "open-with-go-around", "u0002 u0003", "claude-sonnet-5-5", "claude-sonnet-5-5-20261001", "open"),
                (null, 2, "name-the-loop time-box", "u0004", "claude-sonnet-5-5", null, "open"),
            ],
            await RowsAsync());
        Assert.Equal(new[] { sarah.Id.ToString("D"), sarah.Id.ToString("D"), tom.Id.ToString("D") }.Order(), await ParticipantsAsync());
    }

    [Fact]
    public async Task SaveAgain_ForTheSameSessionEntryAndSubject_ReplacesIt()
    {
        var session = await SessionAsync("a", October22);
        await SuggestionStore.SaveAsync(database, alpha, AboutTom(session), Token);
        await SuggestionStore.SaveAsync(database, alpha, ForTheTeam(session), Token);

        await SuggestionStore.SaveAsync(database, alpha, AboutTom(session, remedy: "invite-first"), Token);
        await SuggestionStore.SaveAsync(database, alpha, ForTheTeam(session), Token);

        Assert.Equal(["invite-first", "name-the-loop time-box"], (await RowsAsync()).Select(r => r.Remedies));
        Assert.Equal(3, (await ParticipantsAsync()).Count);
    }

    [Fact]
    public async Task Save_ForAnotherSubjectOrSession_KeepsTheFirst()
    {
        var first = await SessionAsync("a", October22);
        var second = await SessionAsync("b", October29);
        await SuggestionStore.SaveAsync(database, alpha, AboutTom(first), Token);

        await SuggestionStore.SaveAsync(database, alpha, AboutTom(first, target: sarah.Id) with { People = [sarah.Id] }, Token);
        await SuggestionStore.SaveAsync(database, alpha, AboutTom(second), Token);

        Assert.Equal(3, (await RowsAsync()).Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Save_NamingSomeoneWhoWithdrew_StoresNothing(bool target)
    {
        var session = await SessionAsync("a", October22);
        await WithdrawAsync(target ? tom : sarah);

        Assert.Equal(SuggestionSaved.ConsentChanged, await SuggestionStore.SaveAsync(database, alpha, AboutTom(session), Token));
        Assert.Empty(await RowsAsync());
    }

    [Theory]
    [InlineData(ConsentScope.Group, ConsentScope.RoleProfile)]
    [InlineData(ConsentScope.Group, ConsentScope.SuggestionsAboutMe)]
    public async Task Save_WhoseTargetNoLongerGrantsBothScopes_StoresNothing(ConsentScope first, ConsentScope second)
    {
        var session = await SessionAsync("a", October22);
        await ConsentAsync(tom, first, second);

        Assert.Equal(SuggestionSaved.ConsentChanged, await SuggestionStore.SaveAsync(database, alpha, AboutTom(session), Token));
        // A group suggestion needs only group from the people it names.
        await ConsentAsync(sarah, ConsentScope.Group);
        Assert.Equal(SuggestionSaved.Stored, await SuggestionStore.SaveAsync(database, alpha, ForTheTeam(session), Token));
        Assert.Single(await RowsAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Save_NamingSomeoneWhoDroppedGroup_StoresNothing(bool target)
    {
        // Not a withdrawal, but the lines it cites were sent under group consent (M5 close).
        var session = await SessionAsync("a", October22);
        await ConsentAsync(target ? tom : sarah, ConsentScope.RoleProfile, ConsentScope.SuggestionsAboutMe);

        Assert.Equal(SuggestionSaved.ConsentChanged, await SuggestionStore.SaveAsync(database, alpha, AboutTom(session), Token));
        // The team suggestion names only Sarah, so only her dropping group stops it.
        Assert.Equal(target ? SuggestionSaved.Stored : SuggestionSaved.ConsentChanged,
            await SuggestionStore.SaveAsync(database, alpha, ForTheTeam(session), Token));
        Assert.Equal(target ? 1 : 0, (await RowsAsync()).Count);
    }

    [Fact]
    public async Task SaveAgain_AfterTheCheck_KeepsTheCheckedOne()
    {
        var session = await SessionAsync("a", October22);
        await SuggestionStore.SaveAsync(database, alpha, AboutTom(session), Token);
        using (var check = SqlCommands.Create(database, null, "UPDATE suggestion SET status = 'improved'"))
        {
            await check.ExecuteNonQueryAsync(Token);
        }

        Assert.Equal(SuggestionSaved.AlreadyChecked,
            await SuggestionStore.SaveAsync(database, alpha, AboutTom(session, remedy: "invite-first"), Token));
        var row = Assert.Single(await RowsAsync());
        Assert.Equal(("open-with-go-around", "improved"), (row.Remedies, row.Status));
    }

    [Fact]
    public async Task IsChecked_OnlyForAChecked_SameSessionEntryAndSubject()
    {
        var session = await SessionAsync("a", October22);
        var other = await SessionAsync("b", October29);
        await SuggestionStore.SaveAsync(database, alpha, AboutTom(session), Token);
        Assert.False(await SuggestionStore.IsCheckedAsync(database, alpha, session, "low-speaking-share", tom.Id, Token));

        using (var check = SqlCommands.Create(database, null, "UPDATE suggestion SET status = 'unchanged'"))
        {
            await check.ExecuteNonQueryAsync(Token);
        }

        Assert.True(await SuggestionStore.IsCheckedAsync(database, alpha, session, "low-speaking-share", tom.Id, Token));
        Assert.False(await SuggestionStore.IsCheckedAsync(database, alpha, other, "low-speaking-share", tom.Id, Token));
        Assert.False(await SuggestionStore.IsCheckedAsync(database, alpha, session, "low-speaking-share", null, Token));
        Assert.False(await SuggestionStore.IsCheckedAsync(database, alpha, session, "stuck-loop", tom.Id, Token));
    }

    [Fact]
    public async Task PatternLenses_AreStoredWithAGroupSuggestion_AndReadBackForTheCheck()
    {
        var session = await SessionAsync("a", October22);
        await SuggestionStore.SaveAsync(database, alpha, ForTheTeam(session) with { PatternLenses = ["action-modes", "interaction-field"] }, Token);
        await SuggestionStore.SaveAsync(database, alpha, AboutTom(session), Token);

        var listed = await SuggestionStore.ListUnclosedAsync(database, alpha, Token);

        Assert.Equal(["action-modes", "interaction-field"], listed.Single(s => s.Check.PersonId is null).Check.PatternLenses);
        Assert.Null(listed.Single(s => s.Check.PersonId is not null).Check.PatternLenses);
    }

    [Theory]
    [InlineData(true, "action-modes")] // a person entry has no pattern conditions
    [InlineData(false, "")]
    [InlineData(false, "action-modes lite")]
    [InlineData(false, null)] // an empty list: NULL is the only "none"
    public async Task Save_WithPatternLensesThatCantBeStored_IsRejectedAndStoresNothing(bool aboutTom, string? lens)
    {
        var session = await SessionAsync("a", October22);
        IReadOnlyList<string> lenses = lens is null ? [] : [lens];

        await Assert.ThrowsAsync<ArgumentException>(() => SuggestionStore.SaveAsync(
            database, alpha, (aboutTom ? AboutTom(session) : ForTheTeam(session)) with { PatternLenses = lenses }, Token));
        Assert.Empty(await RowsAsync());
    }

    [Fact]
    public async Task Save_WhoseTargetIsNotAmongItsPeople_IsRejected()
    {
        var session = await SessionAsync("a", October22);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            SuggestionStore.SaveAsync(database, alpha, AboutTom(session) with { People = [sarah.Id] }, Token));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            SuggestionStore.SaveAsync(database, alpha, ForTheTeam(session) with { People = [] }, Token));
    }

    [Fact]
    public async Task FindOpen_FindsTheSameEntryAndSubjectInAnotherSession_AnyVersion()
    {
        var first = await SessionAsync("a", October22);
        var current = await SessionAsync("b", October29);
        await SuggestionStore.SaveAsync(database, alpha, AboutTom(first) with { EntryVersion = 3 }, Token);
        await SuggestionStore.SaveAsync(database, alpha, ForTheTeam(first), Token);

        var open = await SuggestionStore.FindOpenAsync(database, alpha, "low-speaking-share", tom.Id, current, Token);
        var group = await SuggestionStore.FindOpenAsync(database, alpha, "stuck-loop", null, current, Token);

        Assert.Equal(October22, open);
        Assert.Equal(October22, group);
    }

    [Fact]
    public async Task FindOpen_IgnoresTheCurrentSessionOtherSubjectsAndClosedChecks()
    {
        var first = await SessionAsync("a", October22);
        var current = await SessionAsync("b", October29);
        await SuggestionStore.SaveAsync(database, alpha, AboutTom(current), Token);
        await SuggestionStore.SaveAsync(database, alpha, AboutTom(first, target: sarah.Id) with { People = [sarah.Id] }, Token);
        await SuggestionStore.SaveAsync(database, alpha, ForTheTeam(first), Token);
        await SuggestionStore.SaveAsync(database, alpha, AboutTom(first), Token);
        using (var close = SqlCommands.Create(database, null,
            "UPDATE suggestion SET status = 'improved' WHERE session_id = $session AND person_id = $person",
            ("$session", first.ToString("D")), ("$person", tom.Id.ToString("D"))))
        {
            await close.ExecuteNonQueryAsync(Token);
        }

        Assert.Null(await SuggestionStore.FindOpenAsync(database, alpha, "low-speaking-share", tom.Id, current, Token));
        Assert.Null(await SuggestionStore.FindOpenAsync(database, alpha, "low-speaking-share", null, current, Token));
        Assert.Null(await SuggestionStore.FindOpenAsync(database, alpha, "stuck-loop", tom.Id, current, Token));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Withdrawal_DeletesEverySuggestionThatNamesThem(bool target)
    {
        var session = await SessionAsync("a", October22);
        await SuggestionStore.SaveAsync(database, alpha, AboutTom(session), Token);
        await SuggestionStore.SaveAsync(database, alpha, ForTheTeam(session), Token);

        var (_, deleted) = await WithdrawAsync(target ? tom : sarah);

        // Tom is named only by his own suggestion; Sarah by both.
        Assert.Equal(target ? 1 : 2, deleted.Suggestions);
        Assert.Equal(target ? 1 : 0, (await RowsAsync()).Count);
    }

    [Fact]
    public async Task Merge_MovesSuggestionsToThePersonKept()
    {
        var duplicate = await PersonStore.CreateAsync(database, alpha, "T. Ruiz", "T. Ruiz", Token);
        await ConsentAsync(duplicate);
        var first = await SessionAsync("a", October22, first: duplicate);
        var current = await SessionAsync("b", October29);
        await SuggestionStore.SaveAsync(database, alpha, AboutTom(first, target: duplicate.Id), Token);

        await PersonStore.MergeAsync(database, alpha, duplicate, tom, Token);

        Assert.Equal(tom.Id.ToString("D"), Assert.Single(await RowsAsync()).Person);
        Assert.Contains(tom.Id.ToString("D"), await ParticipantsAsync());
        Assert.NotNull(await SuggestionStore.FindOpenAsync(database, alpha, "low-speaking-share", tom.Id, current, Token));
    }

    [Fact]
    public async Task Merge_BothInOneKeptSuggestion_IsRefused()
    {
        // The suggestion was stored when Tom's duplicate spoke with Sarah; the speakers were linked again since, so only
        // the suggestion still has them both.
        var duplicate = await PersonStore.CreateAsync(database, alpha, "S. Chen", "S. Chen", Token);
        await ConsentAsync(duplicate);
        var session = await SessionAsync("a", October22, second: duplicate);
        await SuggestionStore.SaveAsync(database, alpha, AboutTom(session) with { People = [tom.Id, duplicate.Id, sarah.Id] }, Token);
        await SessionAsync("a", October22);

        var ex = await Assert.ThrowsAsync<MergeConflictException>(() => PersonStore.MergeAsync(database, alpha, duplicate, sarah, Token));

        Assert.Contains("both appear in 1 stored session,", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ListUnclosed_ReadsIdsAndStatus_OldestMeetingFirst()
    {
        var later = await SessionAsync("b", October29);
        var first = await SessionAsync("a", October22);
        await SuggestionStore.SaveAsync(database, alpha, AboutTom(later), Token);
        await SuggestionStore.SaveAsync(database, alpha, ForTheTeam(first), Token);
        await SuggestionStore.SaveAsync(database, alpha, AboutTom(first), Token);

        var listed = await SuggestionStore.ListUnclosedAsync(database, alpha, Token);

        Assert.Equal(
            [
                (October22, new SuggestionToCheck(first, tom.Id, "low-speaking-share", 1)),
                (October22, new SuggestionToCheck(first, null, "stuck-loop", 2)),
                (October29, new SuggestionToCheck(later, tom.Id, "low-speaking-share", 1)),
            ],
            listed.Select(s => (s.HeldOn, s.Check)));
        Assert.All(listed, s => Assert.Equal(SuggestionStatus.Open, s.Status));
    }

    [Theory]
    [InlineData(SuggestionStatus.Improved, "improved")]
    [InlineData(SuggestionStatus.Unchanged, "unchanged")]
    [InlineData(SuggestionStatus.Worse, "worse")]
    [InlineData(SuggestionStatus.Open, "open")]
    public async Task SetStatus_IsReadBackAndKeptInTheList(SuggestionStatus status, string code)
    {
        await SuggestionStore.SaveAsync(database, alpha, AboutTom(await SessionAsync("a", October22)), Token);
        var id = Assert.Single(await SuggestionStore.ListUnclosedAsync(database, alpha, Token)).Id;

        Assert.True(await SuggestionStore.SetStatusAsync(database, alpha, id, status, Token));

        Assert.Equal(code, Assert.Single(await RowsAsync()).Status);
        Assert.Equal(status, Assert.Single(await SuggestionStore.ListUnclosedAsync(database, alpha, Token)).Status);
    }

    [Fact]
    public async Task SetStatus_Closed_LeavesTheListAndFreesTheEntry()
    {
        var first = await SessionAsync("a", October22);
        await SuggestionStore.SaveAsync(database, alpha, AboutTom(first), Token);
        var id = Assert.Single(await SuggestionStore.ListUnclosedAsync(database, alpha, Token)).Id;

        await SuggestionStore.SetStatusAsync(database, alpha, id, SuggestionStatus.Closed, Token);

        Assert.Empty(await SuggestionStore.ListUnclosedAsync(database, alpha, Token));
        Assert.Null(await SuggestionStore.FindOpenAsync(database, alpha, "low-speaking-share", tom.Id, Guid.NewGuid(), Token));
    }

    [Fact]
    public async Task SaveAgain_AfterItClosed_ReplacesIt()
    {
        // Closed ends a check without a result (e.g. the entry changed), so a re-run of that meeting may suggest again.
        var session = await SessionAsync("a", October22);
        await SuggestionStore.SaveAsync(database, alpha, AboutTom(session), Token);
        var id = Assert.Single(await SuggestionStore.ListUnclosedAsync(database, alpha, Token)).Id;
        await SuggestionStore.SetStatusAsync(database, alpha, id, SuggestionStatus.Closed, Token);

        Assert.Equal(SuggestionSaved.Stored, await SuggestionStore.SaveAsync(database, alpha, AboutTom(session, remedy: "invite-first"), Token));
        var row = Assert.Single(await RowsAsync());
        Assert.Equal(("invite-first", "open"), (row.Remedies, row.Status));
    }

    [Fact]
    public async Task ListAndSetStatus_StayInTheirWorkspace()
    {
        await SuggestionStore.SaveAsync(database, alpha, AboutTom(await SessionAsync("a", October22)), Token);
        var id = Assert.Single(await SuggestionStore.ListUnclosedAsync(database, alpha, Token)).Id;
        var beta = await WorkspaceStore.CreateAsync(database, "Beta", Token);

        Assert.Empty(await SuggestionStore.ListUnclosedAsync(database, beta, Token));
        Assert.False(await SuggestionStore.SetStatusAsync(database, beta, id, SuggestionStatus.Improved, Token));
        Assert.Equal("open", Assert.Single(await RowsAsync()).Status);
    }
}
