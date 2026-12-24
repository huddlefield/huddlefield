using System.Text.Json;
using Huddlefield.Core;
using Huddlefield.Store;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;

namespace Huddlefield.Mcp.Tests;

/// <summary>
/// The server skeleton and <c>list_sessions</c> (M6 Step 2, ADR 0013): only the one tool, no names, file names or
/// hashes in any result, and errors that never repeat their input.
/// </summary>
public sealed class ListSessionsTests : IAsyncLifetime
{
    // Easy to spot if anything leaks: the team, the person, the file name and the transcript hash.
    private const string Team = "Falcon Squad";
    private const string PersonName = "Dana Leeworth";
    private const string Source = "dana-leeworth-1on1.vtt";
    private const string Sha = "feedfacecafebeef";

    private static readonly TurnTakingResult TurnTaking = new(
        60, 20, [new ParticipantTurnTaking("s1", 60, 1, 20, 1, 2, 0, 0, 0)], []);

    private readonly string folder = Path.Combine(Path.GetTempPath(), "huddlefield-tests", Guid.NewGuid().ToString("N"));
    private Guid falconSession;
    private Guid otherSession;

    private string DatabasePath => Path.Combine(folder, "huddlefield.db");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await using var database = await StoreDatabase.OpenAsync(DatabasePath, Token);
        falconSession = await SeedAsync(database, Team, PersonName, Source, Sha, new DateOnly(2026, 10, 8));
        otherSession = await SeedAsync(database, "Heron Crew", "Omar Haddad", "heron.vtt", "0123abcd", new DateOnly(2026, 10, 9));
    }

    public ValueTask DisposeAsync()
    {
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }

        return ValueTask.CompletedTask;
    }

    private static async Task<Guid> SeedAsync(StoreDatabase database, string team, string person, string source, string sha, DateOnly heldOn)
    {
        var workspace = await WorkspaceStore.CreateAsync(database, team, Token);
        var stored = await PersonStore.CreateAsync(database, workspace, person, person, Token);
        var actionModes = new LensDefinition("action-modes", "claude-sonnet-5-5", "medium", "p", "{}", LensRequirements.None, "Action modes", ["move"], ConsentScope.Group, 1);
        var session = new SessionToStore(
            sha, source, heldOn, TurnTaking, new Dictionary<string, Guid> { ["s1"] = stored.Id }, new HashSet<string>(),
            [(actionModes, new LensResult("action-modes", LensStatus.Completed, [], 0, 1, null))]);
        return (await ResultStore.SaveAsync(database, workspace, session, Token)).SessionId;
    }

    [Fact]
    public async Task Initialize_NamesTheServerAndOffersOnlyTheReadOnlyTools()
    {
        await using var server = await InProcessServer.StartAsync(DatabasePath, Team, Token);

        Assert.Equal("huddlefield", server.Client.ServerInfo?.Name);
        // M6 Step 5 try-out: without this, models took the user for a team member and sent them to "your coach".
        Assert.Contains("The user is that coach", server.Client.ServerInstructions ?? "", StringComparison.Ordinal);
        Assert.Contains("huddlefield people list", server.Client.ServerInstructions ?? "", StringComparison.Ordinal);
        var tools = await server.Client.ListToolsAsync(cancellationToken: Token);
        Assert.Equal(["list_sessions", "get_session_metrics", "get_findings", "compare_sessions"], tools.Select(t => t.Name));
        foreach (var tool in tools)
        {
            Assert.Contains("When not to use it", tool.Description ?? "", StringComparison.Ordinal);
            Assert.True(tool.ProtocolTool.Annotations?.ReadOnlyHint);
            Assert.DoesNotContain(Team, JsonSerializer.Serialize(tool.ProtocolTool), StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task ListSessions_ReturnsTheTeamsSessionsWithoutNamesFilesOrHashes()
    {
        await using var server = await InProcessServer.StartAsync(DatabasePath, Team, Token);

        var result = await server.Client.CallToolAsync("list_sessions", cancellationToken: Token);

        Assert.NotEqual(true, result.IsError);
        var body = ToolAssert.Body(result);
        var session = Assert.Single(body.GetProperty("sessions").EnumerateArray());
        Assert.Equal(falconSession.ToString("D"), session.GetProperty("id").GetString());
        Assert.Equal("2026-10-08", session.GetProperty("held_on").GetString());
        Assert.Equal(["action-modes"], session.GetProperty("lenses").EnumerateArray().Select(l => l.GetString()));
        Assert.Equal(1, body.GetProperty("total").GetInt32());
        Assert.Equal(0, body.GetProperty("not_shown").GetInt32());
        var raw = ToolAssert.Raw(result);
        foreach (var secret in new[] { Team, "Falcon", PersonName, "Dana", Source, Sha, otherSession.ToString("D"), "Heron", "Omar" })
        {
            Assert.DoesNotContain(secret, raw, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task ListSessions_SameDay_LatestAnalysedFirst_AsGetFindingsOrdersThem()
    {
        Guid later;
        await using (var database = await StoreDatabase.OpenAsync(DatabasePath, Token))
        {
            var falcon = (await WorkspaceStore.FindAsync(database, Team, Token))!;
            var dana = Assert.Single(await PersonStore.ListAsync(database, falcon, Token));
            later = (await ResultStore.SaveAsync(database, falcon, new SessionToStore(
                "0badc0de", "second.vtt", new DateOnly(2026, 10, 8), TurnTaking,
                new Dictionary<string, Guid> { ["s1"] = dana.Id }, new HashSet<string>(), []), Token)).SessionId;
        }

        // Not left to the wall clock: the fixture's meeting was analysed clearly earlier.
        await using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={DatabasePath};Pooling=False"))
        {
            await connection.OpenAsync(Token);
            using var earlier = connection.CreateCommand();
            earlier.CommandText = "UPDATE session SET analyzed_at = '2000-01-01T00:00:00.0000000Z' WHERE id = $id";
            earlier.Parameters.AddWithValue("$id", falconSession.ToString("D"));
            Assert.Equal(1, await earlier.ExecuteNonQueryAsync(Token));
        }

        await using var server = await InProcessServer.StartAsync(DatabasePath, Team, Token);
        var body = ToolAssert.Body(await server.Client.CallToolAsync("list_sessions", cancellationToken: Token));

        Assert.Equal([later.ToString("D"), falconSession.ToString("D")],
            body.GetProperty("sessions").EnumerateArray().Select(s => s.GetProperty("id").GetString()));
    }

    [Theory]
    [InlineData("""{"to":"2026-10-07"}""", 0)]
    [InlineData("""{"from":"2026-10-08","to":"2026-10-08"}""", 1)]
    [InlineData("""{"from":null}""", 1)]
    public async Task ListSessions_FiltersByDate(string arguments, int expected)
    {
        await using var server = await InProcessServer.StartAsync(DatabasePath, Team, Token);

        var result = await server.Client.CallToolAsync("list_sessions", ToolAssert.Arguments(arguments), cancellationToken: Token);

        Assert.NotEqual(true, result.IsError);
        Assert.Equal(expected, ToolAssert.Body(result).GetProperty("sessions").GetArrayLength());
    }

    [Theory]
    [InlineData("""{"from":"2026-13-01"}""", "2026-13-01")]
    [InlineData("""{"from":"10/08/2026"}""", "10/08/2026")]
    [InlineData("""{"to":20261008}""", "20261008")]
    [InlineData("""{"to":"Dana Leeworth"}""", "Dana")]
    [InlineData("""{"from":"2026-10-09","to":"2026-10-01"}""", "2026-10-0")]
    [InlineData("""{"person":"Dana Leeworth"}""", "Dana")]
    [InlineData("""{"person":"P1"}""", "person")]
    public async Task ListSessions_BadArguments_AreInvalidInputWithoutEchoingThem(string arguments, string mustNotAppear)
    {
        await using var server = await InProcessServer.StartAsync(DatabasePath, Team, Token);

        var result = await server.Client.CallToolAsync("list_sessions", ToolAssert.Arguments(arguments), cancellationToken: Token);

        ToolAssert.Error(result, ToolCategory.InvalidInput, retryable: false);
        Assert.DoesNotContain(mustNotAppear, ToolAssert.Raw(result), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task UnknownTool_IsAnInvalidParamsProtocolErrorWithoutEchoingItsName()
    {
        await using var server = await InProcessServer.StartAsync(DatabasePath, Team, Token);

        var ex = await Assert.ThrowsAsync<McpProtocolException>(
            async () => await server.Client.CallToolAsync("export_names_Dana", cancellationToken: Token));

        Assert.Equal(McpErrorCode.InvalidParams, ex.ErrorCode);
        Assert.Contains(HuddlefieldServer.UnknownToolMessage, ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Dana", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task StoreRemovedAfterStart_IsUnavailableWithoutThePath()
    {
        await using var server = await InProcessServer.StartAsync(DatabasePath, Team, Token);
        File.Delete(DatabasePath);

        var result = await server.Client.CallToolAsync("list_sessions", cancellationToken: Token);

        ToolAssert.Error(result, ToolCategory.Unavailable, retryable: false);
        Assert.DoesNotContain(folder, ToolAssert.Raw(result).Replace(@"\\", @"\", StringComparison.Ordinal), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("huddlefield.db", ToolAssert.Raw(result), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task WorkspaceGone_IsUnavailableWithoutTheTeamName()
    {
        await using var server = await InProcessServer.StartAsync(DatabasePath, "Kestrel Unit", Token);

        var result = await server.Client.CallToolAsync("list_sessions", cancellationToken: Token);

        ToolAssert.Error(result, ToolCategory.Unavailable, retryable: false);
        Assert.DoesNotContain("Kestrel", ToolAssert.Raw(result), StringComparison.OrdinalIgnoreCase);
    }
}
