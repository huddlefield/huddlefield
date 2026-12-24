namespace Huddlefield.Store.Tests;

public class WorkspaceStoreTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Create_ThenFind_ReturnsTheWorkspace()
    {
        using var temp = new TempDatabase();
        await using var database = await StoreDatabase.OpenAsync(temp.Path, Token);
        var before = DateTimeOffset.UtcNow;

        var created = await WorkspaceStore.CreateAsync(database, "Alpha", Token);
        var found = await WorkspaceStore.FindAsync(database, "Alpha", Token);

        Assert.Equal(created, found);
        Assert.Equal("Alpha", created.Name);
        Assert.NotEqual(Guid.Empty, created.Id);
        Assert.InRange(created.CreatedAt, before, DateTimeOffset.UtcNow);
    }

    [Fact]
    public async Task Create_TrimsTheName()
    {
        using var temp = new TempDatabase();
        await using var database = await StoreDatabase.OpenAsync(temp.Path, Token);

        var created = await WorkspaceStore.CreateAsync(database, "  Alpha team ", Token);

        Assert.Equal("Alpha team", created.Name);
    }

    [Fact]
    public async Task Find_IgnoresCaseAndSurroundingSpace()
    {
        using var temp = new TempDatabase();
        await using var database = await StoreDatabase.OpenAsync(temp.Path, Token);
        var created = await WorkspaceStore.CreateAsync(database, "Alpha", Token);

        Assert.Equal(created, await WorkspaceStore.FindAsync(database, " alpha", Token));
    }

    [Fact]
    public async Task Find_Unknown_ReturnsNull()
    {
        using var temp = new TempDatabase();
        await using var database = await StoreDatabase.OpenAsync(temp.Path, Token);

        Assert.Null(await WorkspaceStore.FindAsync(database, "Alpha", Token));
    }

    [Theory]
    [InlineData("Alpha")]
    [InlineData("ALPHA")]
    public async Task Create_ExistingName_Throws(string again)
    {
        using var temp = new TempDatabase();
        await using var database = await StoreDatabase.OpenAsync(temp.Path, Token);
        await WorkspaceStore.CreateAsync(database, "Alpha", Token);

        var ex = await Assert.ThrowsAsync<WorkspaceExistsException>(() => WorkspaceStore.CreateAsync(database, again, Token));

        Assert.Equal("A workspace named 'Alpha' already exists.", ex.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Create_BlankName_Throws(string name)
    {
        using var temp = new TempDatabase();
        await using var database = await StoreDatabase.OpenAsync(temp.Path, Token);

        await Assert.ThrowsAsync<ArgumentException>(() => WorkspaceStore.CreateAsync(database, name, Token));
    }

    [Fact]
    public async Task Workspace_SurvivesReopening()
    {
        using var temp = new TempDatabase();
        Workspace created;
        await using (var first = await StoreDatabase.OpenAsync(temp.Path, Token))
        {
            created = await WorkspaceStore.CreateAsync(first, "Alpha", Token);
        }

        await using var database = await StoreDatabase.OpenAsync(temp.Path, Token);

        Assert.Equal(created, await WorkspaceStore.FindAsync(database, "Alpha", Token));
    }
}
