using System.Globalization;
using Huddlefield.Core;

namespace Huddlefield.Store.Tests;

/// <summary><see cref="MetricsCatalog"/>: what <c>get_session_metrics</c> and <c>compare_sessions</c> read (ADR 0013).</summary>
public sealed class MetricsCatalogTests : IAsyncLifetime
{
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

    private async Task<Guid> SaveAsync(Workspace workspace, string day, params Person[] people)
    {
        var turnTaking = new TurnTakingResult(
            100, 50,
            [.. people.Select((p, i) => new ParticipantTurnTaking($"s{i}", 100.0 / people.Length, 1.0 / people.Length, 50 / people.Length, 1.0 / people.Length, i + 1, i, 0, i * 2))],
            [], LengthSeconds: 120);
        var session = new SessionToStore(
            $"sha-{workspace.Name}-{day}", $"meeting-{day}.vtt", DateOnly.Parse(day, CultureInfo.InvariantCulture), turnTaking,
            people.Select((p, i) => ($"s{i}", p.Id)).ToDictionary(x => x.Item1, x => x.Item2), new HashSet<string>(), []);
        return (await ResultStore.SaveAsync(database, workspace, session, Token)).SessionId;
    }

    [Fact]
    public async Task Read_ReturnsTheSessionWithPseudonymsInOrder()
    {
        var id = await SaveAsync(alpha, "2026-10-01", tom, sarah);

        var metrics = await MetricsCatalog.ReadAsync(database, alpha, id, Token);

        Assert.NotNull(metrics);
        Assert.Equal(new DateOnly(2026, 10, 1), metrics.HeldOn);
        Assert.Equal(2, metrics.People);
        Assert.Equal(100, metrics.TotalSpeakingSeconds);
        Assert.Equal(["P1", "P2"], metrics.Rows.Select(r => r.Pseudonym));
        Assert.Equal(sarah.Id, metrics.Rows[0].PersonId);
        Assert.Equal(2, metrics.Rows[0].Turns);
        Assert.Equal(0.5, metrics.Rows[1].SpeakingShare);
    }

    [Fact]
    public async Task Read_AnotherWorkspacesSessionOrAnUnknownId_IsNull()
    {
        var theirs = await SaveAsync(beta, "2026-10-01", omar);

        Assert.Null(await MetricsCatalog.ReadAsync(database, alpha, theirs, Token));
        Assert.Null(await MetricsCatalog.ReadAsync(database, alpha, Guid.NewGuid(), Token));
    }

    [Fact]
    public async Task PersonSeries_ReturnsTheirSessionsOldestFirstWithEveryonesRows()
    {
        var later = await SaveAsync(alpha, "2026-10-08", sarah, tom);
        var earlier = await SaveAsync(alpha, "2026-10-01", sarah);
        await SaveAsync(alpha, "2026-10-05", tom);
        var outside = await SaveAsync(alpha, "2026-09-01", sarah);

        var series = await MetricsCatalog.PersonSeriesAsync(database, alpha, 1, new DateOnly(2026, 10, 1), null, Token);

        Assert.NotNull(series);
        Assert.Equal(sarah.Id, series.Value.PersonId);
        Assert.Equal([earlier, later], series.Value.Sessions.Select(s => s.Id));
        Assert.Equal(["P1", "P2"], series.Value.Sessions[1].Rows.Select(r => r.Pseudonym));
        Assert.DoesNotContain(outside, series.Value.Sessions.Select(s => s.Id));
    }

    [Fact]
    public async Task Period_ReturnsTheWorkspacesSessionsOldestFirstWithLengthAndRows()
    {
        var later = await SaveAsync(alpha, "2026-10-08", sarah, tom);
        var earlier = await SaveAsync(alpha, "2026-10-01", sarah);
        await SaveAsync(alpha, "2026-10-09", sarah);
        await SaveAsync(beta, "2026-10-05", omar);

        var sessions = await MetricsCatalog.PeriodAsync(database, alpha, new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 8), Token);

