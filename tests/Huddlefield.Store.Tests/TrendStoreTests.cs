using Huddlefield.Core;

namespace Huddlefield.Store.Tests;

public sealed class TrendStoreTests : IAsyncLifetime
{
    private static readonly LensDefinition ActionModes = new(
        "action-modes", "claude-sonnet-5-5", "medium", "p", "{}", LensRequirements.None, "Action modes", ["move", "follow"], ConsentScope.RoleProfile, 2);

    private readonly TempDatabase temp = new();
    private StoreDatabase database = null!;
    private Workspace alpha = null!;
    private Person sarah = null!;
    private Person tom = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        database = await StoreDatabase.OpenAsync(temp.Path, Token);
        alpha = await WorkspaceStore.CreateAsync(database, "Alpha", Token);
        sarah = await PersonStore.CreateAsync(database, alpha, "Sarah Chen", "Sarah Chen", Token);
        tom = await PersonStore.CreateAsync(database, alpha, "Tom Ruiz", "Tom Ruiz", Token);
    }

    public async ValueTask DisposeAsync()
    {
        await database.DisposeAsync();
        temp.Dispose();
    }

    // One stored meeting: Sarah talks `share` of the time and makes `moves` moves; Tom follows once.
    private Task<SaveOutcome> SaveAsync(int day, double share, int moves, int given = 0, bool withLens = true, string? answeredModel = null)
    {
        var turnTaking = new TurnTakingResult(100, 50,
            [
                new ParticipantTurnTaking("s1", share * 100, share, 30, 0.6, 8, given, 0, 1),
                new ParticipantTurnTaking("s2", (1 - share) * 100, 1 - share, 20, 0.4, 6, 0, given, 0),
            ],
            [.. Enumerable.Range(0, given).Select(i => new Interruption($"u{i:0000}", "s1", "s2", i))]);
        LensFinding[] findings =
        [
            .. Enumerable.Range(1, moves).Select(i => new LensFinding("move", ["s1"], [$"u{i:0000}"], "r", FindingConfidence.High)),
            new LensFinding("follow", ["s2"], ["u0099"], "r", FindingConfidence.High),
        ];
        var session = new SessionToStore($"sha-{day}", $"sync-{day:00}.vtt", new DateOnly(2026, 10, day), turnTaking,
            new Dictionary<string, Guid> { ["s1"] = sarah.Id, ["s2"] = tom.Id }, new HashSet<string>(),
            withLens ? [(ActionModes, new LensResult("action-modes", LensStatus.Completed, findings, 0, 1, null, AnsweredModel: answeredModel))] : []);
        return ResultStore.SaveAsync(database, alpha, session, Token);
    }

    [Fact]
    public async Task History_HasOneRowPerSessionInMeetingDateOrder()
    {
        // Stored out of order; read back by meeting date.
        await SaveAsync(15, 0.6, 5);
        await SaveAsync(1, 0.7, 4, given: 2);
        await SaveAsync(8, 0.5, 6, withLens: false);

        var history = await TrendStore.PersonHistoryAsync(database, alpha, sarah, Token);

        Assert.Equal([1, 8, 15], history.Select(h => h.HeldOn.Day));
        Assert.Equal(["sync-01.vtt", "sync-08.vtt", "sync-15.vtt"], history.Select(h => h.Source));
        Assert.All(history, h => Assert.Equal(2, h.People));
        Assert.Equal(0.7, history[0].SpeakingShare);
        Assert.Equal((8, 2, 0, 1), (history[0].Turns, history[0].InterruptionsGiven, history[0].InterruptionsReceived, history[0].Questions));
        var actionModes = Assert.Single(history[0].Lenses);
        Assert.Equal(("action-modes", 2, 4, "claude-sonnet-5-5"), (actionModes.LensId, actionModes.LensVersion, actionModes.Total, actionModes.Model));
        Assert.Equal(4, actionModes.Codes["move"]);
        Assert.False(actionModes.Codes.ContainsKey("follow"));
        Assert.Empty(history[1].Lenses);
    }

    [Fact]
    public async Task AFindingAboutTwoPeople_IsNotEitherPersonsAct()
    {
        // Sarah dismisses Tom's point: a reply names both, but it is nobody's act on its own (rule 4).
        var replies = ActionModes with { Id = "reply-relations", Codes = ["dismisses"], ConsentScope = ConsentScope.Pairs, Shape = FindingShape.Replies };
        var turnTaking = new TurnTakingResult(100, 50,
            [new ParticipantTurnTaking("s1", 50, 0.5, 30, 0.6, 8, 0, 0, 0), new ParticipantTurnTaking("s2", 50, 0.5, 20, 0.4, 6, 0, 0, 0)], []);
        var session = new SessionToStore("sha-reply", "reply.vtt", new DateOnly(2026, 10, 1), turnTaking,
            new Dictionary<string, Guid> { ["s1"] = sarah.Id, ["s2"] = tom.Id }, new HashSet<string> { "s1", "s2" },
            [(replies, new LensResult("reply-relations", LensStatus.Completed, [new LensFinding("dismisses", ["s1", "s2"], ["u0002", "u0001"], "r", FindingConfidence.High)], 0, 1, null))]);
        await ResultStore.SaveAsync(database, alpha, session, Token);

        // A replies lens is left out of person trends as a whole, so it never reads as "made no replies".
        foreach (var person in new[] { sarah, tom })
        {
            Assert.Empty(Assert.Single(await TrendStore.PersonHistoryAsync(database, alpha, person, Token)).Lenses);
        }
    }

    [Fact]
    public async Task FourStoredSessions_GiveTheExpectedPatterns()
    {
        await SaveAsync(1, 0.8, 5, given: 2);
        await SaveAsync(8, 0.82, 6, given: 2);
        await SaveAsync(15, 0.78, 5, given: 3);
        await SaveAsync(22, 0.85, 7, given: 2);

        var lines = TrendRules.Evaluate(await TrendStore.PersonHistoryAsync(database, alpha, sarah, Token));

        Assert.Equal(
            [
                "Speaks well above an even share: 4 sessions in a row (78–85 % vs an even 50 %).",
                "Interrupts others: 4 sessions in a row (2–3 times per session).",
                "Most coded acts are 'move' (action-modes v2, claude-sonnet-5-5): 4 coded sessions in a row (100 % of coded acts).",
            ],
            lines.Select(l => l.Description));
        Assert.All(lines, l => Assert.Equal(TrendStrength.Pattern, l.Strength));
        var tomsLines = TrendRules.Evaluate(await TrendStore.PersonHistoryAsync(database, alpha, tom, Token));
        Assert.Contains("Is interrupted: 4 sessions in a row (2–3 times per session).", tomsLines.Select(l => l.Description));
    }

    [Fact]
    public async Task ActMix_IsComparedOnlyWithinTheModelThatAnswered()
    {
        // The latest run was answered by a refusal fallback: the earlier sessions' codes are not comparable with it.
        await SaveAsync(1, 0.5, 5);
        await SaveAsync(8, 0.5, 5);
        await SaveAsync(15, 0.5, 5, answeredModel: "claude-opus-4-8");

        var history = await TrendStore.PersonHistoryAsync(database, alpha, sarah, Token);
        var line = Assert.Single(TrendRules.Evaluate(history), l => l.Description.StartsWith("Most coded acts", StringComparison.Ordinal));

        Assert.Equal(["claude-sonnet-5-5", "claude-sonnet-5-5", "claude-opus-4-8"], history.Select(h => Assert.Single(h.Lenses).Model));
        Assert.Equal("Most coded acts are 'move' (action-modes v2, claude-opus-4-8): latest coded session (100 % of coded acts).", line.Description);
    }

    [Fact]
    public async Task TwoStoredSessions_GiveOnlyEmerging()
    {
        await SaveAsync(1, 0.8, 5, given: 2);
        await SaveAsync(8, 0.82, 6, given: 2);

        var lines = TrendRules.Evaluate(await TrendStore.PersonHistoryAsync(database, alpha, sarah, Token));

        Assert.Equal(3, lines.Count);
        Assert.All(lines, l => Assert.Equal(TrendStrength.Emerging, l.Strength));
    }

    [Fact]
    public async Task Rerun_DoesNotCountTheSessionTwice()
    {
        await SaveAsync(1, 0.8, 5);
        await SaveAsync(1, 0.8, 5);

        Assert.Single(await TrendStore.PersonHistoryAsync(database, alpha, sarah, Token));
    }

    [Fact]
    public async Task AfterWithdrawal_ThePersonHasNoHistory()
    {
        await SaveAsync(1, 0.8, 5);
        await ConsentStore.WithdrawAsync(database, alpha, sarah,
            new NewConsent(ConsentMethod.Withdrawal, new HashSet<ConsentScope>(), new DateOnly(2026, 10, 2), "coach"), Token);

        Assert.Empty(await TrendStore.PersonHistoryAsync(database, alpha, sarah, Token));
        Assert.Single(await TrendStore.PersonHistoryAsync(database, alpha, tom, Token));
    }

    // A meeting of Sarah, Tom and a third person; Tom talks `tomsShare` of the time.
    private async Task<Person> SaveThreeAsync(Person third, int day, double tomsShare, string? sha = null)
    {
        var rest = (1 - tomsShare) / 2;
        var turnTaking = new TurnTakingResult(100, 60,
            [
                new ParticipantTurnTaking("s1", rest * 100, rest, 20, 0.4, 5, 0, 0, 0),
                new ParticipantTurnTaking("s2", tomsShare * 100, tomsShare, 10, 0.2, 2, 0, 0, 0),
                new ParticipantTurnTaking("s3", rest * 100, rest, 20, 0.4, 5, 0, 0, 0),
            ], []);
        await ResultStore.SaveAsync(database, alpha, new SessionToStore(sha ?? $"sha-three-{day}", $"three-{day:00}.vtt", new DateOnly(2026, 10, day),
            turnTaking, new Dictionary<string, Guid> { ["s1"] = sarah.Id, ["s2"] = tom.Id, ["s3"] = third.Id }, new HashSet<string>(), []), Token);
        return third;
    }

    private async Task WithdrawAsync(Person person) => await ConsentStore.WithdrawAsync(database, alpha, person,
        new NewConsent(ConsentMethod.Withdrawal, new HashSet<ConsentScope>(), new DateOnly(2026, 10, 30), "coach"), Token);

    [Fact]
    public async Task AfterAnotherPersonWithdraws_TheSessionKeepsItsHeadCount()
    {
        var ana = await SaveThreeAsync(await PersonStore.CreateAsync(database, alpha, "Ana Diaz", "Ana Diaz", Token), 1, 0.2);

        await WithdrawAsync(ana);

        Assert.Equal(3, Assert.Single(await TrendStore.PersonHistoryAsync(database, alpha, tom, Token)).People);
    }

    [Fact]
    public async Task ASpeakerWithdrawnBeforeTheSave_IsStillCounted()
    {
        // Their share was computed with them in the room; they get no numbers of their own.
        var ana = await PersonStore.CreateAsync(database, alpha, "Ana Diaz", "Ana Diaz", Token);
        await WithdrawAsync(ana);

        await SaveThreeAsync(ana, 1, 0.2);

        Assert.Equal(3, Assert.Single(await TrendStore.PersonHistoryAsync(database, alpha, tom, Token)).People);
        Assert.Empty(await TrendStore.PersonHistoryAsync(database, alpha, ana, Token));
    }

    [Fact]
    public async Task Rerun_SetsTheHeadCountAgain()
    {
        await SaveAsync(1, 0.5, 5);
        await SaveThreeAsync(await PersonStore.CreateAsync(database, alpha, "Ana Diaz", "Ana Diaz", Token), 1, 0.2, sha: "sha-1");

        Assert.Equal(3, Assert.Single(await TrendStore.PersonHistoryAsync(database, alpha, tom, Token)).People);
    }

    [Fact]
    public async Task StoredSpeakingShareCheck_DoesNotFlipWhenSomeoneElseWithdraws()
    {
        // M5 close CR6: Tom's 0.1 then 0.27 of a three-person meeting is 0.3 then 0.81 of an even share, past the 0.75
        // target. Counting the people still stored after Ana withdraws would read 0.54: unchanged instead of improved.
        var ana = await SaveThreeAsync(await PersonStore.CreateAsync(database, alpha, "Ana Diaz", "Ana Diaz", Token), 1, 0.1);
        await SaveThreeAsync(ana, 8, 0.27);
        var baseline = (await TrendStore.PersonHistoryAsync(database, alpha, tom, Token))[0].SessionId;
        var quiet = new PlaybookEntry("low-speaking-share", 1, "Quiet", "Behaviour.", "F", "C",
            new PlaybookTrigger(3, new PersonConditions([new MetricCondition(TriggerMetric.SpeakingShareVsEven, ConditionOp.AtMost, 0.5)], []), null),
            [new Remedy("a", RemedyAudience.Facilitator, "Do a.")], new SuccessCheck(TriggerMetric.SpeakingShareVsEven, null, null, null, CheckDirection.Increase, 0.75));
        var consents = new Dictionary<Guid, IReadOnlySet<ConsentScope>>
        {
            [tom.Id] = new HashSet<ConsentScope> { ConsentScope.RoleProfile, ConsentScope.SuggestionsAboutMe },
        };
        async Task<CheckOutcome?> CheckAsync() => SuggestionCheck.Evaluate(new SuggestionToCheck(baseline, tom.Id, quiet.Id, quiet.Version), quiet, [ActionModes],
            await TrendStore.PersonHistoryAsync(database, alpha, tom, Token), [], consents);

        var before = await CheckAsync();
        await WithdrawAsync(ana);
        var after = await CheckAsync();

        Assert.Equal(SuggestionStatus.Improved, before?.Status);
        Assert.Equal(before, after);
    }

    private static readonly LensDefinition ActionModesWithDetectors = ActionModes with { Patterns = ["action-modes.untested_agreement", "action-modes.unanswered_proposals"] };

    // One stored meeting with action-modes patterns: compliance by Tom then Sarah, ignoring by Tom alone.
    private Task<SaveOutcome> SavePatternsAsync(int day, LensDefinition? lens = null, IReadOnlyDictionary<string, Guid>? people = null)
    {
        var turnTaking = new TurnTakingResult(100, 50,
            [new ParticipantTurnTaking("s1", 50, 0.5, 30, 0.6, 8, 0, 0, 0), new ParticipantTurnTaking("s2", 50, 0.5, 20, 0.4, 6, 0, 0, 0)], []);
        var result = new LensResult("action-modes", LensStatus.Completed, [new LensFinding("move", ["s1"], ["u0001"], "r", FindingConfidence.High)], 0, 1, null)
        {
            Patterns =
            [
                new DetectedPattern("action-modes.untested_agreement", ["u0002", "u0003"], ["s2", "s1"]),
                new DetectedPattern("action-modes.unanswered_proposals", ["u0004", "u0005"], ["s2"]),
            ],
        };
        var session = new SessionToStore($"sha-{day}", $"sync-{day:00}.vtt", new DateOnly(2026, 10, day), turnTaking,
            people ?? new Dictionary<string, Guid> { ["s1"] = sarah.Id, ["s2"] = tom.Id }, new HashSet<string>(),
            [(lens ?? ActionModesWithDetectors, result)]);
        return ResultStore.SaveAsync(database, alpha, session, Token);
    }

    [Fact]
    public async Task GroupHistory_HasEverySessionInMeetingDateOrder_WithPatternsAndPeople()
    {
        await SavePatternsAsync(15);
        await SavePatternsAsync(1, lens: ActionModes); // a lens without detectors never looked
        await SaveAsync(8, 0.5, 2, withLens: false);

        var history = await TrendStore.GroupHistoryAsync(database, alpha, Token);

        Assert.Equal([1, 8, 15], history.Select(h => h.HeldOn.Day));
        var never = Assert.Single(history[0].Lenses);
        Assert.Equal(("action-modes", 2, "claude-sonnet-5-5", (bool?)null), (never.LensId, never.LensVersion, never.Model, never.Complete));
        Assert.Empty(history[1].Lenses);
        var run = Assert.Single(history[2].Lenses);
        Assert.True(run.Complete);
        Assert.Equal(
            [("action-modes.untested_agreement", new[] { tom.Id, sarah.Id }), ("action-modes.unanswered_proposals", new[] { tom.Id })],
            run.Patterns.Select(p => (p.Detector, p.People.ToArray())));
    }

    [Fact]
    public async Task GroupHistory_AfterWithdrawal_LeavesTheirPatternsOutAndMarksThemPartial()
    {
        await SavePatternsAsync(1);
        await ConsentStore.WithdrawAsync(database, alpha, sarah,
            new NewConsent(ConsentMethod.Withdrawal, new HashSet<ConsentScope>(), new DateOnly(2026, 10, 2), "coach"), Token);

        var run = Assert.Single(Assert.Single(await TrendStore.GroupHistoryAsync(database, alpha, Token)).Lenses);

        Assert.False(run.Complete);
        Assert.Equal(["action-modes.unanswered_proposals"], run.Patterns.Select(p => p.Detector));
    }

    [Fact]
    public async Task GroupHistory_AfterMerge_NamesTheKeptPerson()
    {
        var duplicate = await PersonStore.CreateAsync(database, alpha, "T. Ruiz", "T. Ruiz", Token);
        await SavePatternsAsync(1, people: new Dictionary<string, Guid> { ["s1"] = sarah.Id, ["s2"] = duplicate.Id });

        await PersonStore.MergeAsync(database, alpha, duplicate, tom, Token);

        var run = Assert.Single(Assert.Single(await TrendStore.GroupHistoryAsync(database, alpha, Token)).Lenses);
        Assert.Equal([tom.Id, sarah.Id], run.Patterns[0].People);
    }
}
