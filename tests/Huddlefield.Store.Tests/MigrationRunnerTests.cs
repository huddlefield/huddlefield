using Microsoft.Data.Sqlite;

namespace Huddlefield.Store.Tests;

public class MigrationRunnerTests
{
    private static readonly Migration CreateA = new(1, "create_a", "CREATE TABLE a (id INTEGER PRIMARY KEY);");
    private static readonly Migration CreateB = new(
        2, "create_b", "CREATE TABLE b (id INTEGER PRIMARY KEY, a_id INTEGER REFERENCES a (id));");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static async Task<List<long>> AppliedVersionsAsync(StoreDatabase database)
    {
        using var command = database.Connection.CreateCommand();
        command.CommandText = "SELECT version FROM schema_version ORDER BY version";
        var versions = new List<long>();
        using var reader = await command.ExecuteReaderAsync(Token);
        while (await reader.ReadAsync(Token))
        {
            versions.Add(reader.GetInt64(0));
        }

        return versions;
    }

    private static async Task<bool> TableExistsAsync(StoreDatabase database, string table)
    {
        using var command = database.Connection.CreateCommand();
        command.CommandText = "SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = $name";
        command.Parameters.AddWithValue("$name", table);
        return (long)(await command.ExecuteScalarAsync(Token))! == 1;
    }

    private static async Task OpenAndCloseAsync(string path, params Migration[] migrations)
    {
        await using var database = await StoreDatabase.OpenAsync(path, migrations, Token);
    }

    [Fact]
    public async Task EmptyDatabase_GetsEveryMigration()
    {
        using var temp = new TempDatabase();

        await using var database = await StoreDatabase.OpenAsync(temp.Path, [CreateA, CreateB], Token);

        Assert.Equal([1L, 2L], await AppliedVersionsAsync(database));
        Assert.True(await TableExistsAsync(database, "a"));
        Assert.True(await TableExistsAsync(database, "b"));
        Assert.Equal(2, database.SchemaVersion);
    }

    [Fact]
    public async Task DatabaseAtPreviousVersion_Upgrades()
    {
        using var temp = new TempDatabase();
        await OpenAndCloseAsync(temp.Path, CreateA);

        await using var database = await StoreDatabase.OpenAsync(temp.Path, [CreateA, CreateB], Token);

        Assert.Equal([1L, 2L], await AppliedVersionsAsync(database));
        Assert.True(await TableExistsAsync(database, "b"));
    }

    [Fact]
    public async Task CurrentDatabase_AppliesNothingTwice()
    {
        using var temp = new TempDatabase();
        await OpenAndCloseAsync(temp.Path, CreateA, CreateB);

        // Running CREATE TABLE again would throw, so a clean second open proves nothing ran twice.
        await using var database = await StoreDatabase.OpenAsync(temp.Path, [CreateA, CreateB], Token);

        Assert.Equal([1L, 2L], await AppliedVersionsAsync(database));
    }

    [Fact]
    public async Task FailingMigration_RollsBackAndIsNotRecorded()
    {
        using var temp = new TempDatabase();
        var broken = new Migration(2, "broken", "CREATE TABLE half (id INTEGER); THIS IS NOT SQL;");

        await Assert.ThrowsAsync<SqliteException>(() => StoreDatabase.OpenAsync(temp.Path, [CreateA, broken], Token));

        await using var database = await StoreDatabase.OpenAsync(temp.Path, [CreateA], Token);
        Assert.Equal([1L], await AppliedVersionsAsync(database));
        Assert.False(await TableExistsAsync(database, "half"));
    }

    [Fact]
    public async Task NewerDatabase_IsRefused()
    {
        using var temp = new TempDatabase();
        await OpenAndCloseAsync(temp.Path, CreateA, CreateB);

        var ex = await Assert.ThrowsAsync<InvalidDataException>(() => StoreDatabase.OpenAsync(temp.Path, [CreateA], Token));

        Assert.Contains("newer Huddlefield", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ForeignKeys_AreEnforced()
    {
        using var temp = new TempDatabase();
        await using var database = await StoreDatabase.OpenAsync(temp.Path, [CreateA, CreateB], Token);
        using var command = database.Connection.CreateCommand();
        command.CommandText = "INSERT INTO b (id, a_id) VALUES (1, 99)";

        var ex = await Assert.ThrowsAsync<SqliteException>(() => command.ExecuteNonQueryAsync(Token));

        Assert.Contains("FOREIGN KEY", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TwoConnectionsAtOnce_ApplyEachMigrationOnce()
    {
        using var temp = new TempDatabase();
        Migration[] migrations = [CreateA, CreateB];

        var opens = await Task.WhenAll(
            Task.Run(() => StoreDatabase.OpenAsync(temp.Path, migrations, Token), Token),
            Task.Run(() => StoreDatabase.OpenAsync(temp.Path, migrations, Token), Token));

        Assert.Equal([1L, 2L], await AppliedVersionsAsync(opens[0]));
        foreach (var database in opens)
        {
            await database.DisposeAsync();
        }
    }

    [Fact]
    public async Task Open_CreatesTheFolder()
    {
        using var temp = new TempDatabase();

        await OpenAndCloseAsync(temp.Path, CreateA);

        Assert.True(File.Exists(temp.Path));
    }
}
