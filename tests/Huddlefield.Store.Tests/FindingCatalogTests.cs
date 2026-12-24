using System.Globalization;
using Huddlefield.Core;

namespace Huddlefield.Store.Tests;

/// <summary><see cref="FindingCatalog"/>: what <c>get_findings</c> reads (ADR 0013, M6 Step 3b).</summary>
public sealed class FindingCatalogTests : IAsyncLifetime
{
    private static readonly LensDefinition ActionModes =
        new("action-modes", "m", "medium", "p", "{}", LensRequirements.None, "action-modes", ["move", "follow"], ConsentScope.RoleProfile, 1,
            Patterns: ["action-modes.untested_agreement"]);

    private static readonly LensDefinition Field =
        new("interaction-field", "m", "medium", "p", "{}", LensRequirements.None, "field", ["up"], ConsentScope.RoleProfile, 1);

    private readonly TempDatabase temp = new();
    private StoreDatabase database = null!;
    private Workspace alpha = null!;
    private Workspace beta = null!;
    private Person sarah = null!;
    private Person tom = null!;
    private Person omar = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        database = await StoreDatabase.OpenAsync(temp.Path, Token);
        alpha = await WorkspaceStore.CreateAsync(database, "Alpha", Token);
        beta = await WorkspaceStore.CreateAsync(database, "Beta", Token);
        sarah = await PersonStore.CreateAsync(database, alpha, "Sarah Chen", "Sarah Chen", Token);
        tom = await PersonStore.CreateAsync(database, alpha, "Tom Reyes", "Tom Reyes", Token);
        omar = await PersonStore.CreateAsync(database, beta, "Omar Haddad", "Omar Haddad", Token);
    }

    public async ValueTask DisposeAsync()
    {
        await database.DisposeAsync();
        temp.Dispose();
    }

    private static LensFinding Act(string code, string speaker, string utterance) =>
        new(code, [speaker], [utterance], "why", FindingConfidence.High);

    // Participant s{i} is people[i].
    private async Task<Guid> SaveAsync(
        Workspace workspace, string day, Person[] people, params (LensDefinition Lens, LensResult Result)[] lenses)
    {
        var turnTaking = new TurnTakingResult(
            100, 50, [.. people.Select((_, i) => new ParticipantTurnTaking($"s{i}", 10, 0.1, 5, 0.1, 1, 0, 0, 0))], []);
        var ids = people.Select((p, i) => ($"s{i}", p.Id)).ToDictionary(x => x.Item1, x => x.Item2);
        var session = new SessionToStore(
            $"sha-{workspace.Name}-{day}", $"meeting-{day}.vtt", DateOnly.Parse(day, CultureInfo.InvariantCulture), turnTaking,
            ids, ids.Keys.ToHashSet(), lenses);
        return (await ResultStore.SaveAsync(database, workspace, session, Token)).SessionId;
    }

    private Task<FindingsRead?> ReadAsync(
        Workspace workspace, Guid? session = null, int? person = null, string? lens = null, DateOnly? from = null, DateOnly? to = null) =>
        FindingCatalog.ReadAsync(database, workspace, session, person, lens, from, to, Token);

    [Fact]
    public async Task Read_ReturnsFindingsAndPatternsWithPseudonymNumbers()
    {
        var id = await SaveAsync(alpha, "2026-10-01", [tom, sarah],
            (ActionModes, new LensResult("action-modes", LensStatus.Completed, [Act("follow", "s1", "u0002"), Act("move", "s0", "u0001")], 0, 1, null,
                Patterns: [new DetectedPattern("action-modes.untested_agreement", ["u0001", "u0002"], ["s0", "s1"])])));

        var read = await ReadAsync(alpha, session: id);

        Assert.NotNull(read);
        Assert.True(read.SessionFound);
        Assert.Null(read.PersonId);
        var session = Assert.Single(read.Sessions);
        Assert.Equal(new DateOnly(2026, 10, 1), session.HeldOn);
        Assert.Equal(["move", "follow"], session.Findings.Select(f => f.Code));
        Assert.Equal([tom.Id], session.Findings[0].People.Select(p => p.PersonId));
        Assert.Equal(2, session.Findings[0].People[0].PseudonymNumber);
        Assert.Equal(["u0001"], session.Findings[0].Evidence);
        var pattern = Assert.Single(session.Patterns);
        Assert.Equal("action-modes.untested_agreement", pattern.Detector);
        Assert.Equal(["u0001", "u0002"], pattern.Utterances);
        Assert.Equal([tom.Id, sarah.Id], pattern.People.Select(p => p.PersonId));
    }

    [Fact]
    public async Task Read_GivesTheScopeEachRunWasCheckedUnder_AndNoneForARunStoredBefore0009()
    {
        var pairsField = Field with { ConsentScope = ConsentScope.Pairs };
        var id = await SaveAsync(alpha, "2026-10-01", [tom, sarah],
            (ActionModes, new LensResult("action-modes", LensStatus.Completed, [Act("move", "s0", "u0001")], 0, 1, null,
                Patterns: [new DetectedPattern("action-modes.untested_agreement", ["u0001", "u0002"], ["s0", "s1"])])),
            (pairsField, new LensResult("interaction-field", LensStatus.Completed, [Act("up", "s1", "u0002")], 0, 1, null)));

        var stored = Assert.Single((await ReadAsync(alpha, session: id))!.Sessions);
        using (var command = database.Connection.CreateCommand())
        {
            command.CommandText = "UPDATE lens_run SET consent_scope = NULL WHERE lens_id = 'action-modes'";
            await command.ExecuteNonQueryAsync(Token);
        }

        var before0009 = Assert.Single((await ReadAsync(alpha, session: id))!.Sessions);

        Assert.Equal([("action-modes", ConsentScope.RoleProfile), ("interaction-field", ConsentScope.Pairs)], stored.Findings.Select(f => (f.LensId, f.RunScope)));
        Assert.Equal(ConsentScope.RoleProfile, Assert.Single(stored.Patterns).RunScope);
        Assert.Equal([("action-modes", (ConsentScope?)null), ("interaction-field", ConsentScope.Pairs)], before0009.Findings.Select(f => (f.LensId, f.RunScope)));
        Assert.Null(Assert.Single(before0009.Patterns).RunScope);
    }

    [Fact]
    public async Task Read_SkipsLensRunsThatDidNotComplete()
    {
        var id = await SaveAsync(alpha, "2026-10-01", [sarah],
            (ActionModes, new LensResult("action-modes", LensStatus.Completed, [Act("move", "s0", "u0001")], 0, 1, null)),
            (Field, new LensResult("interaction-field", LensStatus.Inconclusive, [Act("up", "s0", "u0001")], 0, 2, "cut off")));

        var session = Assert.Single((await ReadAsync(alpha, session: id))!.Sessions);

        Assert.Equal(["action-modes"], session.Findings.Select(f => f.LensId));
    }

    [Fact]
    public async Task Read_PersonFilter_TheirSessionsAndTheirFindingsNewestFirst()
    {
        var older = await SaveAsync(alpha, "2026-10-01", [sarah, tom],
            (ActionModes, new LensResult("action-modes", LensStatus.Completed, [Act("move", "s0", "u0001"), Act("follow", "s1", "u0002")], 0, 1, null)));
        await SaveAsync(alpha, "2026-10-08", [sarah],
            (ActionModes, new LensResult("action-modes", LensStatus.Completed, [Act("move", "s0", "u0001")], 0, 1, null)));
        var newest = await SaveAsync(alpha, "2026-10-15", [tom],
            (ActionModes, new LensResult("action-modes", LensStatus.Completed, [Act("move", "s0", "u0001")], 0, 1, null)));

        // Tom is P2 (Sarah was created first); he wasn't in the 2026-10-08 meeting.
        var read = await ReadAsync(alpha, person: 2);

        Assert.NotNull(read);
        Assert.Equal(tom.Id, read.PersonId);
        Assert.Equal([newest, older], read.Sessions.Select(s => s.Id));
        Assert.Equal(["follow"], read.Sessions[1].Findings.Select(f => f.Code));
        Assert.Equal(["move"], read.Sessions[0].Findings.Select(f => f.Code));
    }

    [Fact]
    public async Task Read_LensAndDateFilters()
    {
        await SaveAsync(alpha, "2026-10-01", [sarah],
            (ActionModes, new LensResult("action-modes", LensStatus.Completed, [Act("move", "s0", "u0001")], 0, 1, null)));
        var inRange = await SaveAsync(alpha, "2026-10-08", [sarah],
            (ActionModes, new LensResult("action-modes", LensStatus.Completed, [Act("move", "s0", "u0001")], 0, 1, null)),
            (Field, new LensResult("interaction-field", LensStatus.Completed, [Act("up", "s0", "u0001")], 0, 1, null)));

        var read = await ReadAsync(alpha, person: 1, lens: "interaction-field", from: new DateOnly(2026, 10, 2), to: new DateOnly(2026, 10, 8));

        var session = Assert.Single(read!.Sessions);
        Assert.Equal(inRange, session.Id);
        Assert.Equal(["up"], session.Findings.Select(f => f.Code));
    }

    [Fact]
    public async Task Read_AnotherWorkspacesSessionOrPerson_IsNotFound()
    {
        var theirs = await SaveAsync(beta, "2026-10-01", [omar],
            (ActionModes, new LensResult("action-modes", LensStatus.Completed, [Act("move", "s0", "u0001")], 0, 1, null)));

        var bySession = await ReadAsync(alpha, session: theirs);
        var byPerson = await ReadAsync(alpha, person: 9);

        Assert.NotNull(bySession);
        Assert.False(bySession.SessionFound);
        Assert.Empty(bySession.Sessions);
        Assert.Null(byPerson);
    }
}
