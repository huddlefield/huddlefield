using System.Globalization;
using System.Text.Json;
using Huddlefield.Core;
using Huddlefield.Store;
using Microsoft.Data.Sqlite;
using ModelContextProtocol.Protocol;

namespace Huddlefield.Mcp.Tests;

/// <summary>
/// <c>get_findings</c> (M6 Step 3b, ADR 0013): codes, pseudonyms and utterance ids only; a finding shown only when
/// everyone it names grants its lens's scope, a pattern only with <c>group</c> and that scope too; a person filter that
/// can't tell unknown from not consenting; per-meeting labels for anyone without <c>role_profile</c>.
/// </summary>
public sealed class FindingsToolTests : IAsyncLifetime
{
    private const string Team = "Falcon Squad";

    private static readonly string[] Secrets =
        [Team, "Falcon", "Dana", "Leeworth", "Ravi", "Kumar", "Lee Park", "Heron", "Omar", "standup-dana", "feedface", "rationale-text"];

    private static readonly LensDefinition ActionModes = Lens("action-modes", ConsentScope.RoleProfile) with { Patterns = ["action-modes.untested_agreement"] };
    private static readonly LensDefinition Replies = Lens("reply-relations", ConsentScope.Pairs) with { Shape = FindingShape.Replies };

    private readonly string folder = Path.Combine(Path.GetTempPath(), "huddlefield-tests", Guid.NewGuid().ToString("N"));
    private Guid first;
    private Guid second;
    private Guid heron;

    private string DatabasePath => Path.Combine(folder, "huddlefield.db");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // P1 Dana: everything. P2 Ravi: no role_profile. P3 Lee: no pairs.
    public async ValueTask InitializeAsync()
    {
        await using var database = await StoreDatabase.OpenAsync(DatabasePath, Token);
        var falcon = await WorkspaceStore.CreateAsync(database, Team, Token);
        var dana = await PersonStore.CreateAsync(database, falcon, "Dana Leeworth", "Dana Leeworth", Token);
        var ravi = await PersonStore.CreateAsync(database, falcon, "Ravi Kumar", "Ravi Kumar", Token);
        var lee = await PersonStore.CreateAsync(database, falcon, "Lee Park", "Lee Park", Token);
        await ConsentAsync(database, falcon, dana, ConsentScope.Group, ConsentScope.RoleProfile, ConsentScope.Pairs);
        await ConsentAsync(database, falcon, ravi, ConsentScope.Group, ConsentScope.Pairs);
        await ConsentAsync(database, falcon, lee, ConsentScope.Group, ConsentScope.RoleProfile);

        first = await SaveAsync(database, falcon, "2026-10-01", [dana, ravi, lee],
            (ActionModes, Result("action-modes", [Act("move", "s0", "u0001"), Act("follow", "s1", "u0002"), Act("oppose", "s2", "u0003")],
                [new DetectedPattern("action-modes.untested_agreement", ["u0001", "u0003"], ["s0", "s2"])])),
            (Replies, Result("reply-relations", [Reply("builds_on", "s1", "s0", "u0002"), Reply("challenges", "s2", "s0", "u0003")], [])));
        second = await SaveAsync(database, falcon, "2026-10-08", [dana, lee],
            (ActionModes, Result("action-modes", [Act("move", "s1", "u0001"), Act("follow", "s0", "u0002")], [])));

        var heronTeam = await WorkspaceStore.CreateAsync(database, "Heron Crew", Token);
        var omar = await PersonStore.CreateAsync(database, heronTeam, "Omar Haddad", "Omar Haddad", Token);
        await ConsentAsync(database, heronTeam, omar, ConsentScope.Group, ConsentScope.RoleProfile);
        heron = await SaveAsync(database, heronTeam, "2026-10-02", [omar], (ActionModes, Result("action-modes", [Act("move", "s0", "u0001")], [])));
    }

    public ValueTask DisposeAsync()
    {
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }

