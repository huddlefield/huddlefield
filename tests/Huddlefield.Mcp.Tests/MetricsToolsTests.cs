using System.Globalization;
using Huddlefield.Core;
using Huddlefield.Store;
using Microsoft.Data.Sqlite;

namespace Huddlefield.Mcp.Tests;

/// <summary>
/// <c>get_session_metrics</c> and <c>compare_sessions</c> (M6 Step 3, ADR 0013): pseudonyms and numbers only, consent
/// read on every call, a session withheld whole when anyone in it doesn't allow it, and an unknown pseudonym that
/// looks exactly like one without <c>role_profile</c>.
/// </summary>
public sealed class MetricsToolsTests : IAsyncLifetime
{
    private const string Team = "Falcon Squad";

    // Easy to spot if anything leaks.
    private static readonly string[] Secrets =
        [Team, "Falcon", "Dana", "Leeworth", "Dee", "Ravi", "Kumar", "Heron", "Omar", "standup-dana", "feedface"];

    private readonly string folder = Path.Combine(Path.GetTempPath(), "huddlefield-tests", Guid.NewGuid().ToString("N"));
    private Guid first;
    private Guid second;
    private Guid solo;
    private Guid heron;

    private string DatabasePath => Path.Combine(folder, "huddlefield.db");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await using var database = await StoreDatabase.OpenAsync(DatabasePath, Token);
        var falcon = await WorkspaceStore.CreateAsync(database, Team, Token);
        var dana = await PersonStore.CreateAsync(database, falcon, "Dana Leeworth", "Dee", Token);
        var ravi = await PersonStore.CreateAsync(database, falcon, "Ravi Kumar", "Ravi Kumar", Token);
        await ConsentAsync(database, falcon, dana, ConsentScope.Group, ConsentScope.RoleProfile);
        await ConsentAsync(database, falcon, ravi, ConsentScope.Group);
        first = await SaveAsync(database, falcon, "2026-10-01", (dana, 0.75), (ravi, 0.25));
        second = await SaveAsync(database, falcon, "2026-10-08", (dana, 0.5), (ravi, 0.5));
        solo = await SaveAsync(database, falcon, "2026-10-15", (dana, 1.0));

