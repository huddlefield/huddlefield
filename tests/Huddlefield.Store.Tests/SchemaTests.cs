using Microsoft.Data.Sqlite;

namespace Huddlefield.Store.Tests;

/// <summary>
/// The embedded migrations as shipped: the tables they create and the rules the database enforces.
/// </summary>
public class SchemaTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static TheoryData<string, string[]> ExpectedColumns => new()
    {
        { "workspace", ["id", "name", "next_pseudonym", "created_at"] },
        { "person", ["id", "workspace_id", "display_name", "pseudonym_number", "org_position", "created_at"] },
        { "person_alias", ["id", "workspace_id", "person_id", "raw_label", "source", "created_at"] },
        {
            "consent",
            ["id", "workspace_id", "person_id", "method", "given_on", "recorded_at", "recorded_by", "template_version", "file_sha256", "file_name", "statement"]
        },
        { "consent_scope", ["consent_id", "scope"] },
        {
            "session",
            ["id", "workspace_id", "transcript_sha256", "source", "held_on", "analyzed_at", "total_speaking_seconds", "total_words", "people", "length_seconds"]
        },
        {
            "person_session",
            ["session_id", "workspace_id", "person_id", "speaking_seconds", "speaking_share", "words", "word_share", "turns", "interruptions_given", "interruptions_received", "questions"]
        },
        { "pair_session", ["session_id", "workspace_id", "from_person_id", "to_person_id", "interruptions"] },
        {
            "lens_run",
            ["session_id", "lens_id", "lens_version", "model", "status", "attempts", "dropped_findings", "dropped_for_wording", "input_tokens", "cache_read_tokens", "cache_write_tokens", "output_tokens", "ran_at", "answered_model", "patterns_complete", "consent_scope"]
        },
        { "finding", ["id", "session_id", "lens_id", "code", "confidence", "evidence"] },
        { "finding_participant", ["finding_id", "workspace_id", "person_id", "participant_index"] },
        { "detected_pattern", ["id", "session_id", "lens_id", "detector", "utterances"] },
        { "detected_pattern_participant", ["pattern_id", "workspace_id", "person_id", "participant_index"] },
        {
            "suggestion",
            ["id", "session_id", "workspace_id", "person_id", "entry_id", "entry_version", "remedies", "evidence", "selection_version", "model", "answered_model", "status", "created_at", "pattern_lenses"]
        },
        { "suggestion_participant", ["suggestion_id", "workspace_id", "person_id"] },
    };

    private static async Task<List<string>> ColumnsAsync(StoreDatabase database, string table)
    {
        using var command = database.Connection.CreateCommand();
        command.CommandText = "SELECT name FROM pragma_table_info($table) ORDER BY cid";
        command.Parameters.AddWithValue("$table", table);
        var columns = new List<string>();
        using var reader = await command.ExecuteReaderAsync(Token);
        while (await reader.ReadAsync(Token))
        {
            columns.Add(reader.GetString(0));
        }

        return columns;
    }

    private static async Task ExecuteAsync(StoreDatabase database, string sql)
    {
        using var command = database.Connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(Token);
    }

    private static async Task<long> CountAsync(StoreDatabase database, string countQuery)
    {
        using var command = database.Connection.CreateCommand();
        command.CommandText = countQuery;
        return (long)(await command.ExecuteScalarAsync(Token))!;
    }

    private static async Task SeedAsync(StoreDatabase database) => await ExecuteAsync(database, """
        INSERT INTO workspace (id, name, created_at) VALUES ('w1', 'Alpha', 't'), ('w2', 'Beta', 't');
        INSERT INTO person (id, workspace_id, display_name, pseudonym_number, created_at)
            VALUES ('p1', 'w1', 'Sarah Chen', 1, 't'), ('p2', 'w2', 'Tom Ruiz', 1, 't');
        INSERT INTO person_alias (id, workspace_id, person_id, raw_label, source, created_at)
            VALUES ('a1', 'w1', 'p1', 'Sarah Chen', 'transcript', 't');
        """);

    [Theory]
    [MemberData(nameof(ExpectedColumns))]
    public async Task EmptyDatabase_GetsTheTablesAndColumns(string table, string[] columns)
    {
        using var temp = new TempDatabase();

        await using var database = await StoreDatabase.OpenAsync(temp.Path, Token);

        Assert.Equal(columns, await ColumnsAsync(database, table));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    public async Task DatabaseAtAnEarlierVersion_UpgradesAndKeepsItsData(int version)
    {
        using var temp = new TempDatabase();
        await using (var old = await StoreDatabase.OpenAsync(temp.Path, [.. EmbeddedMigrations.Load().Take(version)], Token))
        {
            if (version >= 1)
            {
                await SeedAsync(old);
            }
        }

        await using var database = await StoreDatabase.OpenAsync(temp.Path, Token);

        Assert.Equal(EmbeddedMigrations.Load().Count, database.SchemaVersion);
        Assert.NotEmpty(await ColumnsAsync(database, "detected_pattern_participant"));
        Assert.NotEmpty(await ColumnsAsync(database, "suggestion_participant"));
        Assert.Contains("people", await ColumnsAsync(database, "session"));
        Assert.Contains("length_seconds", await ColumnsAsync(database, "session"));
        Assert.Contains("pattern_lenses", await ColumnsAsync(database, "suggestion"));
        Assert.Contains("consent_scope", await ColumnsAsync(database, "lens_run"));
        Assert.Equal(version >= 1 ? 2 : 0, await CountAsync(database, "SELECT COUNT(*) FROM workspace"));
    }

    [Fact]
    public async Task CurrentDatabase_OpensAgainWithoutReapplying()
    {
        using var temp = new TempDatabase();
        await using (var first = await StoreDatabase.OpenAsync(temp.Path, Token))
        {
            await SeedAsync(first);
        }

        await using var database = await StoreDatabase.OpenAsync(temp.Path, Token);

        Assert.Equal(EmbeddedMigrations.Load().Count, database.SchemaVersion);
        Assert.Equal(2, await CountAsync(database, "SELECT COUNT(*) FROM workspace"));
    }

    [Fact]
    public async Task WorkspaceName_IsUniqueIgnoringCase()
    {
        using var temp = new TempDatabase();
        await using var database = await StoreDatabase.OpenAsync(temp.Path, Token);
        await SeedAsync(database);

        var ex = await Assert.ThrowsAsync<SqliteException>(
            () => ExecuteAsync(database, "INSERT INTO workspace (id, name, created_at) VALUES ('w3', 'ALPHA', 't')"));

        Assert.Contains("UNIQUE", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NextPseudonym_StartsAtOne()
    {
        using var temp = new TempDatabase();
        await using var database = await StoreDatabase.OpenAsync(temp.Path, Token);
        await SeedAsync(database);
        using var command = database.Connection.CreateCommand();
        command.CommandText = "SELECT next_pseudonym FROM workspace WHERE id = 'w1'";

        Assert.Equal(1L, await command.ExecuteScalarAsync(Token));
    }

    [Theory]
    [InlineData("INSERT INTO person (id, workspace_id, display_name, pseudonym_number, created_at) VALUES ('p3', 'w1', 'Other', 1, 't')")]
    [InlineData("INSERT INTO person_alias (id, workspace_id, person_id, raw_label, source, created_at) VALUES ('a2', 'w1', 'p1', 'Sarah Chen', 'coach', 't')")]
    public async Task Duplicates_WithinAWorkspace_AreRejected(string sql)
    {
        using var temp = new TempDatabase();
        await using var database = await StoreDatabase.OpenAsync(temp.Path, Token);
        await SeedAsync(database);

        var ex = await Assert.ThrowsAsync<SqliteException>(() => ExecuteAsync(database, sql));

        Assert.Contains("UNIQUE", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SameLabel_InAnotherWorkspace_IsAllowed()
    {
        using var temp = new TempDatabase();
        await using var database = await StoreDatabase.OpenAsync(temp.Path, Token);
        await SeedAsync(database);

        await ExecuteAsync(database,
            "INSERT INTO person_alias (id, workspace_id, person_id, raw_label, source, created_at) VALUES ('a2', 'w2', 'p2', 'Sarah Chen', 'coach', 't')");

        Assert.Equal(2, await CountAsync(database, "SELECT COUNT(*) FROM person_alias"));
    }

    [Theory]
    // The alias names a person from another workspace.
    [InlineData("INSERT INTO person_alias (id, workspace_id, person_id, raw_label, source, created_at) VALUES ('a2', 'w1', 'p2', 'Tom', 'coach', 't')", "FOREIGN KEY")]
    [InlineData("INSERT INTO person_alias (id, workspace_id, person_id, raw_label, source, created_at) VALUES ('a2', 'w1', 'p1', 'S. Chen', 'model', 't')", "CHECK")]
    [InlineData("INSERT INTO person (id, workspace_id, display_name, pseudonym_number, created_at) VALUES ('p3', 'w1', 'Other', 0, 't')", "CHECK")]
    [InlineData("INSERT INTO person (id, workspace_id, display_name, pseudonym_number, created_at) VALUES ('p3', 'nope', 'Other', 2, 't')", "FOREIGN KEY")]
    public async Task InvalidRows_AreRejected(string sql, string constraint)
    {
        using var temp = new TempDatabase();
        await using var database = await StoreDatabase.OpenAsync(temp.Path, Token);
        await SeedAsync(database);

        var ex = await Assert.ThrowsAsync<SqliteException>(() => ExecuteAsync(database, sql));

        Assert.Contains(constraint, ex.Message, StringComparison.Ordinal);
    }

    private const string InsertConsent =
        "INSERT INTO consent (id, workspace_id, person_id, method, given_on, recorded_at, recorded_by, template_version, file_sha256, file_name, statement) VALUES ";

    [Theory]
    [InlineData("('c1', 'w1', 'p1', 'signed_form', '2026-10-21', 't', 'coach', 'v1', 'abc', 'signed.pdf', NULL)")]
    [InlineData("('c1', 'w1', 'p1', 'verbal', '2026-10-21', 't', 'coach', NULL, NULL, NULL, 'Yes, fine by me.')")]
    [InlineData("('c1', 'w1', 'p1', 'withdrawal', '2026-10-21', 't', 'coach', NULL, NULL, NULL, NULL)")]
    [InlineData("('c1', 'w1', 'p1', 'coach_attested', '2026-10-21', 't', 'coach', NULL, NULL, NULL, 'Coaching agreement, 2026-09-30')")]
    public async Task ValidConsent_IsAccepted(string values)
    {
        using var temp = new TempDatabase();
        await using var database = await StoreDatabase.OpenAsync(temp.Path, Token);
        await SeedAsync(database);

        await ExecuteAsync(database, InsertConsent + values);

        Assert.Equal(1, await CountAsync(database, "SELECT COUNT(*) FROM consent"));
    }

    [Theory]
    // A signed form needs its template, hash and file name; verbal consent needs what was said.
    [InlineData("('c1', 'w1', 'p1', 'signed_form', '2026-10-21', 't', 'coach', 'v1', NULL, 'signed.pdf', NULL)", "CHECK")]
    [InlineData("('c1', 'w1', 'p1', 'verbal', '2026-10-21', 't', 'coach', NULL, NULL, NULL, NULL)", "CHECK")]
    [InlineData("('c1', 'w1', 'p1', 'emailed', '2026-10-21', 't', 'coach', NULL, NULL, NULL, NULL)", "CHECK")]
    // The person belongs to another workspace.
    [InlineData("('c1', 'w1', 'p2', 'withdrawal', '2026-10-21', 't', 'coach', NULL, NULL, NULL, NULL)", "FOREIGN KEY")]
    public async Task InvalidConsent_IsRejected(string values, string constraint)
    {
        using var temp = new TempDatabase();
        await using var database = await StoreDatabase.OpenAsync(temp.Path, Token);
        await SeedAsync(database);

        var ex = await Assert.ThrowsAsync<SqliteException>(() => ExecuteAsync(database, InsertConsent + values));

        Assert.Contains(constraint, ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("'role_profile'", null)]
    [InlineData("'share_totals'", null)]
    [InlineData("'personality'", "CHECK")]
    [InlineData("'nope'", "CHECK")]
    public async Task ConsentScope_AcceptsOnlyTheSixScopes(string scope, string? constraint)
    {
        using var temp = new TempDatabase();
        await using var database = await StoreDatabase.OpenAsync(temp.Path, Token);
        await SeedAsync(database);
        await ExecuteAsync(database, InsertConsent + "('c1', 'w1', 'p1', 'verbal', '2026-10-21', 't', 'coach', NULL, NULL, NULL, 'Yes.')");
        var insert = $"INSERT INTO consent_scope (consent_id, scope) VALUES ('c1', {scope})";

        if (constraint is null)
        {
            await ExecuteAsync(database, insert);
            Assert.Equal(1, await CountAsync(database, "SELECT COUNT(*) FROM consent_scope"));
        }
        else
        {
            var ex = await Assert.ThrowsAsync<SqliteException>(() => ExecuteAsync(database, insert));
            Assert.Contains(constraint, ex.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task ConsentScopesStoredBeforeShareTotals_AreKeptAndGrantNothingNew()
    {
        using var temp = new TempDatabase();
        await using (var old = await StoreDatabase.OpenAsync(temp.Path, [.. EmbeddedMigrations.Load().Take(10)], Token))
        {
            await SeedAsync(old);
            await ExecuteAsync(old, InsertConsent + "('c1', 'w1', 'p1', 'verbal', '2026-10-21', 't', 'coach', NULL, NULL, NULL, 'Yes.')");
            await ExecuteAsync(old, "INSERT INTO consent_scope (consent_id, scope) VALUES ('c1', 'group'), ('c1', 'pairs')");
        }

        await using var database = await StoreDatabase.OpenAsync(temp.Path, Token);

        Assert.Equal(2, await CountAsync(database, "SELECT COUNT(*) FROM consent_scope WHERE consent_id = 'c1' AND scope IN ('group', 'pairs')"));
        Assert.Equal(2, await CountAsync(database, "SELECT COUNT(*) FROM consent_scope"));
        await ExecuteAsync(database, "DELETE FROM consent WHERE id = 'c1'");
        Assert.Equal(0, await CountAsync(database, "SELECT COUNT(*) FROM consent_scope"));
    }

    [Fact]
    public async Task SessionsStoredBeforeLengths_AreKeptWithAnUnknownLength()
    {
        using var temp = new TempDatabase();
        await using (var old = await StoreDatabase.OpenAsync(temp.Path, [.. EmbeddedMigrations.Load().Take(11)], Token))
        {
            await SeedSessionAsync(old);
        }

        await using var database = await StoreDatabase.OpenAsync(temp.Path, Token);

        Assert.Equal(1, await CountAsync(database, "SELECT COUNT(*) FROM session WHERE id = 's1' AND total_words = 40 AND length_seconds IS NULL"));
        Assert.Equal(2, await CountAsync(database, "SELECT COUNT(*) FROM person_session"));
    }

    [Fact]
    public async Task DeletingAPerson_DeletesTheirConsentAndScopes()
    {
        using var temp = new TempDatabase();
        await using var database = await StoreDatabase.OpenAsync(temp.Path, Token);
        await SeedAsync(database);
        await ExecuteAsync(database, InsertConsent + "('c1', 'w1', 'p1', 'verbal', '2026-10-21', 't', 'coach', NULL, NULL, NULL, 'Yes.')");
        await ExecuteAsync(database, "INSERT INTO consent_scope (consent_id, scope) VALUES ('c1', 'group')");

        await ExecuteAsync(database, "DELETE FROM person WHERE id = 'p1'");

        Assert.Equal(0, await CountAsync(database, "SELECT COUNT(*) FROM consent"));
        Assert.Equal(0, await CountAsync(database, "SELECT COUNT(*) FROM consent_scope"));
    }

    private const string InsertSession =
        "INSERT INTO session (id, workspace_id, transcript_sha256, source, held_on, analyzed_at, total_speaking_seconds, total_words) VALUES ";

    private static async Task SeedSessionAsync(StoreDatabase database)
    {
        await SeedAsync(database);
        await ExecuteAsync(database, """
            INSERT INTO person (id, workspace_id, display_name, pseudonym_number, created_at) VALUES ('p3', 'w1', 'Tom Ruiz', 2, 't');
            INSERT INTO session (id, workspace_id, transcript_sha256, source, held_on, analyzed_at, total_speaking_seconds, total_words)
                VALUES ('s1', 'w1', 'abc', 'team-sync.vtt', '2026-10-22', 't', 90, 40);
            INSERT INTO person_session (session_id, workspace_id, person_id, speaking_seconds, speaking_share, words, word_share, turns, interruptions_given, interruptions_received, questions)
                VALUES ('s1', 'w1', 'p1', 60, 0.66, 30, 0.75, 3, 1, 0, 1), ('s1', 'w1', 'p3', 30, 0.33, 10, 0.25, 2, 0, 1, 0);
            INSERT INTO pair_session (session_id, workspace_id, from_person_id, to_person_id, interruptions) VALUES ('s1', 'w1', 'p1', 'p3', 1);
            INSERT INTO lens_run (session_id, lens_id, lens_version, model, status, attempts, dropped_findings, dropped_for_wording, input_tokens, cache_read_tokens, cache_write_tokens, output_tokens, ran_at)
                VALUES ('s1', 'action-modes', 2, 'claude-sonnet-5-5', 'completed', 1, 0, 0, 100, 0, 0, 50, 't');
            INSERT INTO finding (id, session_id, lens_id, code, confidence, evidence) VALUES ('f1', 's1', 'action-modes', 'move', 'high', 'u0001');
            INSERT INTO finding_participant (finding_id, workspace_id, person_id) VALUES ('f1', 'w1', 'p1');
            """);
    }

    private static async Task SeedPatternAsync(StoreDatabase database)
    {
        await SeedSessionAsync(database);
        await ExecuteAsync(database, """
            INSERT INTO detected_pattern (id, session_id, lens_id, detector, utterances) VALUES ('d1', 's1', 'action-modes', 'action-modes.untested_agreement', 'u0001 u0002');
            INSERT INTO detected_pattern_participant (pattern_id, workspace_id, person_id, participant_index) VALUES ('d1', 'w1', 'p1', 0), ('d1', 'w1', 'p3', 1);
            """);
    }

    // Chosen for p1 (the target) from u0001 (p1) and u0002 (p3).
    private static async Task SeedSuggestionAsync(StoreDatabase database)
    {
        await SeedPatternAsync(database);
        await ExecuteAsync(database, """
            INSERT INTO suggestion (id, session_id, workspace_id, person_id, entry_id, entry_version, remedies, evidence, selection_version, model, answered_model, created_at)
                VALUES ('g1', 's1', 'w1', 'p1', 'low-speaking-share', 1, 'open-with-go-around', 'u0001 u0002', 1, 'claude-sonnet-5-5', NULL, 't');
            INSERT INTO suggestion_participant (suggestion_id, workspace_id, person_id) VALUES ('g1', 'w1', 'p1'), ('g1', 'w1', 'p3');
            """);
    }

    [Fact]
    public async Task Suggestion_StartsOpen()
    {
        using var temp = new TempDatabase();
        await using var database = await StoreDatabase.OpenAsync(temp.Path, Token);
        await SeedSuggestionAsync(database);

        Assert.Equal(1, await CountAsync(database, "SELECT COUNT(*) FROM suggestion WHERE id = 'g1' AND status = 'open'"));
    }

    [Fact]
    public async Task ResultsStoredBeforeSuggestions_AreKept()
    {
        using var temp = new TempDatabase();
        await using (var old = await StoreDatabase.OpenAsync(temp.Path, [.. EmbeddedMigrations.Load().Take(6)], Token))
        {
            await SeedPatternAsync(old);
        }

        await using var database = await StoreDatabase.OpenAsync(temp.Path, Token);

        Assert.Equal(1, await CountAsync(database, "SELECT COUNT(*) FROM detected_pattern"));
        Assert.Equal(0, await CountAsync(database, "SELECT COUNT(*) FROM suggestion"));
    }

    [Fact]
    public async Task SessionStoredBeforeHeadCount_GetsItsStoredPeopleCounted()
    {
        using var temp = new TempDatabase();
        await using (var old = await StoreDatabase.OpenAsync(temp.Path, [.. EmbeddedMigrations.Load().Take(7)], Token))
        {
            await SeedSessionAsync(old);
            // s2: everyone in it has withdrawn since, so no person_session rows are left.
            await ExecuteAsync(old, InsertSession + "('s2', 'w1', 'def', 'later.vtt', '2026-10-29', 't', 90, 40)");
        }

        await using var database = await StoreDatabase.OpenAsync(temp.Path, Token);

        Assert.Equal(1, await CountAsync(database, "SELECT COUNT(*) FROM session WHERE id = 's1' AND people = 2"));
        Assert.Equal(1, await CountAsync(database, "SELECT COUNT(*) FROM session WHERE id = 's2' AND people IS NULL"));
    }

    [Fact]
    public async Task LensRunStoredBeforeAnsweredModel_KeepsItsDataWithNoAnsweringModel()
    {
        using var temp = new TempDatabase();
        await using (var old = await StoreDatabase.OpenAsync(temp.Path, [.. EmbeddedMigrations.Load().Take(3)], Token))
        {
            await SeedSessionAsync(old);
        }

        await using var database = await StoreDatabase.OpenAsync(temp.Path, Token);

        Assert.Equal(1, await CountAsync(database, "SELECT COUNT(*) FROM lens_run WHERE model = 'claude-sonnet-5-5' AND answered_model IS NULL"));
        Assert.Equal(1, await CountAsync(database, "SELECT COUNT(*) FROM finding"));
    }

    [Fact]
    public async Task FindingParticipantStoredBeforeIndex_KeepsItsRowWithNoIndex()
    {
        using var temp = new TempDatabase();
        await using (var old = await StoreDatabase.OpenAsync(temp.Path, [.. EmbeddedMigrations.Load().Take(4)], Token))
        {
            await SeedSessionAsync(old);
        }

        await using var database = await StoreDatabase.OpenAsync(temp.Path, Token);

        Assert.Equal(1, await CountAsync(database, "SELECT COUNT(*) FROM finding_participant WHERE person_id = 'p1' AND participant_index IS NULL"));
    }

    [Fact]
    public async Task LensRunStoredBeforePatterns_HasNoCompleteness()
    {
        using var temp = new TempDatabase();
        await using (var old = await StoreDatabase.OpenAsync(temp.Path, [.. EmbeddedMigrations.Load().Take(5)], Token))
        {
            await SeedSessionAsync(old);
        }

        await using var database = await StoreDatabase.OpenAsync(temp.Path, Token);

        Assert.Equal(1, await CountAsync(database, "SELECT COUNT(*) FROM lens_run WHERE lens_id = 'action-modes' AND patterns_complete IS NULL"));
        Assert.Equal(0, await CountAsync(database, "SELECT COUNT(*) FROM detected_pattern"));
    }

    [Fact]
    public async Task SuggestionAndLensRunStoredBefore0009_KeepTheirDataWithNoCountedLensOrScope()
    {
        // No backfill: which lens a condition was counted from, and the scope a run was checked under, were never stored.
        using var temp = new TempDatabase();
        await using (var old = await StoreDatabase.OpenAsync(temp.Path, [.. EmbeddedMigrations.Load().Take(8)], Token))
        {
            await SeedSuggestionAsync(old);
        }

        await using var database = await StoreDatabase.OpenAsync(temp.Path, Token);

        Assert.Equal(1, await CountAsync(database, "SELECT COUNT(*) FROM suggestion WHERE id = 'g1' AND remedies = 'open-with-go-around' AND pattern_lenses IS NULL"));
        Assert.Equal(1, await CountAsync(database, "SELECT COUNT(*) FROM lens_run WHERE lens_id = 'action-modes' AND consent_scope IS NULL"));
    }

    [Fact]
    public async Task ResultsStoredUnderTheOldLensName_TakeTheNewOne()
    {
        using var temp = new TempDatabase();
        await using (var old = await StoreDatabase.OpenAsync(temp.Path, [.. EmbeddedMigrations.Load().Take(9)], Token))
        {
            await SeedSuggestionAsync(old);
            await ExecuteAsync(old, InsertSession + "('s2', 'w1', 'def', 'later.vtt', '2026-10-29', 't', 90, 40)");
            // s1 becomes a session stored before the rename; s2 has a run under each name.
            await ExecuteAsync(old, """
                PRAGMA foreign_keys = OFF;
                UPDATE lens_run SET lens_id = 'kantor', consent_scope = 'role_profile', patterns_complete = 1, answered_model = 'claude-opus-5-5';
                UPDATE finding SET lens_id = 'kantor';
                UPDATE detected_pattern SET lens_id = 'kantor', detector = 'kantor.courteous_compliance';
                PRAGMA foreign_keys = ON;
                INSERT INTO detected_pattern (id, session_id, lens_id, detector, utterances) VALUES
                    ('d2', 's1', 'kantor', 'kantor.point_counterpoint', 'u0001'),
                    ('d3', 's1', 'kantor', 'kantor.serial_ignoring', 'u0001'),
                    ('d4', 's1', 'kantor', 'kantor.disabled_bystander', 'u0001');
                UPDATE suggestion SET pattern_lenses = 'kantor kantor interaction-field my-kantor';
                INSERT INTO lens_run (session_id, lens_id, lens_version, model, status, attempts, dropped_findings, dropped_for_wording, ran_at) VALUES
                    ('s1', 'interaction-field', 1, 'claude-sonnet-5-5', 'completed', 1, 0, 0, 't'),
                    ('s2', 'kantor', 2, 'claude-sonnet-5-5', 'completed', 1, 0, 0, 't'),
                    ('s2', 'action-modes', 3, 'claude-sonnet-5-5', 'completed', 1, 0, 0, 't');
                INSERT INTO finding (id, session_id, lens_id, code, confidence, evidence) VALUES
                    ('f2', 's2', 'kantor', 'move', 'high', 'u0001'), ('f3', 's2', 'action-modes', 'follow', 'high', 'u0001');
                """);
        }

        await using var database = await StoreDatabase.OpenAsync(temp.Path, Token);

        Assert.Equal(0, await CountAsync(database, "SELECT COUNT(*) FROM lens_run WHERE lens_id = 'kantor'"));
        Assert.Equal(1, await CountAsync(database, """
            SELECT COUNT(*) FROM lens_run WHERE session_id = 's1' AND lens_id = 'action-modes' AND lens_version = 2 AND model = 'claude-sonnet-5-5'
                AND status = 'completed' AND attempts = 1 AND input_tokens = 100 AND cache_read_tokens = 0 AND cache_write_tokens = 0
                AND output_tokens = 50 AND ran_at = 't' AND answered_model = 'claude-opus-5-5' AND patterns_complete = 1 AND consent_scope = 'role_profile'
            """));
        Assert.Equal(1, await CountAsync(database, "SELECT COUNT(*) FROM lens_run WHERE lens_id = 'interaction-field'"));
        Assert.Equal(1, await CountAsync(database, "SELECT COUNT(*) FROM finding f JOIN finding_participant p ON p.finding_id = f.id WHERE f.id = 'f1' AND f.lens_id = 'action-modes'"));
        Assert.Equal(2, await CountAsync(database, "SELECT COUNT(*) FROM detected_pattern_participant WHERE pattern_id = 'd1'"));
        Assert.Equal(4, await CountAsync(database, """
            SELECT COUNT(*) FROM detected_pattern WHERE lens_id = 'action-modes' AND (id, detector) IN (VALUES
                ('d1', 'action-modes.untested_agreement'), ('d2', 'action-modes.proposal_objection_loop'),
                ('d3', 'action-modes.unanswered_proposals'), ('d4', 'action-modes.passed_over_observation'))
            """));
        Assert.Equal(1, await CountAsync(database, "SELECT COUNT(*) FROM suggestion WHERE pattern_lenses = 'action-modes action-modes interaction-field my-kantor'"));

        // s2 keeps the run made under the new name.
        Assert.Equal(1, await CountAsync(database, "SELECT COUNT(*) FROM lens_run WHERE session_id = 's2' AND lens_version = 3"));
        Assert.Equal(1, await CountAsync(database, "SELECT COUNT(*) FROM finding WHERE session_id = 's2' AND id = 'f3'"));
        Assert.Equal(0, await CountAsync(database, "SELECT COUNT(*) FROM finding WHERE id = 'f2'"));
        Assert.Equal(0, await CountAsync(database, "SELECT COUNT(*) FROM pragma_foreign_key_check"));
    }

    [Theory]
    [InlineData("completed", "inconclusive", 2)]
    [InlineData("completed", "skipped", 2)]
    [InlineData("completed", "completed", 3)]
    [InlineData("inconclusive", "completed", 3)]
    [InlineData("inconclusive", "inconclusive", 3)]
    public async Task SessionWithARunUnderBothLensNames_NeverLosesTheOnlyCompletedOne(string oldName, string newName, int keptVersion)
    {
        using var temp = new TempDatabase();
        await using (var old = await StoreDatabase.OpenAsync(temp.Path, [.. EmbeddedMigrations.Load().Take(9)], Token))
        {
            await SeedAsync(old);
            await ExecuteAsync(old, InsertSession + "('s1', 'w1', 'abc', 'team-sync.vtt', '2026-10-22', 't', 90, 40)");
            await ExecuteAsync(old, $"""
                INSERT INTO lens_run (session_id, lens_id, lens_version, model, status, attempts, dropped_findings, dropped_for_wording, ran_at) VALUES
                    ('s1', 'kantor', 2, 'claude-sonnet-5-5', '{oldName}', 1, 0, 0, 't'),
                    ('s1', 'action-modes', 3, 'claude-sonnet-5-5', '{newName}', 1, 0, 0, 't');
                INSERT INTO finding (id, session_id, lens_id, code, confidence, evidence) VALUES ('f1', 's1', 'kantor', 'move', 'high', 'u0001');
                """);
        }

        await using var database = await StoreDatabase.OpenAsync(temp.Path, Token);

        Assert.Equal(1, await CountAsync(database, "SELECT COUNT(*) FROM lens_run"));
        Assert.Equal(1, await CountAsync(database, $"SELECT COUNT(*) FROM lens_run WHERE lens_id = 'action-modes' AND lens_version = {keptVersion}"));
        Assert.Equal(keptVersion == 2 ? 1 : 0, await CountAsync(database, "SELECT COUNT(*) FROM finding WHERE lens_id = 'action-modes'"));
    }

    [Fact]
    public async Task CountedLensAndLensScope_AreStoredWhenGiven()
    {
        using var temp = new TempDatabase();
        await using var database = await StoreDatabase.OpenAsync(temp.Path, Token);
        await SeedSuggestionAsync(database);

        await ExecuteAsync(database, """
            UPDATE suggestion SET pattern_lenses = 'action-modes interaction-field' WHERE id = 'g1';
            UPDATE lens_run SET consent_scope = 'role_profile' WHERE lens_id = 'action-modes';
            """);

        Assert.Equal(1, await CountAsync(database, "SELECT COUNT(*) FROM suggestion WHERE pattern_lenses = 'action-modes interaction-field'"));
        Assert.Equal(1, await CountAsync(database, "SELECT COUNT(*) FROM lens_run WHERE consent_scope = 'role_profile'"));
    }

    [Fact]
    public async Task SameTranscript_IsOneSessionPerWorkspace()
    {
        using var temp = new TempDatabase();
        await using var database = await StoreDatabase.OpenAsync(temp.Path, Token);
        await SeedSessionAsync(database);

        var ex = await Assert.ThrowsAsync<SqliteException>(
            () => ExecuteAsync(database, InsertSession + "('s2', 'w1', 'abc', 'copy.vtt', '2026-10-22', 't', 90, 40)"));
        await ExecuteAsync(database, InsertSession + "('s3', 'w2', 'abc', 'team-sync.vtt', '2026-10-22', 't', 90, 40)");

        Assert.Contains("UNIQUE", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    // A pair in another workspace's session, a self-pair, a zero count, an unknown status or confidence, a negative
    // participant index; a pattern of an unknown lens run, a pattern participant in another workspace, with a
    // negative or missing index; a patterns_complete that isn't 0 or 1.
    [InlineData("INSERT INTO pair_session (session_id, workspace_id, from_person_id, to_person_id, interruptions) VALUES ('s1', 'w1', 'p1', 'p2', 1)", "FOREIGN KEY")]
    [InlineData("INSERT INTO pair_session (session_id, workspace_id, from_person_id, to_person_id, interruptions) VALUES ('s1', 'w1', 'p3', 'p3', 1)", "CHECK")]
    [InlineData("INSERT INTO pair_session (session_id, workspace_id, from_person_id, to_person_id, interruptions) VALUES ('s1', 'w1', 'p3', 'p1', 0)", "CHECK")]
    [InlineData("INSERT INTO lens_run (session_id, lens_id, lens_version, model, status, attempts, dropped_findings, dropped_for_wording, input_tokens, cache_read_tokens, cache_write_tokens, output_tokens, ran_at) VALUES ('s1', 'symlog', 1, 'm', 'done', 1, 0, 0, NULL, NULL, NULL, NULL, 't')", "CHECK")]
    [InlineData("INSERT INTO finding (id, session_id, lens_id, code, confidence, evidence) VALUES ('f2', 's1', 'action-modes', 'move', 'sure', 'u0001')", "CHECK")]
    [InlineData("INSERT INTO finding (id, session_id, lens_id, code, confidence, evidence) VALUES ('f2', 's1', 'symlog', 'move', 'high', 'u0001')", "FOREIGN KEY")]
    [InlineData("INSERT INTO finding_participant (finding_id, workspace_id, person_id, participant_index) VALUES ('f1', 'w1', 'p3', -1)", "CHECK")]
    [InlineData("INSERT INTO detected_pattern (id, session_id, lens_id, detector, utterances) VALUES ('d2', 's1', 'symlog', 'action-modes.unanswered_proposals', 'u0001')", "FOREIGN KEY")]
    [InlineData("INSERT INTO detected_pattern_participant (pattern_id, workspace_id, person_id, participant_index) VALUES ('d1', 'w1', 'p2', 2)", "FOREIGN KEY")]
    [InlineData("INSERT INTO detected_pattern_participant (pattern_id, workspace_id, person_id, participant_index) VALUES ('d1', 'w2', 'p2', -1)", "CHECK")]
    [InlineData("INSERT INTO detected_pattern_participant (pattern_id, workspace_id, person_id, participant_index) VALUES ('d1', 'w2', 'p2', NULL)", "NOT NULL")]
    [InlineData("UPDATE lens_run SET patterns_complete = 2 WHERE lens_id = 'action-modes'", "CHECK")]
    // A suggestion in another workspace's session, about a person of another workspace, with an unknown status or a
    // version 0; a suggestion participant of another workspace (as a pair or only the person) or of an unknown suggestion.
    [InlineData("INSERT INTO suggestion (id, session_id, workspace_id, person_id, entry_id, entry_version, remedies, evidence, selection_version, model, created_at) VALUES ('g2', 's1', 'w2', NULL, 'e', 1, 'r', 'u0001', 1, 'm', 't')", "FOREIGN KEY")]
    [InlineData("INSERT INTO suggestion (id, session_id, workspace_id, person_id, entry_id, entry_version, remedies, evidence, selection_version, model, created_at) VALUES ('g2', 's1', 'w1', 'p2', 'e', 1, 'r', 'u0001', 1, 'm', 't')", "FOREIGN KEY")]
    [InlineData("UPDATE session SET people = 0 WHERE id = 's1'", "CHECK")]
    [InlineData("UPDATE session SET length_seconds = -1 WHERE id = 's1'", "CHECK")]
    [InlineData("UPDATE suggestion SET status = 'done' WHERE id = 'g1'", "CHECK")]
    [InlineData("UPDATE suggestion SET entry_version = 0 WHERE id = 'g1'", "CHECK")]
    [InlineData("INSERT INTO suggestion_participant (suggestion_id, workspace_id, person_id) VALUES ('g1', 'w2', 'p2')", "FOREIGN KEY")]
    [InlineData("INSERT INTO suggestion_participant (suggestion_id, workspace_id, person_id) VALUES ('g1', 'w1', 'p2')", "FOREIGN KEY")]
    [InlineData("INSERT INTO suggestion_participant (suggestion_id, workspace_id, person_id) VALUES ('g9', 'w1', 'p1')", "FOREIGN KEY")]
    // An empty counted-lens list (NULL means none); a lens run's scope that isn't one of the five consent scopes.
    [InlineData("UPDATE suggestion SET pattern_lenses = '' WHERE id = 'g1'", "CHECK")]
    [InlineData("UPDATE lens_run SET consent_scope = 'everything' WHERE lens_id = 'action-modes'", "CHECK")]
    public async Task InvalidResultRows_AreRejected(string sql, string constraint)
    {
        using var temp = new TempDatabase();
        await using var database = await StoreDatabase.OpenAsync(temp.Path, Token);
        await SeedSuggestionAsync(database);

        var ex = await Assert.ThrowsAsync<SqliteException>(() => ExecuteAsync(database, sql));

        Assert.Contains(constraint, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DeletingASession_DeletesItsNumbersLensRunsFindingsPatternsAndSuggestions()
    {
        using var temp = new TempDatabase();
        await using var database = await StoreDatabase.OpenAsync(temp.Path, Token);
        await SeedSuggestionAsync(database);

        await ExecuteAsync(database, "DELETE FROM session WHERE id = 's1'");

        string[] counts =
        [
            "SELECT COUNT(*) FROM person_session", "SELECT COUNT(*) FROM pair_session", "SELECT COUNT(*) FROM lens_run",
            "SELECT COUNT(*) FROM finding", "SELECT COUNT(*) FROM finding_participant",
            "SELECT COUNT(*) FROM detected_pattern", "SELECT COUNT(*) FROM detected_pattern_participant",
            "SELECT COUNT(*) FROM suggestion", "SELECT COUNT(*) FROM suggestion_participant",
        ];
        foreach (var count in counts)
        {
            Assert.Equal(0, await CountAsync(database, count));
        }
    }

    [Fact]
    public async Task DeletingAPerson_DeletesTheirNumbersPairsAndFindingAndPatternLinks()
    {
        using var temp = new TempDatabase();
        await using var database = await StoreDatabase.OpenAsync(temp.Path, Token);
        await SeedPatternAsync(database);

        await ExecuteAsync(database, "DELETE FROM person WHERE id = 'p1'");

        Assert.Equal(1, await CountAsync(database, "SELECT COUNT(*) FROM person_session"));
        Assert.Equal(0, await CountAsync(database, "SELECT COUNT(*) FROM pair_session"));
        Assert.Equal(0, await CountAsync(database, "SELECT COUNT(*) FROM finding_participant"));
        Assert.Equal(1, await CountAsync(database, "SELECT COUNT(*) FROM detected_pattern_participant WHERE person_id = 'p3'"));
        Assert.Equal(1, await CountAsync(database, "SELECT COUNT(*) FROM session"));
    }

    [Fact]
    public async Task DeletingACitedSpeaker_DeletesOnlyTheirLink_AndDeletingTheTargetDeletesTheSuggestion()
    {
        using var temp = new TempDatabase();
        await using var database = await StoreDatabase.OpenAsync(temp.Path, Token);
        await SeedSuggestionAsync(database);

        await ExecuteAsync(database, "DELETE FROM person WHERE id = 'p3'");
        Assert.Equal(1, await CountAsync(database, "SELECT COUNT(*) FROM suggestion"));
        Assert.Equal(1, await CountAsync(database, "SELECT COUNT(*) FROM suggestion_participant WHERE person_id = 'p1'"));

        await ExecuteAsync(database, "DELETE FROM person WHERE id = 'p1'");
        Assert.Equal(0, await CountAsync(database, "SELECT COUNT(*) FROM suggestion"));
        Assert.Equal(0, await CountAsync(database, "SELECT COUNT(*) FROM suggestion_participant"));
    }

    [Fact]
    public async Task DeletingAWorkspace_DeletesItsPeopleAndAliases()
    {
        using var temp = new TempDatabase();
        await using var database = await StoreDatabase.OpenAsync(temp.Path, Token);
        await SeedAsync(database);

        await ExecuteAsync(database, "DELETE FROM workspace WHERE id = 'w1'");

        Assert.Equal(1, await CountAsync(database, "SELECT COUNT(*) FROM person"));
        Assert.Equal(0, await CountAsync(database, "SELECT COUNT(*) FROM person_alias"));
    }
}
