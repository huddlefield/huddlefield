using System.Security.Cryptography;
using Huddlefield.Core;
using Huddlefield.Store;

namespace Huddlefield.Cli.Tests;

public sealed class ConsentCommandTests : IDisposable
{
    internal static readonly string TemplatesRoot = Path.Combine(AppContext.BaseDirectory, "consent-templates");

    private readonly TempFolder temp = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string NewLine => Environment.NewLine;

    public void Dispose() => temp.Dispose();

    private static Task<PeopleCommandTests.Run> Run(Func<TextWriter, TextWriter, Task<int>> command) => PeopleCommandTests.RunAsync(command);

    private async Task SetUpAsync()
    {
        await Run((o, e) => WorkspaceCommand.InitAsync("Alpha", temp.DatabasePath, o, e, Token));
        await Run((o, e) => PeopleCommand.NewAsync("Alpha", "Sarah Chen", null, temp.DatabasePath, o, e, Token));
        await Run((o, e) => PeopleCommand.NewAsync("Alpha", "Speaker 2", "Tom Ruiz", temp.DatabasePath, o, e, Token));
    }

    private Task<PeopleCommandTests.Run> VerbalAsync(string person, string scopes, string statement = "Yes, that's fine.", string? date = "2026-10-21", string? template = "v2") =>
        Run((o, e) => ConsentCommand.VerbalAsync("Alpha", person, scopes, statement, date, template, TemplatesRoot, temp.DatabasePath, o, e, Token));

    private Task<PeopleCommandTests.Run> RecordAsync(string person, string file, string scopes = "group,role_profile", string? template = "v2") =>
        Run((o, e) => ConsentCommand.RecordAsync("Alpha", person, new FileInfo(file), scopes, "2026-10-19", template, TemplatesRoot, temp.DatabasePath, o, e, Token));

    private Task<PeopleCommandTests.Run> WithdrawAsync(string person) =>
        Run((o, e) => ConsentCommand.WithdrawAsync("Alpha", person, "Asked by email.", "2026-10-20", temp.DatabasePath, o, e, Token));

    private Task<PeopleCommandTests.Run> ListAsync() =>
        Run((o, e) => ConsentCommand.ListAsync("Alpha", temp.DatabasePath, o, e, Token));

    private async Task<string> SignedFileAsync(string content = "signed form, scanned")
    {
        Directory.CreateDirectory(temp.Path);
        var file = Path.Combine(temp.Path, "Signed Form.PDF");
        await File.WriteAllTextAsync(file, content, Token);
        return file;
    }

