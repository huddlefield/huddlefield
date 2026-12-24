using Huddlefield.Core;

namespace Huddlefield.Store.Tests;

public sealed class ConsentStoreTests : IAsyncLifetime
{
    private static readonly DateOnly October21 = new(2026, 10, 21);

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
    }

    public async ValueTask DisposeAsync()
    {
        await database.DisposeAsync();
        temp.Dispose();
    }

    private static NewConsent Verbal(params ConsentScope[] scopes) =>
        new(ConsentMethod.Verbal, scopes.ToHashSet(), October21, "coach", Statement: "Yes, that's fine with me.");

    private static NewConsent Signed(params ConsentScope[] scopes) =>
        new(ConsentMethod.SignedForm, scopes.ToHashSet(), October21, "coach", TemplateVersion: "v1", FileSha256: "ab12", FileName: "signed.pdf");

    private static NewConsent Withdrawal(string? note = null) =>
        new(ConsentMethod.Withdrawal, new HashSet<ConsentScope>(), October21, "coach", Statement: note);

    [Fact]
    public async Task Add_StoresEveryField()
    {
        var before = DateTimeOffset.UtcNow;

        var record = await ConsentStore.AddAsync(database, alpha, sarah, Signed(ConsentScope.Group, ConsentScope.RoleProfile), Token);

        var stored = Assert.Single(await ConsentStore.HistoryAsync(database, alpha, sarah, Token));
        Assert.Equal(record.Id, stored.Id);
        Assert.Equal(sarah.Id, stored.PersonId);
        Assert.Equal(ConsentMethod.SignedForm, stored.Method);
        Assert.Equal([ConsentScope.Group, ConsentScope.RoleProfile], stored.Scopes.Order());
        Assert.Equal(October21, stored.GivenOn);
        Assert.InRange(stored.RecordedAt, before, DateTimeOffset.UtcNow);
        Assert.Equal(record.RecordedAt, stored.RecordedAt);
        Assert.Equal("coach", stored.RecordedBy);
        Assert.Equal("v1", stored.TemplateVersion);
        Assert.Equal("ab12", stored.FileSha256);
        Assert.Equal("signed.pdf", stored.FileName);
        Assert.Null(stored.Statement);
    }

    [Fact]
    public async Task Current_IsTheNewestRecordPerPerson()
    {
        await ConsentStore.AddAsync(database, alpha, sarah, Verbal(ConsentScope.Group), Token);
        var signed = await ConsentStore.AddAsync(database, alpha, sarah, Signed(ConsentScope.Group, ConsentScope.Pairs), Token);
        var tomVerbal = await ConsentStore.AddAsync(database, alpha, tom, Verbal(ConsentScope.Group), Token);

        var current = await ConsentStore.CurrentAsync(database, alpha, Token);

        Assert.Equal(signed.Id, current[sarah.Id].Id);
        Assert.Equal(tomVerbal.Id, current[tom.Id].Id);
    }

    [Fact]
    public async Task Withdrawal_TakesEffectAtOnceAndKeepsTheHistory()
    {
        await ConsentStore.AddAsync(database, alpha, sarah, Signed(ConsentScope.Group, ConsentScope.RoleProfile), Token);

        await ConsentStore.AddAsync(database, alpha, sarah, Withdrawal("Asked by email."), Token);

        var current = (await ConsentStore.CurrentAsync(database, alpha, Token))[sarah.Id];
        Assert.Equal(ConsentMethod.Withdrawal, current.Method);
        Assert.Empty(current.Scopes);
        Assert.Equal("Asked by email.", current.Statement);
        Assert.Equal(
            [ConsentMethod.SignedForm, ConsentMethod.Withdrawal],
            (await ConsentStore.HistoryAsync(database, alpha, sarah, Token)).Select(r => r.Method));
    }

    [Fact]
    public async Task RecordsAddedInTheSameInstant_StillKeepTheirOrder()
    {
        for (var i = 0; i < 20; i++)
        {
            await ConsentStore.AddAsync(database, alpha, sarah, i % 2 == 0 ? Verbal(ConsentScope.Group) : Withdrawal(), Token);
        }

        var history = await ConsentStore.HistoryAsync(database, alpha, sarah, Token);

        Assert.Equal(20, history.Select(r => r.RecordedAt).Distinct().Count());
        Assert.Equal(history.OrderBy(r => r.RecordedAt).Select(r => r.Id), history.Select(r => r.Id));
        Assert.Equal(ConsentMethod.Withdrawal, (await ConsentStore.CurrentAsync(database, alpha, Token))[sarah.Id].Method);
    }

    private static NewConsent Attested => new(ConsentMethod.CoachAttested, new HashSet<ConsentScope> { ConsentScope.Group }, October21, "coach",
        FileSha256: "cd34", FileName: "agreement.pdf", Statement: "Coaching agreement with Acme, 2026-09-30");

    [Fact]
    public async Task Attest_RecordsOnlyWhereTheOwnChoiceDoesNotWin()
    {
        await ConsentStore.AddAsync(database, alpha, tom, Withdrawal(), Token);

        var outcomes = await ConsentStore.AttestAsync(database, alpha, [sarah, tom], Attested, Token);
        var again = await ConsentStore.AttestAsync(database, alpha, [sarah], Attested, Token);

        Assert.Equal([null, "withdrew; only they can change that"], outcomes.Select(o => o.SkipReason));
        Assert.False(outcomes[0].ReplacedAttestation);
        Assert.True(again[0].ReplacedAttestation);
        var current = await ConsentStore.CurrentAsync(database, alpha, Token);
        Assert.Equal(ConsentMethod.CoachAttested, current[sarah.Id].Method);
        Assert.Equal("cd34", current[sarah.Id].FileSha256);
        Assert.Equal("agreement.pdf", current[sarah.Id].FileName);
        Assert.Equal(ConsentMethod.Withdrawal, current[tom.Id].Method);
    }

    [Fact]
    public async Task Attest_OtherMethod_IsRejected() =>
        await Assert.ThrowsAsync<ArgumentException>(() => ConsentStore.AttestAsync(database, alpha, [sarah], Verbal(ConsentScope.Group), Token));

    [Fact]
    public async Task PersonWithoutConsent_IsNotInCurrent()
    {
        await ConsentStore.AddAsync(database, alpha, sarah, Verbal(ConsentScope.Group), Token);

        Assert.False((await ConsentStore.CurrentAsync(database, alpha, Token)).ContainsKey(tom.Id));
        Assert.Empty(await ConsentStore.HistoryAsync(database, alpha, tom, Token));
    }

    public static TheoryData<NewConsent> InvalidConsents => new()
    {
        new NewConsent(ConsentMethod.Verbal, new HashSet<ConsentScope>(), October21, "coach", Statement: "Yes."),
        new NewConsent(ConsentMethod.Verbal, new HashSet<ConsentScope> { ConsentScope.Group }, October21, "coach"),
        new NewConsent(ConsentMethod.SignedForm, new HashSet<ConsentScope> { ConsentScope.Group }, October21, "coach", TemplateVersion: "v1"),
        new NewConsent(ConsentMethod.Withdrawal, new HashSet<ConsentScope> { ConsentScope.Group }, October21, "coach"),
        new NewConsent(ConsentMethod.Verbal, new HashSet<ConsentScope> { ConsentScope.Group }, October21, " ", Statement: "Yes."),
        new NewConsent(ConsentMethod.CoachAttested, new HashSet<ConsentScope> { ConsentScope.Group }, October21, "coach"),
    };

    [Theory]
    [MemberData(nameof(InvalidConsents))]
    public async Task InvalidConsent_IsRejectedAndNothingIsStored(NewConsent consent)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => ConsentStore.AddAsync(database, alpha, sarah, consent, Token));

        Assert.Empty(await ConsentStore.HistoryAsync(database, alpha, sarah, Token));
    }

    [Fact]
    public async Task OtherWorkspace_SeesNoneOfIt()
    {
        var beta = await WorkspaceStore.CreateAsync(database, "Beta", Token);
        await ConsentStore.AddAsync(database, alpha, sarah, Verbal(ConsentScope.Group), Token);

        Assert.Empty(await ConsentStore.CurrentAsync(database, beta, Token));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Merge_WhileEitherHasWithdrawn_IsRefusedAndChangesNothing(bool duplicateWithdrew)
    {
        // A merge would combine both histories and the newest record would win, possibly bringing consent back.
        var duplicate = await PersonStore.CreateAsync(database, alpha, "S. Chen", "S. Chen", Token);
        await ConsentStore.AddAsync(database, alpha, duplicateWithdrew ? sarah : duplicate, Signed(ConsentScope.Group, ConsentScope.RoleProfile), Token);
        await ConsentStore.AddAsync(database, alpha, duplicateWithdrew ? duplicate : sarah, Withdrawal("Withdrew."), Token);

        var ex = await Assert.ThrowsAsync<MergeConflictException>(() => PersonStore.MergeAsync(database, alpha, sarah, duplicate, Token));

        Assert.Contains("has withdrawn consent", ex.Message, StringComparison.Ordinal);
        Assert.Equal(3, (await PersonStore.ListAsync(database, alpha, Token)).Count);
        Assert.Single(await ConsentStore.HistoryAsync(database, alpha, sarah, Token));
    }

    [Fact]
    public async Task Merge_CombinesBothConsentHistories_AndTheNewestStillWins()
    {
        // architecture.md: a merge combines history. Consent given under the duplicate moves to the person kept.
        var duplicate = await PersonStore.CreateAsync(database, alpha, "S. Chen", "S. Chen", Token);
        await ConsentStore.AddAsync(database, alpha, sarah, Verbal(ConsentScope.Group), Token);
        var newest = await ConsentStore.AddAsync(database, alpha, duplicate, Signed(ConsentScope.Group, ConsentScope.Pairs), Token);

        var kept = await PersonStore.MergeAsync(database, alpha, duplicate, sarah, Token);

        Assert.Equal(sarah.Id, kept.Id);
        Assert.Equal(2, (await ConsentStore.HistoryAsync(database, alpha, kept, Token)).Count);
        Assert.Equal(newest.Id, (await ConsentStore.CurrentAsync(database, alpha, Token))[kept.Id].Id);
    }
}
