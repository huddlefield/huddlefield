using Huddlefield.Core;

namespace Huddlefield.Store.Tests;

public sealed class PersonStoreTests : IAsyncLifetime
{
    private readonly TempDatabase temp = new();
    private StoreDatabase database = null!;
    private Workspace alpha = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        database = await StoreDatabase.OpenAsync(temp.Path, Token);
        alpha = await WorkspaceStore.CreateAsync(database, "Alpha", Token);
    }

    public async ValueTask DisposeAsync()
    {
        await database.DisposeAsync();
        temp.Dispose();
    }

    [Fact]
    public async Task Create_AssignsTheNextPseudonymAndTheLabelAsAlias()
    {
        var sarah = await PersonStore.CreateAsync(database, alpha, "Sarah Chen", "Sarah Chen", Token);
        var tom = await PersonStore.CreateAsync(database, alpha, "Tom Ruiz", "Speaker 2", Token);

        Assert.Equal("P1", sarah.Pseudonym);
        Assert.Equal("P2", tom.Pseudonym);
        Assert.Equal(["Speaker 2"], tom.Aliases);
        Assert.Equal([sarah, tom], await PersonStore.ListAsync(database, alpha, Token), PersonComparer.Instance);
    }

    [Fact]
    public async Task Create_TrimsNameAndLabel()
    {
        var sarah = await PersonStore.CreateAsync(database, alpha, " Sarah Chen ", "  S. Chen ", Token);

        Assert.Equal("Sarah Chen", sarah.DisplayName);
        Assert.Equal(["S. Chen"], sarah.Aliases);
    }

    [Fact]
    public async Task Pseudonyms_AreNeverReused_EvenAfterAMerge()
    {
        var first = await PersonStore.CreateAsync(database, alpha, "Sarah Chen", "Sarah Chen", Token);
        var second = await PersonStore.CreateAsync(database, alpha, "S. Chen", "S. Chen", Token);
        await PersonStore.MergeAsync(database, alpha, first, second, Token);

        var third = await PersonStore.CreateAsync(database, alpha, "Tom Ruiz", "Tom Ruiz", Token);

        Assert.Equal("P3", third.Pseudonym);
    }

    [Fact]
    public async Task ConcurrentCreates_GetDistinctPseudonyms()
    {
        // A second connection to the same file, as a second huddlefield process would have.
        await using var other = await StoreDatabase.OpenAsync(temp.Path, Token);

        var created = await Task.WhenAll(
            Task.Run(() => PersonStore.CreateAsync(database, alpha, "Sarah Chen", "Sarah Chen", Token), Token),
            Task.Run(() => PersonStore.CreateAsync(other, alpha, "Tom Ruiz", "Tom Ruiz", Token), Token));

        Assert.Equal(["P1", "P2"], created.Select(p => p.Pseudonym).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Workspaces_NumberTheirPeopleSeparately()
    {
        var beta = await WorkspaceStore.CreateAsync(database, "Beta", Token);
        await PersonStore.CreateAsync(database, alpha, "Sarah Chen", "Sarah Chen", Token);

        var inBeta = await PersonStore.CreateAsync(database, beta, "Sarah Chen", "Sarah Chen", Token);

        Assert.Equal("P1", inBeta.Pseudonym);
        Assert.Single(await PersonStore.ListAsync(database, beta, Token));
    }

    [Fact]
    public async Task Create_LabelTaken_ThrowsAndCreatesNobody()
    {
        var sarah = await PersonStore.CreateAsync(database, alpha, "Sarah Chen", "Sarah Chen", Token);

        var ex = await Assert.ThrowsAsync<AliasExistsException>(
            () => PersonStore.CreateAsync(database, alpha, "Someone else", "Sarah Chen", Token));

        Assert.Equal(sarah.Id, ex.Owner.Id);
        Assert.Equal("The label \"Sarah Chen\" already belongs to P1 (Sarah Chen).", ex.Message);
        Assert.Single(await PersonStore.ListAsync(database, alpha, Token));
        Assert.Equal("P2", (await PersonStore.CreateAsync(database, alpha, "Tom Ruiz", "Tom Ruiz", Token)).Pseudonym);
    }

    [Fact]
    public async Task AddAlias_LinksALabelToThePerson()
    {
        var sarah = await PersonStore.CreateAsync(database, alpha, "Sarah Chen", "Sarah Chen", Token);

        var updated = await PersonStore.AddAliasAsync(database, alpha, sarah, "S. Chen", Token);

        Assert.Equal(["Sarah Chen", "S. Chen"], updated.Aliases);
        Assert.Equal([updated], await PersonStore.ListAsync(database, alpha, Token), PersonComparer.Instance);
    }

    [Fact]
    public async Task AddAlias_LabelTakenByAnother_Throws()
    {
        var sarah = await PersonStore.CreateAsync(database, alpha, "Sarah Chen", "Sarah Chen", Token);
        var tom = await PersonStore.CreateAsync(database, alpha, "Tom Ruiz", "Tom Ruiz", Token);

        var ex = await Assert.ThrowsAsync<AliasExistsException>(() => PersonStore.AddAliasAsync(database, alpha, tom, "Sarah Chen", Token));

        Assert.Equal(sarah.Id, ex.Owner.Id);
    }

    [Fact]
    public async Task Merge_KeepsTheOlderPseudonymAndAllAliases_InEitherOrder()
    {
        var sarah = await PersonStore.CreateAsync(database, alpha, "Sarah Chen", "Sarah Chen", Token);
        var duplicate = await PersonStore.CreateAsync(database, alpha, "S. Chen", "S. Chen", Token);

        var kept = await PersonStore.MergeAsync(database, alpha, duplicate, sarah, Token);

        Assert.Equal(sarah.Id, kept.Id);
        Assert.Equal("P1", kept.Pseudonym);
        Assert.Equal("Sarah Chen", kept.DisplayName);
        Assert.Equal(["Sarah Chen", "S. Chen"], kept.Aliases);
        Assert.Equal([kept], await PersonStore.ListAsync(database, alpha, Token), PersonComparer.Instance);
    }

    // The name was given with --name and is no label; without it "Dana" would no longer be redacted (rule 2).
    [Fact]
    public async Task Merge_KeepsTheOtherNameAsALabel()
    {
        var first = await PersonStore.CreateAsync(database, alpha, "Speaker 2", "Speaker 2", Token);
        var named = await PersonStore.CreateAsync(database, alpha, "Dana Lee", "iPhone", Token);

        var kept = await PersonStore.MergeAsync(database, alpha, first, named, Token);

        Assert.Equal(["Speaker 2", "iPhone", "Dana Lee"], kept.Aliases);
    }

    [Fact]
    public async Task Merge_LeavesTheOtherNameToAnyoneElseWhoHasIt()
    {
        var first = await PersonStore.CreateAsync(database, alpha, "Speaker 2", "Speaker 2", Token);
        var named = await PersonStore.CreateAsync(database, alpha, "Dana Lee", "iPhone", Token);
        await PersonStore.CreateAsync(database, alpha, "Dana Lee", "Dana (guest)", Token);
        var labelled = await PersonStore.CreateAsync(database, alpha, "Tom Ruiz", "iPad", Token);
        await PersonStore.CreateAsync(database, alpha, "Speaker 5", "Tom Ruiz", Token);

        await PersonStore.MergeAsync(database, alpha, first, named, Token);
        var kept = await PersonStore.MergeAsync(database, alpha, first, labelled, Token);

        Assert.Equal(["Speaker 2", "iPhone", "iPad"], kept.Aliases);
    }

    [Fact]
    public async Task Merge_SamePerson_Throws()
    {
        var sarah = await PersonStore.CreateAsync(database, alpha, "Sarah Chen", "Sarah Chen", Token);

        await Assert.ThrowsAsync<ArgumentException>(() => PersonStore.MergeAsync(database, alpha, sarah, sarah, Token));
    }

    [Theory]
    [InlineData("", "Sarah Chen")]
    [InlineData("Sarah Chen", " ")]
    public async Task Create_BlankNameOrLabel_Throws(string name, string label) =>
        await Assert.ThrowsAsync<ArgumentException>(() => PersonStore.CreateAsync(database, alpha, name, label, Token));

    [Fact]
    public async Task List_EmptyWorkspace_IsEmpty() => Assert.Empty(await PersonStore.ListAsync(database, alpha, Token));

    // Person holds a list, which records compare by reference; compare its contents instead.
    private sealed class PersonComparer : IEqualityComparer<Person>
    {
        public static readonly PersonComparer Instance = new();

        public bool Equals(Person? x, Person? y) =>
            x is not null && y is not null && x.Id == y.Id && x.Pseudonym == y.Pseudonym
            && x.DisplayName == y.DisplayName && x.Aliases.SequenceEqual(y.Aliases);

        public int GetHashCode(Person obj) => obj.Id.GetHashCode();
    }
}