    [Fact]
    public async Task New_PrintsTheFormForThePerson()
    {
        await SetUpAsync();

        var run = await Run((o, e) => ConsentCommand.NewAsync("Alpha", "p2", TemplatesRoot, temp.DatabasePath, o, e, Token));

        Assert.Equal(0, run.ExitCode);
        Assert.StartsWith("# Consent to conversation analysis", run.Output, StringComparison.Ordinal);
        Assert.Contains("**Person:** Tom Ruiz", run.Output, StringComparison.Ordinal);
        Assert.Contains("**Team:** Alpha", run.Output, StringComparison.Ordinal);
        Assert.Contains("template v4", run.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("{{", run.Output, StringComparison.Ordinal);
        // Rule 4 is part of what the person is told.
        Assert.Contains("never** labels personality", run.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Record_StoresHashAndCopy_AndListShowsIt()
    {
        await SetUpAsync();
        var file = await SignedFileAsync();
        var sha = Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(file, Token)));

        var run = await RecordAsync("Sarah Chen", file);

        Assert.Equal(0, run.ExitCode);
        var copy = Path.Combine(temp.Path, "consent-files", sha + ".pdf");
        Assert.True(File.Exists(copy));
        Assert.StartsWith(
            $"Recorded signed consent for P1 (Sarah Chen): group, role_profile (form v2, given 2026-10-19). Copy: {copy}{NewLine}",
            run.Output, StringComparison.Ordinal);
        Assert.Contains($"P1 (Sarah Chen)  group, role_profile  signed form v2, given 2026-10-19{NewLine}", (await ListAsync()).Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Record_ReplacesADamagedCopy_AndKeepsAGoodOne()
    {
        await SetUpAsync();
        var file = await SignedFileAsync();
        await RecordAsync("P1", file);
        var copy = Assert.Single(Directory.GetFiles(Path.Combine(temp.Path, "consent-files")));
        var original = await File.ReadAllBytesAsync(copy, Token);

        // A truncated or altered copy under the hash name must not be trusted.
        await File.WriteAllTextAsync(copy, "tampered", Token);
        var again = await RecordAsync("P2", file);

        Assert.Equal(0, again.ExitCode);
        Assert.Equal(original, await File.ReadAllBytesAsync(copy, Token));
        Assert.Single(Directory.GetFiles(Path.Combine(temp.Path, "consent-files")));
    }

    [Fact]
    public async Task Verbal_IsLabelledWeakerEvidence()
    {
        await SetUpAsync();

        var run = await VerbalAsync("P2", "group, PAIRS");

        Assert.Equal(0, run.ExitCode);
        Assert.StartsWith("Recorded verbal consent (weaker evidence) for P2 (Tom Ruiz): group, pairs (form v2 wording, given 2026-10-21).", run.Output, StringComparison.Ordinal);
        Assert.Contains("P2 (Tom Ruiz)  group, pairs  verbal (weaker evidence), form v2 wording, given 2026-10-21", (await ListAsync()).Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Verbal_WithAnOlderTemplate_StoresIt_AndAnUnknownOneFails()
    {
        await SetUpAsync();

        var older = await VerbalAsync("P1", "group", template: "v1");
        var unknown = await VerbalAsync("P2", "group", template: "v9");

        Assert.Equal(0, older.ExitCode);
        Assert.Equal("v1", (await StoredAsync("P1")).TemplateVersion);
        Assert.Equal(1, unknown.ExitCode);
        Assert.Contains("Unknown form template 'v9'. Available: v1, v2, v3, v4", unknown.Error, StringComparison.Ordinal);
        Assert.DoesNotContain("P2 (Tom Ruiz)  group", (await ListAsync()).Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Attest_WithAnOlderTemplate_StoresIt()
    {
        await SetUpAsync();

        var run = await AttestAsync(["P1"], template: "v1");

        Assert.Equal(0, run.ExitCode);
        Assert.Equal("v1", (await StoredAsync("P1")).TemplateVersion);
    }

    [Fact]
    public async Task TemplateV1_IsUnchanged()
    {
        // Templates are never edited once used (every signed form names the text it signed); new wording goes into the next version.
        // One exception, before any real person signed: the rename to Huddlefield (ADR 0015).
        // Hashed with LF line endings, as committed, so a CRLF checkout gives the same hash.
        var text = (await File.ReadAllTextAsync(Path.Combine(TemplatesRoot, "v1.md"), Token)).Replace("\r\n", "\n", StringComparison.Ordinal);

        Assert.Equal(
            "dd765adc87b07ad07b4e11ac6b571540d42f63f0f0b0393f47eae93ec94a0b0e",
            Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text))));
    }

    [Theory]
    [InlineData("v2.md", "31f8c94c9c171284252862324007b0f91bd987c7a50e17a9e82102d7b368f685")]
    [InlineData("v3.md", "0443deb6e5b9584e5c8ec07d514dd232a7ea2a13d24703ec1fc29a7ba04c22ec")]
    public async Task EarlierTemplates_AreUnchanged(string file, string sha256)
    {
        // Frozen once a later one exists (M8 Step 4): new wording goes into a new version.
        var text = (await File.ReadAllTextAsync(Path.Combine(TemplatesRoot, file), Token)).Replace("\r\n", "\n", StringComparison.Ordinal);

        Assert.Equal(
            sha256,
            Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text))));
    }

    [Fact]
    public async Task TemplateV3_StatesThePurpose_TheCommercialPlan_AndBlanksForTheArt13Information()
    {
        var text = string.Join(' ', (await File.ReadAllTextAsync(Path.Combine(TemplatesRoot, "v3.md"), Token))
            .Split((char[])[' ', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries));

        Assert.Contains("It is **not** used for hiring, promotion, pay, discipline, performance rating or any other decision about you.", text, StringComparison.Ordinal);
        Assert.Contains("only on a business plan (Claude Team or Enterprise) or through the API, never on a personal plan.", text, StringComparison.Ordinal);
        foreach (var blank in new[] { "(controller):** ___", "**Contact:** ___", "**Legal basis:** ___", "**How long results are kept:** ___", "under ___", "data protection authority: ___" })
        {
            Assert.Contains(blank, text, StringComparison.Ordinal);
        }

        Assert.Contains("Sample wording:", text, StringComparison.Ordinal);
        Assert.Contains("a withdrawal can't take back numbers and codes the app has already received", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TemplateV2_TellsThatNumbersAndCodesReachTheClaudeApp_AndAWithdrawalCantRecallThem()
    {
        // Lines are wrapped in the file, so compare with whitespace collapsed.
        var text = string.Join(' ', (await File.ReadAllTextAsync(Path.Combine(TemplatesRoot, "v2.md"), Token))
            .Split((char[])[' ', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries));

        Assert.Contains("the stored **numbers and conversation codes** about you", text, StringComparison.Ordinal);
        Assert.Contains("Your name and your words are never sent this way.", text, StringComparison.Ordinal);
        Assert.Contains("a withdrawal can't take back numbers and codes the app has already received", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TemplateV4_SaysWhoSeesResults_WhatAskSends_AndThatSharedReportsStay()
    {
        var text = string.Join(' ', (await File.ReadAllTextAsync(Path.Combine(TemplatesRoot, "v4.md"), Token))
            .Split((char[])[' ', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries));

        foreach (var sentence in new[]
        {
            "It is **not** used for hiring, promotion, pay, discipline, performance rating or any other decision about you.",
            "Your coach shows them to nobody else, including your manager and teammates, unless you agree first.",
            "your coach may give a short report to: ___",
            "only meetings where at least 5 people spoke and every one of them agreed to this below, and at least 3 such meetings.",
            "Your coach may also ask questions with Huddlefield itself (`huddlefield ask`).",
            "There is no conversation in an app for your coach to delete, and what was sent can't be called back.",
            "- [ ] **Sharing team averages:**",
            "or a team report your coach has already shared.",
        })
        {
            Assert.Contains(sentence, text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task ShareTotals_CannotBeAttested()
    {
        await SetUpAsync();

        var run = await AttestAsync(["P1"], scopes: "group,share_totals", template: "v4");

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("An attestation can't cover share_totals", run.Error, StringComparison.Ordinal);
        Assert.Contains("P1 (Sarah Chen)  none  no consent recorded", (await ListAsync()).Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ShareTotals_IsRecordedOnFormV4()
    {
        await SetUpAsync();

        var run = await VerbalAsync("P1", "group,share_totals", template: "v4");

        Assert.Equal(0, run.ExitCode);
        Assert.Contains("P1 (Sarah Chen)  group, share_totals  verbal", (await ListAsync()).Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Withdraw_TakesEffectAtOnce()
    {
        await SetUpAsync();
        await VerbalAsync("P1", "group,role_profile");

        var run = await WithdrawAsync("P1");

        Assert.Equal(0, run.ExitCode);
        Assert.StartsWith("Recorded withdrawal for P1 (Sarah Chen) on 2026-10-20; it takes effect now.", run.Output, StringComparison.Ordinal);
        Assert.Contains("P1 (Sarah Chen)  none  withdrawn 2026-10-20", (await ListAsync()).Output, StringComparison.Ordinal);
    }

    private const string Agreement = "Coaching agreement with Acme, signed 2026-09-30";

    private Task<PeopleCommandTests.Run> AttestAsync(
        string[] people, bool informed = true, string source = Agreement, string? file = null, string scopes = "group,role_profile", string? template = "v2") =>
        Run((o, e) => ConsentCommand.AttestAsync("Alpha", people, scopes, source, informed, file is null ? null : new FileInfo(file),
            "2026-09-30", template, TemplatesRoot, temp.DatabasePath, o, e, Token));

    [Fact]
    public async Task Attest_RecordsNamedPeople_AndSkipsOwnChoices()
    {
        // P1 no record, P2 an earlier attestation, P3 own signed form, P4 own withdrawal (ADR 0008).
        await SetUpAsync();
        await Run((o, e) => PeopleCommand.NewAsync("Alpha", "Bea Novak", null, temp.DatabasePath, o, e, Token));
        await Run((o, e) => PeopleCommand.NewAsync("Alpha", "Chen Wu", null, temp.DatabasePath, o, e, Token));
        await AttestAsync(["P2"], scopes: "group");
        await RecordAsync("P3", await SignedFileAsync());
        await VerbalAsync("P4", "group");
        await WithdrawAsync("P4");

        var run = await AttestAsync(["P1", "p2", "Bea Novak", "P4", "P1"]);

        Assert.Equal(0, run.ExitCode);
        Assert.StartsWith(
            string.Join(NewLine,
                $"Coach attestation (weakest evidence) under \"{Agreement}\": group, role_profile, form v2 wording, given 2026-09-30.",
                "- P1 (Sarah Chen): recorded",
                "- P2 (Tom Ruiz): recorded (replaces an earlier attestation)",
                "- P3 (Bea Novak): skipped: has their own signed consent",
                "- P4 (Chen Wu): skipped: withdrew; only they can change that",
                "Recorded 2 of 4.",
                ""),
            run.Output, StringComparison.Ordinal);
        var list = (await ListAsync()).Output;
        Assert.Contains($"P1 (Sarah Chen)  group, role_profile  coach-attested (weakest evidence) under \"{Agreement}\", form v2 wording, given 2026-09-30", list, StringComparison.Ordinal);
        Assert.Contains("P3 (Bea Novak)  group, role_profile  signed form v2", list, StringComparison.Ordinal);
        Assert.Contains("P4 (Chen Wu)  none  withdrawn", list, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Attest_ThenOwnWithdrawal_WithdrawalWins()
    {
        await SetUpAsync();
        await AttestAsync(["P1"]);

        await WithdrawAsync("P1");
        var again = await AttestAsync(["P1"]);

        Assert.Contains("- P1 (Sarah Chen): skipped: withdrew; only they can change that", again.Output, StringComparison.Ordinal);
        Assert.Contains("P1 (Sarah Chen)  none  withdrawn", (await ListAsync()).Output, StringComparison.Ordinal);
    }

    private async Task<ConsentRecord> StoredAsync(string pseudonym)
    {
        await using var database = await StoreDatabase.OpenAsync(temp.DatabasePath, Token);
        var workspace = (await WorkspaceStore.FindAsync(database, "Alpha", Token))!;
        var person = (await PersonStore.ListAsync(database, workspace, Token)).Single(p => p.Pseudonym == pseudonym);
        return (await ConsentStore.CurrentAsync(database, workspace, Token))[person.Id];
    }

    [Fact]
    public async Task Attest_WithAgreementFile_StoresWhoWhenScopesSourceAndHash()
    {
        await SetUpAsync();
        var file = await SignedFileAsync("the coaching agreement");
        var sha = Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(file, Token)));

        var run = await AttestAsync(["P1", "P2"], file: file);

        Assert.Equal(0, run.ExitCode);
        var copy = Path.Combine(temp.Path, "consent-files", sha + ".pdf");
        Assert.True(File.Exists(copy));
        Assert.Contains($"Recorded 2 of 2. Agreement copy: {copy}", run.Output, StringComparison.Ordinal);
        var stored = await StoredAsync("P2");
        Assert.Equal(ConsentMethod.CoachAttested, stored.Method);
        Assert.Equal([ConsentScope.Group, ConsentScope.RoleProfile], stored.Scopes.Order());
        Assert.Equal(new DateOnly(2026, 9, 30), stored.GivenOn);
        Assert.Equal(Environment.UserName, stored.RecordedBy);
        Assert.Equal(Agreement, stored.Statement);
        Assert.Equal(sha, stored.FileSha256);
        Assert.Equal("Signed Form.PDF", stored.FileName);
        Assert.Equal("v2", stored.TemplateVersion);
    }

    [Fact]
    public async Task Attest_EveryoneSkipped_StoresNoProofFile()
    {
        await SetUpAsync();
        await VerbalAsync("P1", "group");
        var file = await SignedFileAsync("the coaching agreement");

        var run = await AttestAsync(["P1"], file: file);

        Assert.Equal(0, run.ExitCode);
        Assert.Contains("Recorded 0 of 1.", run.Output, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(temp.Path, "consent-files")));
    }

    [Fact]
    public async Task Attest_WithoutDate_IsGivenToday()
    {
        await SetUpAsync();

        var run = await Run((o, e) => ConsentCommand.AttestAsync(
            "Alpha", ["P1"], "group", Agreement, true, null, null, "v2", TemplatesRoot, temp.DatabasePath, o, e, Token));

        Assert.Equal(0, run.ExitCode);
        Assert.Equal(DateOnly.FromDateTime(DateTime.Now), (await StoredAsync("P1")).GivenOn);
    }

    [Theory]
    [InlineData(new string[0], true, Agreement, "Name each person the agreement covers with --person")]
    [InlineData(new[] { "P1" }, false, Agreement, "Confirm with --members-informed")]
    [InlineData(new[] { "P1" }, true, "  ", "The source is empty")]
    [InlineData(new[] { "P1", "P9" }, true, Agreement, "No person 'P9' in workspace 'Alpha'")]
    public async Task Attest_MissingOrWrongInput_FailsAndRecordsNothing(string[] people, bool informed, string source, string message)
    {
        await SetUpAsync();

        var run = await AttestAsync(people, informed, source);

        Assert.Equal(1, run.ExitCode);
        Assert.Contains(message, run.Error, StringComparison.Ordinal);
        Assert.DoesNotContain("coach-attested", (await ListAsync()).Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task List_ShowsEveryoneIncludingPeopleWithoutConsent()
    {
        await SetUpAsync();
        await VerbalAsync("P1", "group");

        var run = await ListAsync();

        Assert.Equal(0, run.ExitCode);
        Assert.Equal(
            string.Join(NewLine,
                "Consent in workspace 'Alpha' (newest record per person):",
                "P1 (Sarah Chen)  group  verbal (weaker evidence), form v2 wording, given 2026-10-21",
                "P2 (Tom Ruiz)  none  no consent recorded",
                ""),
            run.Output);
    }

    [Theory]
    [InlineData("", "Give at least one scope")]
    [InlineData("group,personality", "Unknown scope 'personality'. Scopes: group, role_profile, pairs, suggestions_about_me, transcript_retention, share_totals.")]
    [InlineData("group,share_totals", "Form v2 doesn't ask about share_totals; it needs form v4 or later.")]
    public async Task BadScopes_Fail(string scopes, string message)
    {
        await SetUpAsync();

        var run = await VerbalAsync("P1", scopes);

        Assert.Equal(1, run.ExitCode);
        Assert.Contains(message, run.Error, StringComparison.Ordinal);
        Assert.Contains("no consent recorded", (await ListAsync()).Output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("21/10/2026", "Invalid --date")]
    [InlineData("2999-01-01", "is in the future")]
    public async Task BadDate_Fails(string date, string message)
    {
        await SetUpAsync();

        var run = await VerbalAsync("P1", "group", date: date);

        Assert.Equal(1, run.ExitCode);
        Assert.Contains(message, run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Verbal_WithoutStatement_Fails()
    {
        await SetUpAsync();

        var run = await VerbalAsync("P1", "group", statement: "  ");

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("statement is empty", run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Record_MissingFileOrUnknownTemplate_Fails()
    {
        await SetUpAsync();
        var file = await SignedFileAsync();

        var missing = await RecordAsync("P1", Path.Combine(temp.Path, "nope.pdf"));
        var template = await RecordAsync("P1", file, template: "v9");

        Assert.Equal(1, missing.ExitCode);
        Assert.Contains("File not found", missing.Error, StringComparison.Ordinal);
        Assert.Equal(1, template.ExitCode);
        Assert.Contains("Unknown form template 'v9'. Available: v1, v2, v3, v4", template.Error, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(temp.Path, "consent-files")));
    }

    [Fact]
    public async Task WithoutATemplate_RecordVerbalAndAttestFail_AndStoreNothing()
    {
        // The template decides what the MCP server shows, so there is no default that could give an old form, verbal
        // yes or agreement the newest wording (M7 Step 0).
        await SetUpAsync();

        var runs = new[]
        {
            await RecordAsync("P1", await SignedFileAsync(), template: null),
            await VerbalAsync("P1", "group", template: null),
            await AttestAsync(["P1"], template: " "),
        };

        Assert.All(runs, run =>
        {
            Assert.Equal(1, run.ExitCode);
            Assert.Contains("with --template (available: v1, v2, v3, v4)", run.Error, StringComparison.Ordinal);
        });
        Assert.Contains("P1 (Sarah Chen)  none  no consent recorded", (await ListAsync()).Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnknownPerson_Fails()
    {
        await SetUpAsync();

        var run = await VerbalAsync("P9", "group");

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("No person 'P9' in workspace 'Alpha'", run.Error, StringComparison.Ordinal);
        Assert.Contains($"huddlefield people list --team \"Alpha\" --db \"{temp.DatabasePath}\"", run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MissingStore_FailsWithoutCreatingIt()
    {
        var run = await ListAsync();

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("No workspace 'Alpha'", run.Error, StringComparison.Ordinal);
        Assert.False(File.Exists(temp.DatabasePath));
    }
}