        return ValueTask.CompletedTask;
    }

    private static LensDefinition Lens(string id, ConsentScope scope) =>
        new(id, "claude-sonnet-5-5", "medium", "p", "{}", LensRequirements.None, id, ["move"], scope, 1);

    private static LensFinding Act(string code, string speaker, string utterance) =>
        new(code, [speaker], [utterance], "rationale-text", FindingConfidence.High);

    private static LensFinding Reply(string code, string replier, string target, string utterance) =>
        new(code, [replier, target], [utterance], "rationale-text", FindingConfidence.Medium);

    private static LensResult Result(string lens, LensFinding[] findings, DetectedPattern[] patterns) =>
        new(lens, LensStatus.Completed, findings, 0, 1, null, Patterns: patterns);

    private static Task<ConsentRecord> ConsentAsync(StoreDatabase database, Workspace workspace, Person person, params ConsentScope[] scopes) =>
        ConsentStore.AddAsync(database, workspace, person,
            new NewConsent(ConsentMethod.Verbal, scopes.ToHashSet(), new DateOnly(2026, 9, 1), "coach", TemplateVersion: "v2", Statement: "agreed"), Token);

    // Participant s{i} is people[i]; everyone is in PairsConsented so the store keeps every reply and the server decides.
    private static async Task<Guid> SaveAsync(
        StoreDatabase database, Workspace workspace, string day, Person[] people, params (LensDefinition Lens, LensResult Result)[] lenses)
    {
        var turnTaking = new TurnTakingResult(
            100, 200, [.. people.Select((_, i) => new ParticipantTurnTaking($"s{i}", 10, 0.1, 20, 0.1, 3, 0, 0, 1))], []);
        var ids = people.Select((p, i) => ($"s{i}", p.Id)).ToDictionary(x => x.Item1, x => x.Item2);
        var session = new SessionToStore(
            $"feedface-{workspace.Name}-{day}", $"standup-dana-{day}.vtt", DateOnly.Parse(day, CultureInfo.InvariantCulture), turnTaking,
            ids, ids.Keys.ToHashSet(), lenses);
        return (await ResultStore.SaveAsync(database, workspace, session, Token)).SessionId;
    }

    private async Task ChangeAsync(string pseudonym, params ConsentScope[] scopes)
    {
        await using var database = await StoreDatabase.OpenAsync(DatabasePath, Token);
        var falcon = (await WorkspaceStore.FindAsync(database, Team, Token))!;
        var person = (await PersonStore.ListAsync(database, falcon, Token)).Single(p => p.Pseudonym == pseudonym);
        await ConsentAsync(database, falcon, person, scopes);
    }

    private async Task<CallToolResult> CallAsync(string arguments, IReadOnlyDictionary<string, ConsentScope>? lensScopes = null)
    {
        await using var server = await InProcessServer.StartAsync(DatabasePath, Team, Token, lensScopes);
        return await server.Client.CallToolAsync(GetFindingsTool.Name, ToolAssert.Arguments(arguments), cancellationToken: Token);
    }

    private static void AssertNoSecrets(CallToolResult result)
    {
        var raw = ToolAssert.Raw(result);
        foreach (var secret in Secrets)
        {
            Assert.DoesNotContain(secret, raw, StringComparison.OrdinalIgnoreCase);
        }
    }

    // "lens code participant,participant evidence" per finding, in result order.
    private static string[] Findings(JsonElement session) =>
        [.. session.GetProperty("findings").EnumerateArray().Select(f =>
            $"{f.GetProperty("lens").GetString()} {f.GetProperty("code").GetString()} "
            + string.Join(',', f.GetProperty("participants").EnumerateArray().Select(p => p.GetString()))
            + " " + string.Join(',', f.GetProperty("evidence").EnumerateArray().Select(e => e.GetString())))];

    private static string[] Patterns(JsonElement session) =>
        [.. session.GetProperty("patterns").EnumerateArray().Select(p =>
            $"{p.GetProperty("detector").GetString()} "
            + string.Join(',', p.GetProperty("participants").EnumerateArray().Select(q => q.GetString()))
            + " " + string.Join(',', p.GetProperty("utterances").EnumerateArray().Select(u => u.GetString())))];

    private static string[] SessionIds(JsonElement body) =>
        [.. body.GetProperty("sessions").EnumerateArray().Select(s => s.GetProperty("session_id").GetString()!)];

    [Fact]
    public async Task OneSession_ReturnsCodesPseudonymsAndIdsOnly()
    {
        var result = await CallAsync($$"""{"session_id":"{{first}}"}""");

        Assert.False(result.IsError);
        AssertNoSecrets(result);
        var body = ToolAssert.Body(result);
        var session = Assert.Single(body.GetProperty("sessions").EnumerateArray());
        Assert.Equal("2026-10-01", session.GetProperty("held_on").GetString());
        // Ravi's follow needs role_profile, which he doesn't grant; Lee's challenge needs pairs, which Lee doesn't grant.
        Assert.Equal(["action-modes move P1 u0001", "action-modes oppose P3 u0003", "reply-relations builds_on anon-1,P1 u0002"], Findings(session));
        Assert.Equal(["action-modes.untested_agreement P1,P3 u0001,u0003"], Patterns(session));
        Assert.Equal(2, body.GetProperty("not_shown_consent").GetInt32());
        Assert.Equal(0, body.GetProperty("not_shown_limit").GetInt32());
        Assert.False(body.TryGetProperty("person", out _));
        Assert.Equal("high", session.GetProperty("findings")[0].GetProperty("confidence").GetString());
    }

    // Ravi (P2) lacks role_profile, Lee (P3) lacks pairs. Both the scope a run was stored under and the lens's current
    // one are needed (M7 Step 0), so a lens.json change either way never widens what is shown; a run stored before
    // migration 0009 (NULL) is checked on the current scope alone.
    [Theory]
    [InlineData("role_profile", ConsentScope.RoleProfile, "action-modes move P1 u0001|action-modes oppose P3 u0003", true)]
    [InlineData("pairs", ConsentScope.RoleProfile, "action-modes move P1 u0001", false)] // stored narrower: Lee's oppose and pattern go
    [InlineData("role_profile", ConsentScope.Group, "action-modes move P1 u0001|action-modes oppose P3 u0003", true)] // lens widened: Ravi stays out
    [InlineData(null, ConsentScope.Group, "action-modes move P1 u0001|action-modes follow anon-1 u0002|action-modes oppose P3 u0003", true)]
    public async Task AFinding_NeedsTheScopeItsRunWasStoredUnder_AndTheLenssCurrentOne(
        string? stored, ConsentScope current, string expected, bool patternShown)
    {
        await using (var connection = new SqliteConnection($"Data Source={DatabasePath};Pooling=False"))
        {
            await connection.OpenAsync(Token);
            using var command = connection.CreateCommand();
            command.CommandText = "UPDATE lens_run SET consent_scope = $scope WHERE lens_id = 'action-modes'";
            command.Parameters.AddWithValue("$scope", (object?)stored ?? DBNull.Value);
            await command.ExecuteNonQueryAsync(Token);
        }

        var result = await CallAsync($$"""{"session_id":"{{first}}","lens":"action-modes"}""",
            new Dictionary<string, ConsentScope> { ["action-modes"] = current, ["reply-relations"] = ConsentScope.Pairs });

        var session = ToolAssert.Body(result).GetProperty("sessions")[0];
        Assert.Equal(expected.Split('|'), Findings(session));
        Assert.Equal(patternShown, Patterns(session).Length == 1);
        AssertNoSecrets(result);
    }

    [Fact]
    public async Task NullOptionalArguments_CountAsAbsent()
    {
        var result = await CallAsync($$"""{"session_id":"{{first}}","person":null,"lens":null,"from":null,"to":null}""");

        Assert.False(result.IsError);
        Assert.Equal(3, Findings(ToolAssert.Body(result).GetProperty("sessions")[0]).Length);
    }

    [Fact]
    public async Task SomeoneWithoutRoleProfile_NeverAppearsByPseudonym()
    {
        var result = await CallAsync($$"""{"session_id":"{{first}}","lens":"reply-relations"}""");

        Assert.DoesNotContain("\"P2\"", ToolAssert.Raw(result), StringComparison.Ordinal);
        Assert.Contains("anon-1", ToolAssert.Raw(result), StringComparison.Ordinal);
    }

    [Fact]
    public async Task LensFilter_ReturnsOnlyThatLens()
    {
        var session = ToolAssert.Body(await CallAsync($$"""{"session_id":"{{first}}","lens":"action-modes"}""")).GetProperty("sessions")[0];

        Assert.Equal(["action-modes move P1 u0001", "action-modes oppose P3 u0003"], Findings(session));
        Assert.Single(Patterns(session));
    }

    [Fact]
    public async Task PersonFilter_ReturnsTheirFindingsNewestFirst()
    {
        var body = ToolAssert.Body(await CallAsync("""{"person":"P1"}"""));

        Assert.Equal("P1", body.GetProperty("person").GetString());
        Assert.Equal([second.ToString("D"), first.ToString("D")], SessionIds(body));
        Assert.Equal(["action-modes follow P1 u0002"], Findings(body.GetProperty("sessions")[0]));
        Assert.Equal(["action-modes move P1 u0001", "reply-relations builds_on anon-1,P1 u0002"], Findings(body.GetProperty("sessions")[1]));
        // Lee's challenge names P1 but Lee doesn't grant pairs.
        Assert.Equal(1, body.GetProperty("not_shown_consent").GetInt32());
    }

    [Fact]
    public async Task PersonFilter_ByDate()
    {
        var body = ToolAssert.Body(await CallAsync("""{"person":"P1","from":"2026-10-02","to":"2026-10-31"}"""));

        Assert.Equal([second.ToString("D")], SessionIds(body));
    }

    [Theory]
    [InlineData("P2")]
    [InlineData("P9")]
    public async Task PersonFilter_NoRoleProfileAndUnknownPseudonym_GetTheSameAnswer(string person)
    {
        var result = await CallAsync($$"""{"person":"{{person}}","session_id":"{{first}}"}""");

        ToolAssert.Error(result, "not_found", retryable: false);
        Assert.Equal(GetFindingsTool.PersonNotFoundMessage, ToolAssert.Body(result).GetProperty("message").GetString());
    }

    [Fact]
    public async Task AnotherTeamsSessionAndAnUnknownId_LookTheSame()
    {
        var other = await CallAsync($$"""{"session_id":"{{heron}}"}""");
        var unknown = await CallAsync($$"""{"session_id":"{{Guid.NewGuid()}}"}""");

        ToolAssert.Error(other, "not_found", retryable: false);
        Assert.Equal(ToolAssert.Raw(unknown), ToolAssert.Raw(other));
    }

    [Fact]
    public async Task ScopeNarrowedSinceStoring_HidesTheirFindingsAndPatterns()
    {
        await ChangeAsync("P3", ConsentScope.Group);

        var body = ToolAssert.Body(await CallAsync($$"""{"session_id":"{{first}}"}"""));
        var session = body.GetProperty("sessions")[0];

        Assert.Equal(["action-modes move P1 u0001", "reply-relations builds_on anon-1,P1 u0002"], Findings(session));
        // The pattern names Lee, who still grants group but no longer the lens's role_profile.
        Assert.Empty(Patterns(session));
        Assert.Equal(4, body.GetProperty("not_shown_consent").GetInt32());
    }

    [Fact]
    public async Task GroupNarrowedSinceStoring_HidesPatternsNamingThem()
    {
        await ChangeAsync("P3", ConsentScope.RoleProfile);

        var session = ToolAssert.Body(await CallAsync($$"""{"session_id":"{{first}}","lens":"action-modes"}""")).GetProperty("sessions")[0];

        Assert.Equal(["action-modes move P1 u0001", "action-modes oppose P3 u0003"], Findings(session));
        Assert.Empty(Patterns(session));
    }

    [Fact]
    public async Task LensTheServerCouldNotRead_IsWithheld()
    {
        var onlyActionModes = new Dictionary<string, ConsentScope>(StringComparer.Ordinal) { ["action-modes"] = ConsentScope.RoleProfile };

        var body = ToolAssert.Body(await CallAsync($$"""{"session_id":"{{first}}"}""", onlyActionModes));

        Assert.DoesNotContain("reply-relations", Findings(body.GetProperty("sessions")[0]).Select(f => f.Split(' ')[0]));
        Assert.Equal(3, body.GetProperty("not_shown_consent").GetInt32());
    }

    [Fact]
    public async Task OverTheLimit_KeepsTheNewestAndCountsTheRest()
    {
        Guid newest;
        await using (var database = await StoreDatabase.OpenAsync(DatabasePath, Token))
        {
            var falcon = (await WorkspaceStore.FindAsync(database, Team, Token))!;
            var dana = (await PersonStore.ListAsync(database, falcon, Token)).Single(p => p.Pseudonym == "P1");
            var many = Enumerable.Range(1, GetFindingsTool.MaxItems - 1)
                .Select(i => Act("move", "s0", "u" + i.ToString("D4", CultureInfo.InvariantCulture))).ToArray();
            newest = await SaveAsync(database, falcon, "2026-10-20", [dana], (ActionModes, Result("action-modes", many, [])));
        }

        var body = ToolAssert.Body(await CallAsync("""{"person":"P1"}"""));

        Assert.Equal([newest.ToString("D"), second.ToString("D")], SessionIds(body));
        Assert.Equal(GetFindingsTool.MaxItems - 1, Findings(body.GetProperty("sessions")[0]).Length);
        Assert.Single(Findings(body.GetProperty("sessions")[1]));
        // The oldest meeting's two findings and its pattern about P1.
        Assert.Equal(3, body.GetProperty("not_shown_limit").GetInt32());
    }

    [Theory]
    [InlineData("""{}""", "")]
    [InlineData("""{"person":"Dana Leeworth"}""", "Dana")]
    [InlineData("""{"session_id":"standup-dana"}""", "standup-dana")]
    [InlineData("""{"person":"P1","lens":"Ravi-lens"}""", "Ravi")]
    [InlineData("""{"person":"P1","team":"Heron"}""", "Heron")]
    [InlineData("""{"person":"P1","from":"2026-10-09","to":"2026-10-01"}""", "2026-10-09")]
    public async Task BadArguments_AreInvalidInputWithoutEchoingThem(string arguments, string mustNotAppear)
    {
        var result = await CallAsync(arguments);

        ToolAssert.Error(result, "invalid_input", retryable: false);
        if (mustNotAppear.Length > 0)
        {
            Assert.DoesNotContain(mustNotAppear, ToolAssert.Raw(result), StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task AnonymousLabels_FollowEachPersonsEarliestUtterance()
    {
        Guid id;
        await using (var database = await StoreDatabase.OpenAsync(DatabasePath, Token))
        {
            var falcon = (await WorkspaceStore.FindAsync(database, Team, Token))!;
            var people = await PersonStore.ListAsync(database, falcon, Token);
            var kai = await PersonStore.CreateAsync(database, falcon, "Kai Moreno", "Kai Moreno", Token);
            await ConsentAsync(database, falcon, kai, ConsentScope.Group, ConsentScope.Pairs);
            // A reply's evidence is the reply, then the earlier utterance it answers: Kai is named at u0003, Ravi at u0004.
            id = await SaveAsync(database, falcon, "2026-10-22", [people.Single(p => p.Pseudonym == "P1"), people.Single(p => p.Pseudonym == "P2"), kai],
                (Replies, Result("reply-relations", [
                    new LensFinding("builds_on", ["s2", "s0"], ["u0010", "u0003"], "rationale-text", FindingConfidence.High),
                    new LensFinding("builds_on", ["s1", "s0"], ["u0005", "u0004"], "rationale-text", FindingConfidence.High)], [])));
        }

        var session = ToolAssert.Body(await CallAsync($$"""{"session_id":"{{id}}"}""")).GetProperty("sessions")[0];

        Assert.Equal(["reply-relations builds_on anon-2,P1 u0005,u0004", "reply-relations builds_on anon-1,P1 u0010,u0003"], Findings(session));
    }

    [Fact]
    public void ShippedLenses_MatchTheLensFiles()
    {
        var files = Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "lenses"), "lens.json", SearchOption.AllDirectories)
            .Select(f => JsonDocument.Parse(File.ReadAllText(f)).RootElement)
            .ToDictionary(
                l => l.GetProperty("id").GetString()!,
                l => Enum.Parse<ConsentScope>(l.GetProperty("consent_scope").GetString()!.Replace("_", "", StringComparison.Ordinal), ignoreCase: true),
                StringComparer.Ordinal);

        Assert.Equal(files.OrderBy(f => f.Key, StringComparer.Ordinal), InProcessServer.ShippedLenses.OrderBy(f => f.Key, StringComparer.Ordinal));
    }

    [Fact]
    public async Task ToolsList_OffersGetFindingsWithTheKnownLenses()
    {
        await using var server = await InProcessServer.StartAsync(DatabasePath, Team, Token);
        var tool = Assert.Single(await server.Client.ListToolsAsync(cancellationToken: Token), t => t.Name == GetFindingsTool.Name);

        var lenses = tool.ProtocolTool.InputSchema.GetProperty("properties").GetProperty("lens").GetProperty("enum");
        Assert.Equal(["action-modes", "interaction-field", "reply-relations"], lenses.EnumerateArray().Select(l => l.GetString()));
        Assert.True(tool.ProtocolTool.Annotations?.ReadOnlyHint);
    }
}
