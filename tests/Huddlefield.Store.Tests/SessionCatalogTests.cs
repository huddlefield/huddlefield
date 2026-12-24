using Huddlefield.Core;

namespace Huddlefield.Store.Tests;

/// <summary><see cref="SessionCatalog"/>: what <c>list_sessions</c> reads (ADR 0013).</summary>
public sealed class SessionCatalogTests : IAsyncLifetime
{
    private static readonly TurnTakingResult TurnTaking = new(
        60, 20, [new ParticipantTurnTaking("s1", 60, 1, 20, 1, 2, 0, 0, 0)], []);

    private readonly TempDatabase temp = new();
    private StoreDatabase database = null!;
    private Workspace alpha = null!;
    private Workspace beta = null!;
    private Person sarah = null!;
    private Person omar = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        database = await StoreDatabase.OpenAsync(temp.Path, Token);
        alpha = await WorkspaceStore.CreateAsync(database, "Alpha", Token);
        beta = await WorkspaceStore.CreateAsync(database, "Beta", Token);
        sarah = await PersonStore.CreateAsync(database, alpha, "Sarah Chen", "Sarah Chen", Token);
        omar = await PersonStore.CreateAsync(database, beta, "Omar Haddad", "Omar Haddad", Token);
    }

    public async ValueTask DisposeAsync()
    {
        await database.DisposeAsync();
        temp.Dispose();
    }

    private static LensDefinition Lens(string id) =>
        new(id, "claude-sonnet-5-5", "medium", "p", "{}", LensRequirements.None, id, ["move"], ConsentScope.Group, 1);

    private async Task<Guid> SaveAsync(Workspace workspace, Person person, string day, params (string Lens, LensStatus Status)[] lenses)
    {
        var session = new SessionToStore(
            $"sha-{workspace.Name}-{day}", $"meeting-{day}.vtt", DateOnly.Parse(day, System.Globalization.CultureInfo.InvariantCulture), TurnTaking,
            new Dictionary<string, Guid> { ["s1"] = person.Id }, new HashSet<string>(),
            [.. lenses.Select(l => (Lens(l.Lens), new LensResult(l.Lens, l.Status, [], 0, 1, null)))]);
        return (await ResultStore.SaveAsync(database, workspace, session, Token)).SessionId;
    }

    [Fact]
    public async Task List_ReturnsOwnSessionsNewestFirstWithCompletedLensesOnly()
    {
        var older = await SaveAsync(alpha, sarah, "2026-10-01", ("action-modes", LensStatus.Completed));
        var newer = await SaveAsync(alpha, sarah, "2026-10-08",
            ("action-modes", LensStatus.Skipped), ("field", LensStatus.Completed), ("bales", LensStatus.Inconclusive), ("ask", LensStatus.Completed));
        await SaveAsync(beta, omar, "2026-10-05", ("action-modes", LensStatus.Completed));

        var list = await SessionCatalog.ListAsync(database, alpha, null, null, 100, Token);

        Assert.Equal(2, list.Total);
        Assert.Equal([newer, older], list.Sessions.Select(s => s.Id));
        Assert.Equal(new DateOnly(2026, 10, 8), list.Sessions[0].HeldOn);
        Assert.Equal(["ask", "field"], list.Sessions[0].CompletedLenses);
        Assert.Equal(["action-modes"], list.Sessions[1].CompletedLenses);
    }

    [Fact]
    public async Task List_FiltersByInclusiveDatesAndCountsBeyondTheLimit()
    {
        foreach (var day in new[] { "2026-10-01", "2026-10-02", "2026-10-03", "2026-10-04" })
        {
            await SaveAsync(alpha, sarah, day);
        }

        var list = await SessionCatalog.ListAsync(database, alpha, new DateOnly(2026, 10, 2), new DateOnly(2026, 10, 4), 2, Token);

        Assert.Equal(3, list.Total);
        Assert.Equal([new DateOnly(2026, 10, 4), new DateOnly(2026, 10, 3)], list.Sessions.Select(s => s.HeldOn));
        Assert.Empty(list.Sessions[0].CompletedLenses);
    }

    [Fact]
    public async Task List_WithNothingStored_IsEmpty()
    {
        var list = await SessionCatalog.ListAsync(database, alpha, null, null, 100, Token);

        Assert.Equal(0, list.Total);
        Assert.Empty(list.Sessions);
    }
}