        Assert.Equal([earlier, later], sessions.Select(s => s.Id));
        Assert.Equal(120, sessions[1].LengthSeconds);
        Assert.Equal(["P1", "P2"], sessions[1].Rows.Select(r => r.Pseudonym));
    }

    [Fact]
    public async Task AnalyzingAgain_FillsInALengthThatWasNotStored()
    {
        var id = await SaveAsync(alpha, "2026-10-01", sarah);
        await ExecuteAsync("UPDATE session SET length_seconds = NULL WHERE id = $id", ("$id", id.ToString("D")));
        Assert.Null((await MetricsCatalog.ReadAsync(database, alpha, id, Token))!.LengthSeconds);

        Assert.Equal(id, await SaveAsync(alpha, "2026-10-01", sarah));

        Assert.Equal(120, (await MetricsCatalog.ReadAsync(database, alpha, id, Token))!.LengthSeconds);
    }

    [Fact]
    public async Task PersonSeries_UnknownNumberOrAnotherWorkspacesPerson_IsNull()
    {
        await SaveAsync(beta, "2026-10-01", omar);

        Assert.Null(await MetricsCatalog.PersonSeriesAsync(database, alpha, 9, null, null, Token));
        Assert.Null(await MetricsCatalog.PersonSeriesAsync(database, beta, 2, null, null, Token));
    }

    [Fact]
    public async Task Read_AfterAWithdrawal_HasFewerRowsThanPeople()
    {
        var id = await SaveAsync(alpha, "2026-10-01", sarah, tom);
        await ConsentStore.WithdrawAsync(database, alpha, tom,
            new NewConsent(ConsentMethod.Withdrawal, new HashSet<ConsentScope>(), new DateOnly(2026, 10, 2), "coach"), Token);

        var metrics = await MetricsCatalog.ReadAsync(database, alpha, id, Token);

        Assert.NotNull(metrics);
        Assert.Equal(2, metrics.People);
        Assert.Equal(["P1"], metrics.Rows.Select(r => r.Pseudonym));
        Assert.False(metrics.Complete);
    }

    [Fact]
    public async Task Complete_WhenEveryoneCountedIsStillStored()
    {
        var id = await SaveAsync(alpha, "2026-10-01", sarah, tom);

        var metrics = await MetricsCatalog.ReadAsync(database, alpha, id, Token);

        Assert.NotNull(metrics);
        Assert.True(metrics.Complete);
    }

    [Fact]
    public async Task Complete_IsFalse_ForAWithdrawalBeforeMigration0008()
    {
        // 0008 backfilled people with the rows left at upgrade, so the count matches; the totals still hold Tom's
        // words and seconds, which subtraction would reveal.
        var id = await SaveAsync(alpha, "2026-10-01", sarah, tom);
        await ConsentStore.WithdrawAsync(database, alpha, tom,
            new NewConsent(ConsentMethod.Withdrawal, new HashSet<ConsentScope>(), new DateOnly(2026, 10, 2), "coach"), Token);
        await SetPeopleAsync(id, 1);

        var metrics = await MetricsCatalog.ReadAsync(database, alpha, id, Token);

        Assert.NotNull(metrics);
        Assert.Equal(1, metrics.People);
        Assert.Single(metrics.Rows);
        Assert.False(metrics.Complete);
    }

    [Fact]
    public async Task Complete_ForAZeroWordSpeakerWithdrawnBeforeMigration0008_AsNothingOfTheirsRemains()
    {
        // C4/C12 (M6 close): a speaker with no words and no seconds, withdrawn before 0008, leaves the backfilled count
        // and the sums matching. The totals hold nothing of theirs, so subtraction reveals nothing: showing is safe.
        var turnTaking = new TurnTakingResult(
            100, 50,
            [
                new ParticipantTurnTaking("s0", 100, 1.0, 50, 1.0, 3, 0, 0, 1),
                new ParticipantTurnTaking("s1", 0, 0.0, 0, 0.0, 0, 0, 0, 0),
            ],
            []);
        var session = new SessionToStore(
            "sha-zero", "meeting-zero.vtt", new DateOnly(2026, 10, 1), turnTaking,
            new Dictionary<string, Guid> { ["s0"] = sarah.Id, ["s1"] = tom.Id }, new HashSet<string>(), []);
        var id = (await ResultStore.SaveAsync(database, alpha, session, Token)).SessionId;
        await ConsentStore.WithdrawAsync(database, alpha, tom,
            new NewConsent(ConsentMethod.Withdrawal, new HashSet<ConsentScope>(), new DateOnly(2026, 10, 2), "coach"), Token);
        await SetPeopleAsync(id, 1);

        var metrics = await MetricsCatalog.ReadAsync(database, alpha, id, Token);

        Assert.NotNull(metrics);
        Assert.True(metrics.Complete);
    }

    // Stands in for migration 0008's backfill: people set to the rows left at upgrade.
    private Task SetPeopleAsync(Guid session, int people) =>
        ExecuteAsync("UPDATE session SET people = $people WHERE id = $id", ("$people", people), ("$id", session.ToString("D")));

    // Changes one row behind the store's back.
    private async Task ExecuteAsync(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={temp.Path};Pooling=False");
        await connection.OpenAsync(Token);
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        Assert.Equal(1, await command.ExecuteNonQueryAsync(Token));
    }
}