        var heronTeam = await WorkspaceStore.CreateAsync(database, "Heron Crew", Token);
        var omar = await PersonStore.CreateAsync(database, heronTeam, "Omar Haddad", "Omar Haddad", Token);
        await ConsentAsync(database, heronTeam, omar, ConsentScope.Group, ConsentScope.RoleProfile);
        heron = await SaveAsync(database, heronTeam, "2026-10-02", (omar, 1.0));
    }

    public ValueTask DisposeAsync()
    {
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }

        return ValueTask.CompletedTask;
    }

    private static Task<ConsentRecord> ConsentAsync(StoreDatabase database, Workspace workspace, Person person, params ConsentScope[] scopes) =>
        ConsentStore.AddAsync(database, workspace, person,
            new NewConsent(ConsentMethod.Verbal, scopes.ToHashSet(), new DateOnly(2026, 9, 1), "coach", TemplateVersion: "v2", Statement: "agreed"), Token);

    private static async Task<Guid> SaveAsync(StoreDatabase database, Workspace workspace, string day, params (Person Person, double Share)[] people)
    {
        var turnTaking = new TurnTakingResult(
            100, 200,
            [.. people.Select((p, i) => new ParticipantTurnTaking($"s{i}", 100 * p.Share, p.Share, (int)(200 * p.Share), p.Share, 3 + i, i, 1, 2))],
            []);
        var session = new SessionToStore(
            $"feedface-{workspace.Name}-{day}", $"standup-dana-{day}.vtt", DateOnly.Parse(day, CultureInfo.InvariantCulture), turnTaking,
            people.Select((p, i) => ($"s{i}", p.Person.Id)).ToDictionary(x => x.Item1, x => x.Item2), new HashSet<string>(), []);
        return (await ResultStore.SaveAsync(database, workspace, session, Token)).SessionId;
    }

    private async Task ChangeRaviAsync(Func<StoreDatabase, Workspace, Person, Task> change)
    {
        await using var database = await StoreDatabase.OpenAsync(DatabasePath, Token);
        var falcon = (await WorkspaceStore.FindAsync(database, Team, Token))!;
        var ravi = (await PersonStore.ListAsync(database, falcon, Token)).Single(p => p.Pseudonym == "P2");
        await change(database, falcon, ravi);
    }

    private Task NarrowRaviAsync() =>
        ChangeRaviAsync((database, falcon, ravi) => ConsentAsync(database, falcon, ravi, ConsentScope.RoleProfile));

    private Task WithdrawRaviAsync() =>
        ChangeRaviAsync((database, falcon, ravi) => ConsentStore.WithdrawAsync(database, falcon, ravi,
            new NewConsent(ConsentMethod.Withdrawal, new HashSet<ConsentScope>(), new DateOnly(2026, 10, 20), "coach"), Token));

    private async Task<ModelContextProtocol.Protocol.CallToolResult> CallAsync(string tool, string arguments)
    {
        await using var server = await InProcessServer.StartAsync(DatabasePath, Team, Token);
        return await server.Client.CallToolAsync(tool, ToolAssert.Arguments(arguments), cancellationToken: Token);
    }

    private static void AssertNoSecrets(ModelContextProtocol.Protocol.CallToolResult result)
    {
        var raw = ToolAssert.Raw(result);
        foreach (var secret in Secrets)
        {
            Assert.DoesNotContain(secret, raw, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task SessionMetrics_ReturnsEveryonesNumbersByPseudonymOnly()
    {
        var result = await CallAsync("get_session_metrics", $$"""{"session_id":"{{first:D}}"}""");

        Assert.NotEqual(true, result.IsError);
        var body = ToolAssert.Body(result);
        Assert.Equal(first.ToString("D"), body.GetProperty("session_id").GetString());
        Assert.Equal("2026-10-01", body.GetProperty("held_on").GetString());
        Assert.Equal(2, body.GetProperty("people").GetInt32());
        var people = body.GetProperty("participants").EnumerateArray().ToList();
        Assert.Equal(["P1", "anon-1"], people.Select(p => p.GetProperty("person").GetString()));
        Assert.Equal(0.75, people[0].GetProperty("speaking_share").GetDouble());
        Assert.Equal(4, people[1].GetProperty("turns").GetInt32());
        AssertNoSecrets(result);
    }

    [Fact]
    public async Task SessionMetrics_SomeoneWithoutRoleProfile_NeverAppearsByPseudonym()
    {
        // Ravi (P2) grants group only: his rows in two meetings must not line up into a series compare_sessions refuses.
        var results = new[]
        {
            await CallAsync("get_session_metrics", $$"""{"session_id":"{{first:D}}"}"""),
            await CallAsync("get_session_metrics", $$"""{"session_id":"{{second:D}}"}"""),
        };

        foreach (var result in results)
        {
            Assert.NotEqual(true, result.IsError);
            Assert.DoesNotContain("\"P2\"", ToolAssert.Raw(result), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task SessionMetrics_AnonymousLabels_FollowTheNumbersNotThePseudonyms()
    {
        await using (var database = await StoreDatabase.OpenAsync(DatabasePath, Token))
        {
            var falcon = (await WorkspaceStore.FindAsync(database, Team, Token))!;
            var dana = (await PersonStore.ListAsync(database, falcon, Token)).Single(p => p.Pseudonym == "P1");
            await ConsentAsync(database, falcon, dana, ConsentScope.Group);
        }

        var result = await CallAsync("get_session_metrics", $$"""{"session_id":"{{first:D}}"}""");

        var people = ToolAssert.Body(result).GetProperty("participants").EnumerateArray().ToList();
        Assert.Equal(["anon-1", "anon-2"], people.Select(p => p.GetProperty("person").GetString()));
        Assert.Equal([0.75, 0.25], people.Select(p => p.GetProperty("speaking_share").GetDouble()));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("v1")]
    [InlineData("v02")]
    [InlineData("V2")]
    [InlineData("v2.1")]
    public async Task SessionMetrics_SomeoneOnlyOnAFormBeforeV2_WithholdsTheWholeSession(string? template)
    {
        // Template v2 is the first that says numbers and codes reach the coach's Claude app (M7 Step 0); a record on
        // v1, or a verbal one from before templates were named, grants nothing here, though analyze still honours it.
        await ChangeRaviAsync((database, falcon, ravi) => ConsentStore.AddAsync(database, falcon, ravi,
            new NewConsent(ConsentMethod.Verbal, new HashSet<ConsentScope> { ConsentScope.Group }, new DateOnly(2026, 10, 20), "coach",
                TemplateVersion: template, Statement: "agreed"), Token));

        var result = await CallAsync("get_session_metrics", $$"""{"session_id":"{{first:D}}"}""");

        ToolAssert.Error(result, ToolCategory.Consent, retryable: false);
        Assert.DoesNotContain("0.75", ToolAssert.Raw(result), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SessionMetrics_ServedToAsk_NeedsEveryoneOnFormV4()
    {
        // Everyone is on v2: enough for a Claude app, not for ask, which only form v4 describes (ADR 0020).
        var arguments = new Dictionary<string, object?> { ["session_id"] = first.ToString("D") };
        await using var app = await InProcessServer.StartAsync(DatabasePath, Team, Token);
        await using var ask = await InProcessServer.StartAsync(DatabasePath, Team, Token, firstConsentForm: ConsentFormVersion.FirstCoveringAsk);

        var shown = await app.Client.CallToolAsync("get_session_metrics", arguments, cancellationToken: Token);
        var withheld = await ask.Client.CallToolAsync("get_session_metrics", arguments, cancellationToken: Token);

        Assert.Contains("0.75", ToolAssert.Raw(shown), StringComparison.Ordinal);
        ToolAssert.Error(withheld, ToolCategory.Consent, retryable: false);
        Assert.DoesNotContain("0.75", ToolAssert.Raw(withheld), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SessionMetrics_SomeoneOnALaterForm_IsShown()
    {
        await ChangeRaviAsync((database, falcon, ravi) => ConsentStore.AddAsync(database, falcon, ravi,
            new NewConsent(ConsentMethod.Verbal, new HashSet<ConsentScope> { ConsentScope.Group }, new DateOnly(2026, 10, 20), "coach",
                TemplateVersion: "v10", Statement: "agreed"), Token));

        var result = await CallAsync("get_session_metrics", $$"""{"session_id":"{{first:D}}"}""");

        Assert.Contains("0.75", ToolAssert.Raw(result), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SessionMetrics_SomeoneNarrowedGroupSinceStoring_WithholdsTheWholeSession()
    {
        await NarrowRaviAsync();

        var result = await CallAsync("get_session_metrics", $$"""{"session_id":"{{first:D}}"}""");

        ToolAssert.Error(result, ToolCategory.Consent, retryable: false);
        Assert.DoesNotContain("P1", ToolAssert.Raw(result), StringComparison.Ordinal);
        Assert.DoesNotContain("P2", ToolAssert.Raw(result), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SessionMetrics_SomeoneWithdrewSinceStoring_WithholdsTheWholeSession()
    {
        await WithdrawRaviAsync();

        var result = await CallAsync("get_session_metrics", $$"""{"session_id":"{{first:D}}"}""");

        ToolAssert.Error(result, ToolCategory.Consent, retryable: false);
        Assert.DoesNotContain("0.75", ToolAssert.Raw(result), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SessionMetrics_WithdrawnBeforeMigration0008_IsWithheldThoughTheCountMatches()
    {
        // Migration 0008 backfilled people with the rows left at upgrade, so the head count matches the rows; the
        // totals still include Ravi's words and seconds, which subtraction would reveal.
        await WithdrawRaviAsync();
        await using (var connection = new SqliteConnection($"Data Source={DatabasePath};Pooling=False"))
        {
            await connection.OpenAsync(Token);
            using var command = connection.CreateCommand();
            command.CommandText = "UPDATE session SET people = 1 WHERE id = $id";
            command.Parameters.AddWithValue("$id", first.ToString("D"));
            Assert.Equal(1, await command.ExecuteNonQueryAsync(Token));
        }

        var result = await CallAsync("get_session_metrics", $$"""{"session_id":"{{first:D}}"}""");

        ToolAssert.Error(result, ToolCategory.Consent, retryable: false);
    }

    [Fact]
    public async Task SessionMetrics_AnotherTeamsSessionAndAnUnknownId_LookTheSame()
    {
        var theirs = await CallAsync("get_session_metrics", $$"""{"session_id":"{{heron:D}}"}""");
        var unknown = await CallAsync("get_session_metrics", $$"""{"session_id":"{{Guid.NewGuid():D}}"}""");

        ToolAssert.Error(theirs, ToolCategory.NotFound, retryable: false);
        Assert.Equal(ToolAssert.Body(unknown).GetRawText(), ToolAssert.Body(theirs).GetRawText());
        AssertNoSecrets(theirs);
    }

    [Theory]
    [InlineData("""{}""", "session_id")]
    [InlineData("""{"session_id":"Dana Leeworth"}""", "Dana")]
    [InlineData("""{"session_id":"{00000000-0000-0000-0000-000000000000}"}""", "{0000")]
    [InlineData("""{"session_id":42}""", "42")]
    [InlineData("""{"session_id":"00000000-0000-0000-0000-000000000001","person":"P1"}""", "00000000")]
    public async Task SessionMetrics_BadArguments_AreInvalidInputWithoutEchoingThem(string arguments, string mustNotAppear)
    {
        var result = await CallAsync("get_session_metrics", arguments);

        ToolAssert.Error(result, ToolCategory.InvalidInput, retryable: false);
        if (mustNotAppear != "session_id")
        {
            Assert.DoesNotContain(mustNotAppear, ToolAssert.Raw(result), StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task CompareSessions_ReturnsTheirNumberOldestFirst()
    {
        var result = await CallAsync("compare_sessions", """{"person":"P1","metric":"speaking_share_vs_even"}""");

        Assert.NotEqual(true, result.IsError);
        var body = ToolAssert.Body(result);
        Assert.Equal("P1", body.GetProperty("person").GetString());
        var points = body.GetProperty("points").EnumerateArray().ToList();
        Assert.Equal([first, second, solo], points.Select(p => Guid.Parse(p.GetProperty("session_id").GetString()!)));
        Assert.Equal([1.5, 1.0, 1.0], points.Select(p => p.GetProperty("value").GetDouble()));
        Assert.Equal(0, body.GetProperty("not_shown_consent").GetInt32());
        Assert.Equal(0, body.GetProperty("not_shown_limit").GetInt32());
        AssertNoSecrets(result);
    }

    [Fact]
    public async Task CompareSessions_FiltersByDate()
    {
        var result = await CallAsync("compare_sessions", """{"person":"P1","metric":"turns","from":"2026-10-05","to":"2026-10-10"}""");

        var point = Assert.Single(ToolAssert.Body(result).GetProperty("points").EnumerateArray());
        Assert.Equal(second.ToString("D"), point.GetProperty("session_id").GetString());
        Assert.Equal(3, point.GetProperty("value").GetInt32());
    }

    [Fact]
    public async Task CompareSessions_SessionsSomeoneElseNoLongerAllows_AreLeftOutAndCounted()
    {
        await NarrowRaviAsync();

        var result = await CallAsync("compare_sessions", """{"person":"P1","metric":"speaking_share"}""");

        var body = ToolAssert.Body(result);
        var point = Assert.Single(body.GetProperty("points").EnumerateArray());
        Assert.Equal(solo.ToString("D"), point.GetProperty("session_id").GetString());
        Assert.Equal(2, body.GetProperty("not_shown_consent").GetInt32());
    }

    [Theory]
    [InlineData("P2")]
    [InlineData("P99")]
    public async Task CompareSessions_NoRoleProfileAndUnknownPseudonym_GetTheSameAnswer(string person)
    {
        var result = await CallAsync("compare_sessions", $$"""{"person":"{{person}}","metric":"turns"}""");
        var unknown = await CallAsync("compare_sessions", """{"person":"P7","metric":"turns"}""");

        ToolAssert.Error(result, ToolCategory.NotFound, retryable: false);
        Assert.Equal(ToolAssert.Raw(unknown), ToolAssert.Raw(result));
    }

    [Fact]
    public async Task CompareSessions_AfterAWithdrawal_TheirPseudonymIsNotFound()
    {
        await WithdrawRaviAsync();
        await ChangeRaviAsync((database, falcon, ravi) => ConsentAsync(database, falcon, ravi, ConsentScope.Group));

        // Ravi consented again to group only: still no role_profile, and their earlier rows are gone.
        var result = await CallAsync("compare_sessions", """{"person":"P2","metric":"turns"}""");

        ToolAssert.Error(result, ToolCategory.NotFound, retryable: false);
    }

    [Theory]
    [InlineData("""{"person":"Dana Leeworth","metric":"turns"}""", "Dana")]
    [InlineData("""{"person":"p1","metric":"turns"}""", "p1")]
    [InlineData("""{"person":"P0","metric":"turns"}""", "P0")]
    [InlineData("""{"person":"P01","metric":"turns"}""", "P01")]
    [InlineData("{\"person\":\"P1\\n\",\"metric\":\"turns\"}", "P1\\n")]
    [InlineData("""{"person":"","metric":"turns"}""", "\"\"")]
    [InlineData("""{"person":1,"metric":"turns"}""", "\"1\"")]
    [InlineData("""{"person":"P1","metric":"ravi_share"}""", "ravi")]
    [InlineData("""{"person":"P1"}""", "P1")]
    [InlineData("""{"person":"P1","metric":"turns","team":"Heron Crew"}""", "Heron")]
    [InlineData("""{"person":"P1","metric":"turns","from":"2026-10-09","to":"2026-10-01"}""", "2026-10-0")]
    public async Task CompareSessions_BadArguments_AreInvalidInputWithoutEchoingThem(string arguments, string mustNotAppear)
    {
        var result = await CallAsync("compare_sessions", arguments);

        ToolAssert.Error(result, ToolCategory.InvalidInput, retryable: false);
        Assert.DoesNotContain(mustNotAppear, ToolAssert.Body(result).GetProperty("message").GetString()!, StringComparison.Ordinal);
    }
}
