using Huddlefield.Core;

namespace Huddlefield.Store.Tests;

public sealed class ResultStoreTests : IAsyncLifetime
{
    private static readonly DateOnly October22 = new(2026, 10, 22);

    private static readonly LensDefinition ActionModes = new(
        "action-modes", "claude-sonnet-5-5", "medium", "p", "{}", LensRequirements.None, "Action modes", ["move", "follow"], ConsentScope.RoleProfile, 2);

    private readonly TempDatabase temp = new();
    private StoreDatabase database = null!;
    private Workspace alpha = null!;
    private Person sarah = null!;
    private Person tom = null!;
    private Person bea = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        database = await StoreDatabase.OpenAsync(temp.Path, Token);
        alpha = await WorkspaceStore.CreateAsync(database, "Alpha", Token);
        sarah = await PersonStore.CreateAsync(database, alpha, "Sarah Chen", "Sarah Chen", Token);
        tom = await PersonStore.CreateAsync(database, alpha, "Tom Ruiz", "Tom Ruiz", Token);
        bea = await PersonStore.CreateAsync(database, alpha, "Bea Novak", "Bea Novak", Token);
    }

    public async ValueTask DisposeAsync()
    {
        await database.DisposeAsync();
        temp.Dispose();
    }

    private static readonly TurnTakingResult TurnTaking = new(
        90, 40,
        [
            new ParticipantTurnTaking("s1", 50, 50 / 90.0, 25, 0.625, 3, 2, 0, 1),
            new ParticipantTurnTaking("s2", 30, 30 / 90.0, 10, 0.25, 2, 0, 1, 0),
            new ParticipantTurnTaking("s3", 10, 10 / 90.0, 5, 0.125, 1, 0, 1, 2),
        ],
        [
            new Interruption("u0002", "s1", "s2", 12),
            new Interruption("u0005", "s1", "s2", 40),
            new Interruption("u0007", "s1", "s3", 70),
        ]);

    private static LensResult ActionModesResult(params LensFinding[] findings) =>
        new("action-modes", LensStatus.Completed, findings, 1, 1, null, new LensUsage(2680, 2317, 0, 641), DroppedForWording: 1);

    private static readonly LensFinding Move = new("move", ["s1"], ["u0001"], "Opens with a proposal.", FindingConfidence.High);
    private static readonly LensFinding Follow = new("follow", ["s2"], ["u0002", "u0001"], "Supports it.", FindingConfidence.Medium);

    private SessionToStore Session(
        string sha = "abc123", IReadOnlyList<(LensDefinition, LensResult)>? lenses = null, IReadOnlyDictionary<string, Guid>? people = null,
        params string[] pairs) => new(
        sha, "team-sync.vtt", October22, TurnTaking,
        people ?? new Dictionary<string, Guid> { ["s1"] = sarah.Id, ["s2"] = tom.Id, ["s3"] = bea.Id },
        pairs.Length == 0 ? new HashSet<string> { "s1", "s2", "s3" } : pairs.ToHashSet(),
        lenses ?? [(ActionModes, ActionModesResult(Move, Follow))]);

    private async Task<StoredSession> SaveAndReadAsync(SessionToStore session)
    {
        var outcome = await ResultStore.SaveAsync(database, alpha, session, Token);
        return (await ResultStore.ReadSessionAsync(database, alpha, outcome.SessionId, Token))!;
    }

    [Fact]
    public async Task Save_ReadsBackIntoTheSameNumbers()
    {
        var stored = await SaveAndReadAsync(Session());

        Assert.Equal("abc123", stored.TranscriptSha256);
        Assert.Equal("team-sync.vtt", stored.Source);
        Assert.Equal(October22, stored.HeldOn);
        Assert.Equal(90, stored.TotalSpeakingSeconds);
        Assert.Equal(40, stored.TotalWords);
        var byPerson = new Dictionary<string, string> { ["s1"] = sarah.Id.ToString("D"), ["s2"] = tom.Id.ToString("D"), ["s3"] = bea.Id.ToString("D") };
        Assert.Equal(
            TurnTaking.Participants.Select(p => p with { ParticipantId = byPerson[p.ParticipantId] }).OrderBy(p => p.ParticipantId),
            stored.People);
    }

    [Fact]
    public async Task Save_StoresLensVersionModelUsageAndFindingsWithoutRationale()
    {
        var stored = await SaveAndReadAsync(Session());

        var run = Assert.Single(stored.LensRuns);
        Assert.Equal(("action-modes", 2, "claude-sonnet-5-5", LensStatus.Completed), (run.LensId, run.LensVersion, run.Model, run.Status));
        Assert.Equal((1, 1, 1), (run.Attempts, run.DroppedFindings, run.DroppedForWording));
        Assert.Equal(new LensUsage(2680, 2317, 0, 641), run.Usage);
        Assert.Equal(2, run.Findings.Count);
        var move = run.Findings.Single(f => f.Code == "move");
        Assert.Equal((FindingConfidence.High, sarah.Id), (move.Confidence, Assert.Single(move.People)));
        Assert.Equal(["u0002", "u0001"], run.Findings.Single(f => f.Code == "follow").Evidence);
        Assert.Null(run.AnsweredModel);
    }

    [Fact]
    public async Task Save_TranscriptWithNoSpeakers_StoresNoHeadCount()
    {
        var empty = Session(people: new Dictionary<string, Guid>(), lenses: []) with { TurnTaking = new TurnTakingResult(0, 0, [], []) };

        var stored = await SaveAndReadAsync(empty);

        Assert.Empty(stored.People);
        using var command = database.Connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM session WHERE people IS NULL";
        Assert.Equal(1L, await command.ExecuteScalarAsync(Token));
    }

    [Fact]
    public async Task Save_StoresTheModelThatAnswered()
    {
        var answered = ActionModesResult(Move) with { Model = "claude-sonnet-5-5", AnsweredModel = "claude-opus-4-8" };

        var stored = await SaveAndReadAsync(Session(lenses: [(ActionModes, answered)]));

        var run = Assert.Single(stored.LensRuns);
        Assert.Equal(("claude-sonnet-5-5", "claude-opus-4-8"), (run.Model, run.AnsweredModel));
    }

    [Fact]
    public async Task Pairs_AreCountedPerOrderedPair()
    {
        var stored = await SaveAndReadAsync(Session());

        Assert.Equal(
            new[] { new StoredPair(sarah.Id, tom.Id, 2), new StoredPair(sarah.Id, bea.Id, 1) }.OrderBy(p => p.To.ToString("D")),
            stored.Pairs);
    }

    [Fact]
    public async Task Pairs_NeedPairsConsentFromBothPeople()
    {
        // Sarah and Tom consented to pairs; Bea did not, so Sarah → Bea is not stored.
        var stored = await SaveAndReadAsync(Session(pairs: ["s1", "s2"]));

        Assert.Equal([new StoredPair(sarah.Id, tom.Id, 2)], stored.Pairs);
    }

    [Fact]
    public async Task SavingTheSameTranscriptAgain_ReplacesItsResults()
    {
        var first = await ResultStore.SaveAsync(database, alpha, Session(), Token);

        var second = await ResultStore.SaveAsync(database, alpha, Session(lenses: [(ActionModes, ActionModesResult(Move))]), Token);

        Assert.False(first.Replaced);
        Assert.True(second.Replaced);
        Assert.Equal(first.SessionId, second.SessionId);
        var stored = (await ResultStore.ReadSessionAsync(database, alpha, second.SessionId, Token))!;
        Assert.Equal(3, stored.People.Count);
        Assert.Equal(2, stored.Pairs.Count);
        Assert.Equal("move", Assert.Single(Assert.Single(stored.LensRuns).Findings).Code);
    }

    [Fact]
    public async Task RunWithoutALens_KeepsThatLensesEarlierResults()
    {
        var first = await ResultStore.SaveAsync(database, alpha, Session(), Token);

        await ResultStore.SaveAsync(database, alpha, Session(lenses: []), Token);

        var stored = (await ResultStore.ReadSessionAsync(database, alpha, first.SessionId, Token))!;
        Assert.Equal(2, Assert.Single(stored.LensRuns).Findings.Count);
    }

    [Fact]
    public async Task SkippedLens_IsStoredWithoutItsReasonOrUsage()
    {
        var skipped = new LensResult("action-modes", LensStatus.Skipped, [], 0, 0, "The lens needs role_profile consent from everyone; missing for Bea Novak.");

        var stored = await SaveAndReadAsync(Session(lenses: [(ActionModes, skipped)]));

        var run = Assert.Single(stored.LensRuns);
        // The reason names people, so it stays in the report only.
        Assert.Equal(LensStatus.Skipped, run.Status);
        Assert.Null(run.Usage);
        Assert.Empty(run.Findings);
    }

    [Fact]
    public async Task Rerun_KeepsTheMeetingDateUnlessOneIsGiven()
    {
        await ResultStore.SaveAsync(database, alpha, Session(), Token);

        var kept = await ResultStore.SaveAsync(database, alpha, Session() with { HeldOn = null }, Token);
        var moved = await ResultStore.SaveAsync(database, alpha, Session() with { HeldOn = new DateOnly(2026, 10, 15) }, Token);

        Assert.Equal(October22, kept.HeldOn);
        Assert.Equal(new DateOnly(2026, 10, 15), moved.HeldOn);
        Assert.Equal(new DateOnly(2026, 10, 15), (await ResultStore.ReadSessionAsync(database, alpha, moved.SessionId, Token))!.HeldOn);
    }

    [Fact]
    public async Task NewSessionWithoutADate_IsDatedToday()
    {
        var saved = await ResultStore.SaveAsync(database, alpha, Session() with { HeldOn = null }, Token);

        Assert.Equal(DateOnly.FromDateTime(DateTime.Now), saved.HeldOn);
    }

    [Fact]
    public async Task Withdrawal_DeletesAFindingThatAlsoNamesSomeoneElse()
    {
        var shared = new LensFinding("oppose", ["s1", "s2"], ["u0003"], "Opposes it together.", FindingConfidence.Low);
        var saved = await ResultStore.SaveAsync(database, alpha, Session(lenses: [(ActionModes, ActionModesResult(shared, Follow))]), Token);

        await ConsentStore.WithdrawAsync(database, alpha, sarah,
            new NewConsent(ConsentMethod.Withdrawal, new HashSet<ConsentScope>(), October22, "coach"), Token);

        var findings = (await ResultStore.ReadSessionAsync(database, alpha, saved.SessionId, Token))!.LensRuns[0].Findings;
        Assert.Equal(["follow"], findings.Select(f => f.Code));
    }

    [Fact]
    public async Task DifferentTranscripts_AreDifferentSessions()
    {
        var first = await ResultStore.SaveAsync(database, alpha, Session("abc123"), Token);
        var second = await ResultStore.SaveAsync(database, alpha, Session("def456"), Token);

        Assert.NotEqual(first.SessionId, second.SessionId);
        Assert.Equal(first.SessionId, await ResultStore.FindSessionAsync(database, alpha, "abc123", Token));
        Assert.Null(await ResultStore.FindSessionAsync(database, alpha, "nope", Token));
    }

    [Fact]
    public async Task ParticipantWithoutAPerson_IsRejectedAndNothingIsStored()
    {
        var broken = Session() with { PersonIds = new Dictionary<string, Guid> { ["s1"] = sarah.Id } };

        await Assert.ThrowsAsync<ArgumentException>(() => ResultStore.SaveAsync(database, alpha, broken, Token));

        Assert.Null(await ResultStore.FindSessionAsync(database, alpha, "abc123", Token));
    }

    [Fact]
    public async Task Withdrawal_DeletesTheirRowsAndKeepsTeamTotalsAndOthers()
    {
        var saved = await ResultStore.SaveAsync(database, alpha, Session(), Token);

        var (record, deleted) = await ConsentStore.WithdrawAsync(database, alpha, sarah,
            new NewConsent(ConsentMethod.Withdrawal, new HashSet<ConsentScope>(), October22, "coach"), Token);

        Assert.Equal(ConsentMethod.Withdrawal, record.Method);
        Assert.Equal(new HistoryDeleted(Sessions: 1, Pairs: 2, Findings: 1, Patterns: 0, Suggestions: 0), deleted);
        var stored = (await ResultStore.ReadSessionAsync(database, alpha, saved.SessionId, Token))!;
        Assert.Equal(90, stored.TotalSpeakingSeconds);
        Assert.DoesNotContain(stored.People, p => p.ParticipantId == sarah.Id.ToString("D"));
        Assert.Equal(2, stored.People.Count);
        Assert.Empty(stored.Pairs);
        Assert.Equal("follow", Assert.Single(Assert.Single(stored.LensRuns).Findings).Code);
    }

    [Fact]
    public async Task SaveAfterAWithdrawalDuringTheRun_StoresNothingAboutThatPerson()
    {
        // The run read consent before Sarah withdrew; its save must not bring her rows back. A finding she shares
        // with Tom is dropped too: it is about her.
        await ConsentStore.WithdrawAsync(database, alpha, sarah,
            new NewConsent(ConsentMethod.Withdrawal, new HashSet<ConsentScope>(), October22, "coach"), Token);
        var shared = new LensFinding("oppose", ["s1", "s2"], ["u0003"], "Opposes it together.", FindingConfidence.Low);

        var stored = await SaveAndReadAsync(Session(lenses: [(ActionModes, ActionModesResult(Move, Follow, shared))]));

        Assert.DoesNotContain(stored.People, p => p.ParticipantId == sarah.Id.ToString("D"));
        Assert.Equal(2, stored.People.Count);
        Assert.Empty(stored.Pairs);
        var run = Assert.Single(stored.LensRuns);
        Assert.Equal(["follow"], run.Findings.Select(f => f.Code));
        // Intended: session totals stay as anonymous team totals (architecture.md, Consent).
        Assert.Equal(90, stored.TotalSpeakingSeconds);
    }

    [Fact]
    public async Task Merge_MovesResultsToThePersonKept()
    {
        var duplicate = await PersonStore.CreateAsync(database, alpha, "S. Chen", "S. Chen", Token);
        var withDuplicate = Session() with
        {
            PersonIds = new Dictionary<string, Guid> { ["s1"] = duplicate.Id, ["s2"] = tom.Id, ["s3"] = bea.Id },
        };
        var saved = await ResultStore.SaveAsync(database, alpha, withDuplicate, Token);

        await PersonStore.MergeAsync(database, alpha, duplicate, sarah, Token);

        var stored = (await ResultStore.ReadSessionAsync(database, alpha, saved.SessionId, Token))!;
        Assert.Contains(stored.People, p => p.ParticipantId == sarah.Id.ToString("D"));
        Assert.All(stored.Pairs, p => Assert.Equal(sarah.Id, p.From));
        Assert.Equal(sarah.Id, Assert.Single(stored.LensRuns[0].Findings.Single(f => f.Code == "move").People));
    }

    [Fact]
    public async Task FailedLens_KeepsTheEarlierStoredRun()
    {
        // The API failed this time; a temporary outage must not wipe a good earlier result (Step 6, C1).
        await ResultStore.SaveAsync(database, alpha, Session(), Token);
        var failed = new LensResult("action-modes", LensStatus.Failed, [], 0, 1, "The API call failed with HTTP 529 (overloaded) after retrying.");

        var outcome = await ResultStore.SaveAsync(database, alpha, Session(lenses: [(ActionModes, failed)]), Token);
        var stored = (await ResultStore.ReadSessionAsync(database, alpha, outcome.SessionId, Token))!;

        Assert.Equal(["action-modes"], outcome.KeptLensRuns);
        var run = Assert.Single(stored.LensRuns);
        Assert.Equal(LensStatus.Completed, run.Status);
        Assert.Equal(2, run.Findings.Count);
    }

    [Fact]
    public async Task FailedLensWithNoEarlierRun_KeepsNothing()
    {
        var failed = new LensResult("action-modes", LensStatus.Failed, [], 0, 1, "The API call failed with HTTP 529 (overloaded) after retrying.");

        var outcome = await ResultStore.SaveAsync(database, alpha, Session(lenses: [(ActionModes, failed)]), Token);

        Assert.Empty(outcome.KeptLensRuns);
        Assert.Empty((await ResultStore.ReadSessionAsync(database, alpha, outcome.SessionId, Token))!.LensRuns);
    }

    private static readonly LensResult Inconclusive = new("action-modes", LensStatus.Inconclusive, [], 0, 2, "Chunk 5 of 8 (utterances 601–750 of 1200): cut off.");

    [Fact]
    public async Task InconclusiveLens_KeepsAnEarlierCompletedRun()
    {
        // One cut-off chunk on a re-run must not wipe good results, as a failed call doesn't (M4 close).
        await ResultStore.SaveAsync(database, alpha, Session(), Token);

        var outcome = await ResultStore.SaveAsync(database, alpha, Session(lenses: [(ActionModes, Inconclusive)]), Token);

        Assert.Equal(["action-modes"], outcome.KeptLensRuns);
        var run = Assert.Single((await ResultStore.ReadSessionAsync(database, alpha, outcome.SessionId, Token))!.LensRuns);
        Assert.Equal((LensStatus.Completed, 2), (run.Status, run.Findings.Count));
    }

    [Fact]
    public async Task InconclusiveLensWithNoEarlierCompletedRun_IsStoredAsInconclusive()
    {
        var outcome = await ResultStore.SaveAsync(database, alpha, Session(lenses: [(ActionModes, Inconclusive)]), Token);

        Assert.Empty(outcome.KeptLensRuns);
        Assert.Equal(LensStatus.Inconclusive, Assert.Single((await ResultStore.ReadSessionAsync(database, alpha, outcome.SessionId, Token))!.LensRuns).Status);
    }

    [Fact]
    public async Task FailedLensAfterAnInconclusiveRun_KeepsNothing_SoNoResultsArePromised()
    {
        await ResultStore.SaveAsync(database, alpha, Session(lenses: [(ActionModes, Inconclusive)]), Token);
        var failed = new LensResult("action-modes", LensStatus.Failed, [], 0, 1, "The API call failed with HTTP 529 (overloaded) after retrying.", CanRetry: true);

        var outcome = await ResultStore.SaveAsync(database, alpha, Session(lenses: [(ActionModes, failed)]), Token);

        Assert.Empty(outcome.KeptLensRuns);
    }

    private static readonly LensDefinition Replies = ActionModes with
    {
        Id = "reply-relations",
        Codes = ["builds_on", "challenges"],
        ConsentScope = ConsentScope.Pairs,
        Shape = FindingShape.Replies,
    };

    private static LensFinding Reply(string code, string from, string to, string utterance, string target) =>
        new(code, [from, to], [utterance, target], "r", FindingConfidence.High);

    // Tom builds on Sarah twice and Sarah challenges Tom once; Bea builds on Tom.
    private static readonly LensFinding[] RepliesInSession =
    [
        Reply("builds_on", "s2", "s1", "u0002", "u0001"),
        Reply("challenges", "s1", "s2", "u0003", "u0002"),
        Reply("builds_on", "s2", "s1", "u0005", "u0004"),
        Reply("builds_on", "s3", "s2", "u0006", "u0005"),
    ];

    private SessionToStore ReplySession(IReadOnlyDictionary<string, Guid>? people = null, params string[] pairs) =>
        Session(lenses: [(Replies, new LensResult("reply-relations", LensStatus.Completed, RepliesInSession, 0, 1, null))], people: people, pairs: pairs);

    private async Task ConsentToPairsAsync(params Person[] people)
    {
        foreach (var person in people)
        {
            await ConsentStore.AddAsync(database, alpha, person,
                new NewConsent(ConsentMethod.Verbal, new HashSet<ConsentScope> { ConsentScope.Group, ConsentScope.Pairs }, October22, "coach", Statement: "Yes."), Token);
        }
    }

    private async Task<List<(Guid From, Guid To, string Code, int Count)>> ReplyCountsAsync(Guid sessionId) =>
        [.. (await ResultStore.ReplyCountsAsync(database, alpha, sessionId, Replies, Token)).Select(r => (r.From, r.To, r.Code, r.Count))];

    [Fact]
    public async Task Replies_KeepWhoRepliedToWhom()
    {
        await ConsentToPairsAsync(sarah, tom, bea);
        var saved = await ResultStore.SaveAsync(database, alpha, ReplySession(), Token);

        var stored = (await ResultStore.ReadSessionAsync(database, alpha, saved.SessionId, Token))!;

        Assert.Equal(
            [[tom.Id, sarah.Id], [sarah.Id, tom.Id], [tom.Id, sarah.Id], [bea.Id, tom.Id]],
            Assert.Single(stored.LensRuns).Findings.OrderBy(f => f.Evidence[0], StringComparer.Ordinal).Select(f => f.People));
        Assert.Equal(
            new[] { (tom.Id, sarah.Id, "builds_on", 2), (sarah.Id, tom.Id, "challenges", 1), (bea.Id, tom.Id, "builds_on", 1) }
                .OrderBy(r => r.Item1.ToString("D"), StringComparer.Ordinal).ThenBy(r => r.Item2.ToString("D"), StringComparer.Ordinal)
                .ThenBy(r => r.Item3, StringComparer.Ordinal),
            await ReplyCountsAsync(saved.SessionId));
    }

    [Fact]
    public async Task ReplyCounts_LeaveOutOtherLenses()
    {
        // An action-modes act that names two people is not a reply, and its lens isn't the one asked for.
        await ConsentToPairsAsync(sarah, tom, bea);
        var shared = new LensFinding("move", ["s1", "s2"], ["u0003"], "Proposes it together.", FindingConfidence.Low);
        var saved = await ResultStore.SaveAsync(database, alpha, Session(lenses: [(ActionModes, ActionModesResult(Move, shared))]), Token);

        Assert.Empty(await ReplyCountsAsync(saved.SessionId));
    }

    [Fact]
    public async Task ReplyCounts_ForAnActLens_Throw()
    {
        var saved = await ResultStore.SaveAsync(database, alpha, Session(), Token);

        await Assert.ThrowsAsync<ArgumentException>(() => ResultStore.ReplyCountsAsync(database, alpha, saved.SessionId, ActionModes, Token));
    }

    [Fact]
    public async Task ReplyFinding_NamingSomeoneWithoutPairsConsent_IsNotStored()
    {
        // Bea isn't in PairsConsented: like her interruption pairs, her reply to Tom is left out.
        await ConsentToPairsAsync(sarah, tom, bea);
        var saved = await ResultStore.SaveAsync(database, alpha, ReplySession(pairs: ["s1", "s2"]), Token);

        var stored = (await ResultStore.ReadSessionAsync(database, alpha, saved.SessionId, Token))!;

        Assert.Equal(3, Assert.Single(stored.LensRuns).Findings.Count);
        Assert.DoesNotContain(await ReplyCountsAsync(saved.SessionId), r => r.From == bea.Id);
    }

    [Fact]
    public async Task ReplyCounts_LeaveOutPeopleWhoseCurrentConsentDropsPairs()
    {
        await ConsentToPairsAsync(sarah, tom, bea);
        var saved = await ResultStore.SaveAsync(database, alpha, ReplySession(), Token);

        await ConsentStore.AddAsync(database, alpha, sarah,
            new NewConsent(ConsentMethod.Verbal, new HashSet<ConsentScope> { ConsentScope.Group }, October22, "coach", Statement: "Group only now."), Token);

        Assert.Equal([(bea.Id, tom.Id, "builds_on", 1)], await ReplyCountsAsync(saved.SessionId));
    }

    [Fact]
    public async Task Withdrawal_DeletesTheirRepliesBothWays()
    {
        await ConsentToPairsAsync(sarah, tom, bea);
        var saved = await ResultStore.SaveAsync(database, alpha, ReplySession(), Token);

        await ConsentStore.WithdrawAsync(database, alpha, sarah,
            new NewConsent(ConsentMethod.Withdrawal, new HashSet<ConsentScope>(), October22, "coach"), Token);

        Assert.Equal([(bea.Id, tom.Id, "builds_on", 1)], await ReplyCountsAsync(saved.SessionId));
    }

    [Fact]
    public async Task Merge_KeepsWhoRepliedToWhom()
    {
        var duplicate = await PersonStore.CreateAsync(database, alpha, "S. Chen", "S. Chen", Token);
        await ConsentToPairsAsync(sarah, tom, bea, duplicate);
        var saved = await ResultStore.SaveAsync(database, alpha,
            ReplySession(new Dictionary<string, Guid> { ["s1"] = duplicate.Id, ["s2"] = tom.Id, ["s3"] = bea.Id }), Token);

        await PersonStore.MergeAsync(database, alpha, duplicate, sarah, Token);

        var counts = await ReplyCountsAsync(saved.SessionId);
        Assert.Contains((tom.Id, sarah.Id, "builds_on", 2), counts);
        Assert.Contains((sarah.Id, tom.Id, "challenges", 1), counts);
    }

    [Fact]
    public async Task Merge_BothInOneStoredSession_IsRefusedAndChangesNothing()
    {
        await ResultStore.SaveAsync(database, alpha, Session(), Token);

        var ex = await Assert.ThrowsAsync<MergeConflictException>(() => PersonStore.MergeAsync(database, alpha, sarah, tom, Token));

        Assert.Contains("P1 (Sarah Chen) and P2 (Tom Ruiz) both appear in 1 stored session", ex.Message, StringComparison.Ordinal);
        Assert.Equal(3, (await PersonStore.ListAsync(database, alpha, Token)).Count);
    }

    private static readonly LensDefinition ActionModesWithDetectors = ActionModes with { Patterns = ["action-modes.untested_agreement", "action-modes.unanswered_proposals"] };

    // Tom speaks first in the compliance run, so he comes before Sarah; Bea and Tom are in the ignoring run.
    private static readonly DetectedPattern Compliance = new("action-modes.untested_agreement", ["u0002", "u0003", "u0004"], ["s2", "s1"]);
    private static readonly DetectedPattern Ignoring = new("action-modes.unanswered_proposals", ["u0005", "u0006"], ["s3", "s2"]);

    private SessionToStore PatternSession(
        IReadOnlyDictionary<string, Guid>? people = null, LensDefinition? lens = null, string[]? pairs = null, params DetectedPattern[] patterns) =>
        Session(
            lenses: [(lens ?? ActionModesWithDetectors, ActionModesResult(Move, Follow) with { Patterns = patterns.Length == 0 ? [Compliance, Ignoring] : patterns })],
            people: people, pairs: pairs ?? []);

    private static List<(string Detector, IReadOnlyList<string> Utterances, IReadOnlyList<Guid> People)> Patterns(StoredSession stored) =>
        [.. Assert.Single(stored.LensRuns).Patterns.Select(p => (p.Detector, p.Utterances, p.People))];

    [Fact]
    public async Task Patterns_AreStoredWithTheirUtterancesAndPeopleInOrder()
    {
        var stored = await SaveAndReadAsync(PatternSession());

        var patterns = Patterns(stored);
        Assert.Equal(2, patterns.Count);
        Assert.Equal(["action-modes.untested_agreement", "action-modes.unanswered_proposals"], patterns.Select(p => p.Detector));
        Assert.Equal(["u0002", "u0003", "u0004"], patterns[0].Utterances);
        Assert.Equal([tom.Id, sarah.Id], patterns[0].People);
        Assert.Equal([bea.Id, tom.Id], patterns[1].People);
        Assert.True(Assert.Single(stored.LensRuns).PatternsComplete);
    }

    [Fact]
    public async Task LensWithDetectorsThatFoundNone_IsCompleteWithNoPatterns()
    {
        var stored = await SaveAndReadAsync(Session(lenses: [(ActionModesWithDetectors, ActionModesResult(Move, Follow))]));

        var run = Assert.Single(stored.LensRuns);
        Assert.Equal((true, 0), (run.PatternsComplete, run.Patterns.Count));
    }

    [Fact]
    public async Task LensWithoutDetectors_OrNotCompleted_HasNoCompleteness()
    {
        var withoutDetectors = await SaveAndReadAsync(Session());
        var inconclusive = await SaveAndReadAsync(Session("def456", lenses: [(ActionModesWithDetectors, Inconclusive)]));

        Assert.Null(Assert.Single(withoutDetectors.LensRuns).PatternsComplete);
        Assert.Null(Assert.Single(inconclusive.LensRuns).PatternsComplete);
    }

    [Fact]
    public async Task RerunOfTheLens_ReplacesItsPatterns()
    {
        await ResultStore.SaveAsync(database, alpha, PatternSession(), Token);

        var stored = await SaveAndReadAsync(PatternSession(patterns: Ignoring));

        Assert.Equal(["action-modes.unanswered_proposals"], Patterns(stored).Select(p => p.Detector));
    }

    [Fact]
    public async Task InconclusiveRerun_KeepsTheEarlierRunsPatterns()
    {
        await ResultStore.SaveAsync(database, alpha, PatternSession(), Token);

        var stored = await SaveAndReadAsync(Session(lenses: [(ActionModesWithDetectors, Inconclusive)]));

        Assert.Equal(2, Patterns(stored).Count);
    }

    [Fact]
    public async Task PatternNamingSomeoneWhoWithdrewDuringTheRun_IsNotStored()
    {
        await ConsentStore.WithdrawAsync(database, alpha, sarah,
            new NewConsent(ConsentMethod.Withdrawal, new HashSet<ConsentScope>(), October22, "coach"), Token);

        var stored = await SaveAndReadAsync(PatternSession());

        Assert.Equal(["action-modes.unanswered_proposals"], Patterns(stored).Select(p => p.Detector));
        Assert.False(Assert.Single(stored.LensRuns).PatternsComplete);
    }

    [Fact]
    public async Task PatternOfAPairsLens_NamingSomeoneWithoutPairsConsent_IsNotStored()
    {
        // Bea isn't in PairsConsented, so the ignoring run she speaks in is left out, like her findings would be.
        var stored = await SaveAndReadAsync(PatternSession(lens: ActionModesWithDetectors with { ConsentScope = ConsentScope.Pairs }, pairs: ["s1", "s2"]));

        Assert.Equal(["action-modes.untested_agreement"], Patterns(stored).Select(p => p.Detector));
        Assert.False(Assert.Single(stored.LensRuns).PatternsComplete);
    }

    [Fact]
    public async Task Withdrawal_DeletesEveryPatternThatNamesThem()
    {
        var saved = await ResultStore.SaveAsync(database, alpha, PatternSession(), Token);

        var (_, deleted) = await ConsentStore.WithdrawAsync(database, alpha, sarah,
            new NewConsent(ConsentMethod.Withdrawal, new HashSet<ConsentScope>(), October22, "coach"), Token);

        Assert.Equal(1, deleted.Patterns);
        var stored = (await ResultStore.ReadSessionAsync(database, alpha, saved.SessionId, Token))!;
        Assert.Equal(["action-modes.unanswered_proposals"], Patterns(stored).Select(p => p.Detector));
        Assert.False(Assert.Single(stored.LensRuns).PatternsComplete);
    }

    [Fact]
    public async Task Withdrawal_OfSomeoneInNoPattern_KeepsTheRunComplete()
    {
        var other = await PersonStore.CreateAsync(database, alpha, "Dana Ito", "Dana Ito", Token);
        var saved = await ResultStore.SaveAsync(database, alpha, PatternSession(), Token);

        await ConsentStore.WithdrawAsync(database, alpha, other,
            new NewConsent(ConsentMethod.Withdrawal, new HashSet<ConsentScope>(), October22, "coach"), Token);

        var stored = (await ResultStore.ReadSessionAsync(database, alpha, saved.SessionId, Token))!;
        Assert.True(Assert.Single(stored.LensRuns).PatternsComplete);
    }

    [Fact]
    public async Task Merge_MovesPatternsToThePersonKept()
    {
        var duplicate = await PersonStore.CreateAsync(database, alpha, "S. Chen", "S. Chen", Token);
        var saved = await ResultStore.SaveAsync(database, alpha,
            PatternSession(new Dictionary<string, Guid> { ["s1"] = duplicate.Id, ["s2"] = tom.Id, ["s3"] = bea.Id }), Token);

        await PersonStore.MergeAsync(database, alpha, duplicate, sarah, Token);

        var stored = (await ResultStore.ReadSessionAsync(database, alpha, saved.SessionId, Token))!;
        Assert.Equal([tom.Id, sarah.Id], Patterns(stored)[0].People);
    }

    [Fact]
    public async Task Merge_BothInOneKeptPattern_IsRefused()
    {
        // The pattern was kept from an earlier run in which Sarah's duplicate spoke; the speakers were linked again since,
        // so only the pattern still has them both.
        var duplicate = await PersonStore.CreateAsync(database, alpha, "S. Chen", "S. Chen", Token);
        await ResultStore.SaveAsync(database, alpha, Session(
            lenses: [(ActionModesWithDetectors, ActionModesResult() with { Patterns = [Compliance] })],
            people: new Dictionary<string, Guid> { ["s1"] = duplicate.Id, ["s2"] = sarah.Id, ["s3"] = bea.Id }), Token);
        await ResultStore.SaveAsync(database, alpha, Session(lenses: [(ActionModesWithDetectors, Inconclusive)]), Token);

        var ex = await Assert.ThrowsAsync<MergeConflictException>(() => PersonStore.MergeAsync(database, alpha, duplicate, sarah, Token));

        Assert.Contains("both appear in 1 stored session,", ex.Message, StringComparison.Ordinal);
    }
}
