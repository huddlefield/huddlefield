namespace Huddlefield.Core.Tests;

public class AnalysisPipelineTests
{
    private static readonly Session ValidSession = new(
        "s1", "Team sync", null, "test", "en",
        [
            new Participant("dana", "Dana Lee", null, ConversationRole.Facilitator),
            new Participant("sam", "Sam Ortiz", null, ConversationRole.Member),
        ],
        [
            new Utterance("u0001", "dana", 0, 40, "Let's start.", false),
            new Utterance("u0002", "sam", 41, 90, "Works for me.", false),
        ],
        []);

    private static readonly LensDefinition ActionModes = new(
        "action-modes", "claude-sonnet-5-5", "medium", "prompt", "{}", new LensRequirements(NeedsTimestamps: true, MinimumDurationSeconds: 60),
        "Action modes", ["move", "follow", "oppose", "bystand"], ConsentScope.RoleProfile, 1);

    // Every speaker agreed to every scope; the consent tests below take some of it away.
    private static Dictionary<string, ConsentRecord> Everyone(Session session) =>
        session.Participants.ToDictionary(
            p => p.Id, _ => ConsentPolicyTests.Record(ConsentMethod.Verbal, Enum.GetValues<ConsentScope>()), StringComparer.Ordinal);

    private static LensFinding Finding(string code, string[] participants, string[] evidence, string rationale = "P1 opens; P2 follows.") =>
        new(code, participants, evidence, rationale, FindingConfidence.High);

    private sealed class Log : List<string>;

    private sealed class FakeRedactor(Log log) : IRedactor
    {
        public Redaction Redact(Session session)
        {
            log.Add("redact");
            var participants = session.Participants
                .Select((p, i) => new RedactedParticipant($"P{i + 1}", p.Role)).ToList();
            var utterances = session.Utterances
                .Select(u => new RedactedUtterance(u.Id, "P1", u.StartSeconds, u.EndSeconds, u.Text, u.Overlap)).ToList();
            return new Redaction(new RedactedSession(participants, utterances), new FakeReidentifier());
        }
    }

    private sealed class FakeReidentifier : IReidentifier
    {
        public string Reidentify(string text) => text.Replace("P1", "Dana Lee", StringComparison.Ordinal).Replace("P2", "Sam Ortiz", StringComparison.Ordinal);

        public string? ParticipantId(string pseudonym) => pseudonym switch { "P1" => "dana", "P2" => "sam", _ => null };
    }

    private sealed class FakeLensRunner(Log log, params LensFinding[] findings) : ILensRunner
    {
        public RedactedSession? Received { get; private set; }

        public LensStatus Status { get; init; } = LensStatus.Completed;

        public LensUsage? Usage { get; init; }

        public Task<LensResult> RunAsync(LensDefinition lens, RedactedSession session, CancellationToken cancellationToken)
        {
            log.Add("lens:" + lens.Id);
            Received = session;
            return Task.FromResult(Status == LensStatus.Completed
                ? new LensResult(lens.Id, LensStatus.Completed, findings, 0, 1, null, Usage)
                : new LensResult(lens.Id, Status, [], 0, 2, "No valid answer after 2 attempts"));
        }
    }

    private static (AnalysisPipeline Pipeline, Log Log, Func<int> RunnersCreated) Create()
    {
        var log = new Log();
        var created = 0;
        var runner = new FakeLensRunner(log);
        var pipeline = new AnalysisPipeline(new FakeRedactor(log), () =>
        {
            created++;
            return runner;
        });
        return (pipeline, log, () => created);
    }

    [Fact]
    public async Task InvalidSession_StopsBeforeRedactionAndLenses()
    {
        var (pipeline, log, created) = Create();
        var invalid = ValidSession with { Utterances = [ValidSession.Utterances[0], ValidSession.Utterances[0]] };

        var result = await pipeline.AnalyzeAsync(invalid, [ActionModes], Everyone(invalid), TestContext.Current.CancellationToken);

        Assert.False(result.IsValid);
        Assert.NotEmpty(result.Problems);
        Assert.Null(result.TurnTaking);
        Assert.Empty(log);
        Assert.Equal(0, created());
    }

    public static TheoryData<string, ConsentRecord?> Blocking => new()
    {
        { "no consent recorded", null },
        { "withdrew on 2026-10-20", ConsentPolicyTests.Record(ConsentMethod.Withdrawal) },
        { "no group consent", ConsentPolicyTests.Record(ConsentMethod.Verbal, ConsentScope.RoleProfile) },
    };

    [Theory]
    [MemberData(nameof(Blocking))]
    public async Task SpeakerWithoutGroupConsent_StopsBeforeRedactionMetricsAndLenses(string reason, ConsentRecord? sams)
    {
        var (pipeline, log, created) = Create();
        var consents = Everyone(ValidSession);
        consents.Remove("sam");
        if (sams is not null)
        {
            consents["sam"] = sams;
        }

        var result = await pipeline.AnalyzeAsync(ValidSession, [ActionModes], consents, TestContext.Current.CancellationToken);

        Assert.True(result.IsValid);
        Assert.False(result.Completed);
        var gap = Assert.Single(result.ConsentProblems);
        Assert.Equal("sam", gap.Participant.Id);
        Assert.Equal(reason, gap.Reason);
        Assert.Null(result.TurnTaking);
        Assert.Empty(result.Lenses);
        Assert.Empty(log);
        Assert.Equal(0, created());
    }

    [Fact]
    public async Task LensScopeMissingForOne_SkipsTheLensWithoutAModelCall_ButTurnTakingRuns()
    {
        var (pipeline, log, created) = Create();
        var consents = Everyone(ValidSession);
        consents["sam"] = ConsentPolicyTests.Record(ConsentMethod.Verbal, ConsentScope.Group);

        var result = await pipeline.AnalyzeAsync(ValidSession, [ActionModes], consents, TestContext.Current.CancellationToken);

        Assert.True(result.Completed);
        Assert.NotNull(result.TurnTaking);
        var lens = Assert.Single(result.Lenses);
        Assert.Equal(LensStatus.Skipped, lens.Status);
        Assert.Equal("The lens needs role_profile consent from everyone; missing for Sam Ortiz.", lens.Reason);
        Assert.Equal(["redact"], log);
        Assert.Equal(0, created());
    }

    [Fact]
    public async Task NoLenses_ComputesMetricsWithoutCreatingARunner()
    {
        var (pipeline, log, created) = Create();

        var result = await pipeline.AnalyzeAsync(ValidSession, [], Everyone(ValidSession), TestContext.Current.CancellationToken);

        Assert.True(result.IsValid);
        Assert.Equal(TurnTakingMetrics.Calculate(ValidSession), result.TurnTaking, new TurnTakingComparer());
        Assert.Empty(result.Lenses);
        Assert.Equal(["redact"], log);
        Assert.Equal(0, created());
    }

    [Fact]
    public async Task Lens_RunsAfterRedactionOnTheRedactedSession()
    {
        var log = new Log();
        var runner = new FakeLensRunner(log);
        var pipeline = new AnalysisPipeline(new FakeRedactor(log), () => runner);

        await pipeline.AnalyzeAsync(ValidSession, [ActionModes], Everyone(ValidSession), TestContext.Current.CancellationToken);

        Assert.Equal(["redact", "lens:action-modes"], log);
        Assert.NotNull(runner.Received);
        Assert.Equal(["P1", "P2"], runner.Received.Participants.Select(p => p.Pseudonym));
    }

    [Fact]
    public async Task LensWithoutTimestamps_IsSkippedWithAReason()
    {
        var (pipeline, log, created) = Create();
        var untimed = ValidSession with
        {
            Utterances = [.. ValidSession.Utterances.Select(u => u with { StartSeconds = null, EndSeconds = null })],
        };

        var result = await pipeline.AnalyzeAsync(untimed, [ActionModes], Everyone(untimed), TestContext.Current.CancellationToken);

        var lens = Assert.Single(result.Lenses);
        Assert.Equal(LensStatus.Skipped, lens.Status);
        Assert.Contains("timestamps", lens.Reason, StringComparison.Ordinal);
        Assert.Equal(0, created());
        Assert.DoesNotContain("lens:action-modes", log);
    }

    [Fact]
    public async Task ShortSession_IsSkippedWithAReason()
    {
        var (pipeline, _, _) = Create();
        var shortSession = ValidSession with { Utterances = [ValidSession.Utterances[0]] };

        var result = await pipeline.AnalyzeAsync(shortSession, [ActionModes], Everyone(shortSession), TestContext.Current.CancellationToken);

        var lens = Assert.Single(result.Lenses);
        Assert.Equal(LensStatus.Skipped, lens.Status);
        Assert.Contains("60", lens.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FindingsWithUnknownEvidenceOrParticipants_AreDropped()
    {
        var log = new Log();
        var runner = new FakeLensRunner(
            log,
            Finding("move", ["P1"], ["u0001"]),
            Finding("follow", ["P2"], ["u0002", "u9999"]),
            Finding("oppose", ["P7"], ["u0002"]),
            Finding("bystand", ["P2"], []));
        var pipeline = new AnalysisPipeline(new FakeRedactor(log), () => runner);

        var result = await pipeline.AnalyzeAsync(ValidSession, [ActionModes], Everyone(ValidSession), TestContext.Current.CancellationToken);

        var lens = Assert.Single(result.Lenses);
        Assert.Equal(LensStatus.Completed, lens.Status);
        Assert.Equal(["move"], lens.Findings.Select(f => f.Code));
        Assert.Equal(3, lens.DroppedFindings);
    }

    [Fact]
    public async Task Findings_AreReidentifiedButKeepEvidenceIds()
    {
        var log = new Log();
        var runner = new FakeLensRunner(log, Finding("move", ["P1", "P2"], ["u0001", "u0002"]));
        var pipeline = new AnalysisPipeline(new FakeRedactor(log), () => runner);

        var result = await pipeline.AnalyzeAsync(ValidSession, [ActionModes], Everyone(ValidSession), TestContext.Current.CancellationToken);

        var finding = Assert.Single(Assert.Single(result.Lenses).Findings);
        // Participants link by id, so two people with the same display label stay apart; prose gets names.
        Assert.Equal(["dana", "sam"], finding.Participants);
        Assert.Equal("Dana Lee opens; Sam Ortiz follows.", finding.Rationale);
        Assert.Equal(["u0001", "u0002"], finding.Evidence);
    }

    [Fact]
    public async Task Usage_SurvivesValidationAndReidentification()
    {
        var log = new Log();
        var usage = new LensUsage(1500, 1100, 0, 300);
        var runner = new FakeLensRunner(log, Finding("move", ["P1"], ["u0001"]), Finding("follow", ["P9"], ["u0002"])) { Usage = usage };
        var pipeline = new AnalysisPipeline(new FakeRedactor(log), () => runner);

        var result = await pipeline.AnalyzeAsync(ValidSession, [ActionModes], Everyone(ValidSession), TestContext.Current.CancellationToken);

        var lens = Assert.Single(result.Lenses);
        Assert.Equal(1, lens.DroppedFindings);
        Assert.Equal(usage, lens.Usage);
    }

    [Fact]
    public async Task FindingWhoseSpeakerIsNotAParticipant_IsDropped()
    {
        // The fake redactor makes P1 the speaker of every utterance.
        var log = new Log();
        var runner = new FakeLensRunner(log,
            Finding("move", ["P1"], ["u0001"]),
            Finding("follow", ["P2"], ["u0002"]),
            Finding("oppose", ["P2", "P1"], ["u0002"]));
        var pipeline = new AnalysisPipeline(new FakeRedactor(log), () => runner);

        var result = await pipeline.AnalyzeAsync(ValidSession, [ActionModes], Everyone(ValidSession), TestContext.Current.CancellationToken);

        var lens = Assert.Single(result.Lenses);
        Assert.Equal(["move", "oppose"], lens.Findings.Select(f => f.Code));
        Assert.Equal(1, lens.DroppedFindings);
    }

    [Fact]
    public async Task FindingWithPersonalityOrDiagnosisWording_IsDroppedAndCountedSeparately()
    {
        var log = new Log();
        var runner = new FakeLensRunner(log,
            Finding("move", ["P1"], ["u0001"], "P1 proposes the agenda."),
            Finding("move", ["P1"], ["u0002"], "P1 is a classic introvert who avoids conflict."));
        var pipeline = new AnalysisPipeline(new FakeRedactor(log), () => runner);

        var result = await pipeline.AnalyzeAsync(ValidSession, [ActionModes], Everyone(ValidSession), TestContext.Current.CancellationToken);

        var lens = Assert.Single(result.Lenses);
        Assert.Equal(["Dana Lee proposes the agenda."], lens.Findings.Select(f => f.Rationale));
        Assert.Equal(0, lens.DroppedFindings);
        Assert.Equal(1, lens.DroppedForWording);
    }

    private sealed class ForgetfulReidentifier : IReidentifier
    {
        public string Reidentify(string text) => text;

        public string? ParticipantId(string pseudonym) => null;
    }

    private sealed class RedactorWith(IReidentifier reidentifier) : IRedactor
    {
        public Redaction Redact(Session session) => new FakeRedactor(new Log()).Redact(session) with { Reidentifier = reidentifier };
    }

    [Fact]
    public async Task ReidentifierMissingAValidatedPseudonym_IsTreatedAsABug()
    {
        // Validation already proved P1 exists, so a map without it is a programming error, not a data problem.
        var runner = new FakeLensRunner(new Log(), Finding("move", ["P1"], ["u0001"]));
        var pipeline = new AnalysisPipeline(new RedactorWith(new ForgetfulReidentifier()), () => runner);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => pipeline.AnalyzeAsync(ValidSession, [ActionModes], Everyone(ValidSession), TestContext.Current.CancellationToken));

        Assert.Contains("P1", ex.Message, StringComparison.Ordinal);
    }

    // Three utterances by two speakers, long enough for action-modes; each speaker keeps their own pseudonym.
    private static readonly Session ThreeMoves = new(
        "s2", "Planning", null, "test", "en",
        [
            new Participant("dana", "Dana Lee", null, ConversationRole.Facilitator),
            new Participant("sam", "Sam Ortiz", null, ConversationRole.Member),
        ],
        [
            new Utterance("u0001", "dana", 0, 30, "Let's book the hotel.", false),
            new Utterance("u0002", "sam", 31, 60, "Let's do two days.", false),
            new Utterance("u0003", "dana", 61, 90, "Let's add a workshop.", false),
        ],
        []);

    private sealed class SpeakerRedactor : IRedactor
    {
        public Redaction Redact(Session session)
        {
            var pseudonyms = session.Participants.Select((p, i) => (p.Id, $"P{i + 1}")).ToDictionary(x => x.Id, x => x.Item2, StringComparer.Ordinal);
            return new Redaction(
                new RedactedSession(
                    [.. session.Participants.Select(p => new RedactedParticipant(pseudonyms[p.Id], p.Role))],
                    [.. session.Utterances.Select(u => new RedactedUtterance(u.Id, pseudonyms[u.ParticipantId], u.StartSeconds, u.EndSeconds, u.Text, u.Overlap))]),
                new FakeReidentifier());
        }
    }

    private static async Task<LensResult> RunPatternsAsync(FakeLensRunner runner)
    {
        var pipeline = new AnalysisPipeline(new SpeakerRedactor(), () => runner);
        var lens = ActionModes with { Views = [LensView.SequencePatterns], Patterns = ["action-modes.unanswered_proposals"] };
        var result = await pipeline.AnalyzeAsync(ThreeMoves, [lens], Everyone(ThreeMoves), TestContext.Current.CancellationToken);
        return Assert.Single(result.Lenses);
    }

    [Fact]
    public async Task Patterns_AreDetectedOnKeptFindings_AndReidentified()
    {
        var runner = new FakeLensRunner(new Log(),
            Finding("move", ["P1"], ["u0001"]), Finding("move", ["P2"], ["u0002"]), Finding("move", ["P1"], ["u0003"]));

        var lens = await RunPatternsAsync(runner);

        var pattern = Assert.Single(lens.Patterns);
        Assert.Equal("action-modes.unanswered_proposals", pattern.Detector);
        Assert.Equal(["u0001", "u0002", "u0003"], pattern.Utterances);
        Assert.Equal(["dana", "sam"], pattern.Participants);
    }

    [Fact]
    public async Task Patterns_IgnoreFindingsDroppedByValidation()
    {
        // u0002's finding cites an unknown utterance and is dropped, which leaves two moves: too few.
        var runner = new FakeLensRunner(new Log(),
            Finding("move", ["P1"], ["u0001"]), Finding("move", ["P2"], ["u0002", "u9999"]), Finding("move", ["P1"], ["u0003"]));

        var lens = await RunPatternsAsync(runner);

        Assert.Equal(1, lens.DroppedFindings);
        Assert.Empty(lens.Patterns);
    }

    // Rule 3 for replies, settled in code: the target is an earlier utterance by someone else, and the participants are
    // exactly [replier, target's speaker]. In ThreeMoves P1 says u0001 and u0003, P2 says u0002.
    private static async Task<LensResult> RunRepliesAsync(params LensFinding[] findings)
    {
        var pipeline = new AnalysisPipeline(new SpeakerRedactor(), () => new FakeLensRunner(new Log(), findings));
        var lens = ActionModes with { Codes = ["builds_on", "agrees", "challenges"], Shape = FindingShape.Replies };
        return Assert.Single((await pipeline.AnalyzeAsync(ThreeMoves, [lens], Everyone(ThreeMoves), TestContext.Current.CancellationToken)).Lenses);
    }

    [Fact]
    public async Task Replies_WithAValidTarget_AreKeptAndReidentifiedInOrder()
    {
        var result = await RunRepliesAsync(
            Finding("builds_on", ["P2", "P1"], ["u0002", "u0001"]),
            Finding("challenges", ["P1", "P2"], ["u0003", "u0002"]));

        Assert.Equal(0, result.DroppedFindings);
        Assert.Equal(["sam", "dana"], result.Findings[0].Participants);
        Assert.Equal(["dana", "sam"], result.Findings[1].Participants);
    }

    public static TheoryData<string[], string[]> BadReplies => new()
    {
        { ["P2"], ["u0002"] },                          // no target
        { ["P1", "P2"], ["u0001", "u0002"] },           // target is later
        { ["P1"], ["u0003", "u0001"] },                 // target by the same speaker
        { ["P1", "P2"], ["u0002", "u0001"] },           // participants in the wrong order
        { ["P2", "P1", "P1"], ["u0002", "u0001"] },     // a third participant
        { ["P2", "P1"], ["u0002", "u9999"] },           // target that doesn't exist
    };

    [Theory]
    [MemberData(nameof(BadReplies))]
    public async Task Replies_WithoutAValidTarget_AreDropped(string[] participants, string[] evidence)
    {
        var result = await RunRepliesAsync(Finding("builds_on", participants, evidence));

        Assert.Empty(result.Findings);
        Assert.Equal(1, result.DroppedFindings);
    }

    [Fact]
    public async Task Acts_KeepAFindingThatCitesALaterUtterance()
    {
        var runner = new FakeLensRunner(new Log(), Finding("move", ["P1"], ["u0001", "u0002"]));
        var pipeline = new AnalysisPipeline(new SpeakerRedactor(), () => runner);

        var result = Assert.Single((await pipeline.AnalyzeAsync(ThreeMoves, [ActionModes], Everyone(ThreeMoves), TestContext.Current.CancellationToken)).Lenses);

        Assert.Single(result.Findings);
    }

    [Fact]
    public async Task Patterns_AreNotDetectedForAnInconclusiveLens()
    {
        var lens = await RunPatternsAsync(new FakeLensRunner(new Log()) { Status = LensStatus.Inconclusive });

        Assert.Equal(LensStatus.Inconclusive, lens.Status);
        Assert.Empty(lens.Patterns);
    }

    [Fact]
    public async Task InconclusiveLens_PassesThrough()
    {
        var log = new Log();
        var runner = new FakeLensRunner(log) { Status = LensStatus.Inconclusive };
        var pipeline = new AnalysisPipeline(new FakeRedactor(log), () => runner);

        var result = await pipeline.AnalyzeAsync(ValidSession, [ActionModes], Everyone(ValidSession), TestContext.Current.CancellationToken);

        var lens = Assert.Single(result.Lenses);
        Assert.Equal(LensStatus.Inconclusive, lens.Status);
        Assert.Empty(lens.Findings);
        Assert.NotNull(lens.Reason);
    }

    private static readonly SynthesisDefinition Summary = new("claude-sonnet-5-5", "medium", "prompt", "{}", 1);

    // Records what the summary call was given and answers with one observation about P1 at u0001.
    private sealed class FakeSynthesisRunner : ISynthesisRunner
    {
        public SynthesisInput? Received { get; private set; }

        public int Calls { get; private set; }

        public Task<SynthesisResult> RunAsync(SynthesisDefinition synthesis, SynthesisInput input, CancellationToken cancellationToken)
        {
            Calls++;
            Received = input;
            return Task.FromResult(new SynthesisResult(LensStatus.Completed,
                [new SynthesisObservation("P1 opened both lenses' first acts.", ["P1"], ["u0001"], null)], 0, 1, null, null, synthesis.Model, null, synthesis.Version));
        }
    }

    private static (AnalysisPipeline Pipeline, FakeSynthesisRunner Summarizer) WithSummary()
    {
        var log = new Log();
        var summarizer = new FakeSynthesisRunner();
        var runner = new FakeLensRunner(log, Finding("move", ["P1"], ["u0001"]));
        return (new AnalysisPipeline(new FakeRedactor(log), () => runner, () => summarizer), summarizer);
    }

    [Fact]
    public async Task TwoCompletedLenses_GetASummary_MadeFromPseudonymsAndShownWithNames()
    {
        var (pipeline, summarizer) = WithSummary();

        var result = await pipeline.AnalyzeAsync(ValidSession, [ActionModes, ActionModes with { Id = "symlog" }], Everyone(ValidSession), Summary,
            TestContext.Current.CancellationToken);

        // The call saw pseudonyms only; the result comes back with names and participant ids (rule 2).
        Assert.Equal(1, summarizer.Calls);
        Assert.Equal(["P1", "P2"], summarizer.Received!.People.Select(p => p.Pseudonym));
        Assert.Equal("P1", summarizer.Received.Lenses[0].Examples[0].Participants[0]);
        var point = Assert.Single(result.Synthesis!.Observations);
        Assert.Equal(("Dana Lee opened both lenses' first acts.", "dana"), (point.Text, point.Participants[0]));
        Assert.All(result.Lenses, l => Assert.Equal("dana", l.Findings[0].Participants[0]));
    }

    private sealed class ThrowingSynthesisRunner : ISynthesisRunner
    {
        public Task<SynthesisResult> RunAsync(SynthesisDefinition synthesis, SynthesisInput input, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("A bug in the summary.");
    }

    [Fact]
    public async Task SummaryThatThrows_IsAFailedSummary_AndTheLensResultsStay()
    {
        // The summary is optional and never stored: an error in it must not cost the paid lens results.
        var log = new Log();
        var runner = new FakeLensRunner(log, Finding("move", ["P1"], ["u0001"]));
        var pipeline = new AnalysisPipeline(new FakeRedactor(log), () => runner, () => new ThrowingSynthesisRunner());

        var result = await pipeline.AnalyzeAsync(ValidSession, [ActionModes, ActionModes with { Id = "symlog" }], Everyone(ValidSession), Summary,
            TestContext.Current.CancellationToken);

        Assert.Equal((LensStatus.Failed, "The summary call failed unexpectedly (InvalidOperationException)."), (result.Synthesis!.Status, result.Synthesis.Reason));
        Assert.All(result.Lenses, l => Assert.Equal(("dana", LensStatus.Completed), (l.Findings[0].Participants[0], l.Status)));
    }

    [Fact]
    public async Task LensesWithNothingToCite_GetNoSummaryCall()
    {
        // Two lenses completed without findings: every point would have to be dropped, so the paid call is skipped.
        var log = new Log();
        var summarizer = new FakeSynthesisRunner();
        var pipeline = new AnalysisPipeline(new FakeRedactor(log), () => new FakeLensRunner(log), () => summarizer);

        var result = await pipeline.AnalyzeAsync(ValidSession, [ActionModes, ActionModes with { Id = "symlog" }], Everyone(ValidSession), Summary,
            TestContext.Current.CancellationToken);

        Assert.Null(result.Synthesis);
        Assert.Equal(0, summarizer.Calls);
    }

    [Fact]
    public async Task OneCompletedLens_GetsNoSummaryCall()
    {
        var (pipeline, summarizer) = WithSummary();

        var result = await pipeline.AnalyzeAsync(ValidSession, [ActionModes], Everyone(ValidSession), Summary, TestContext.Current.CancellationToken);

        Assert.Null(result.Synthesis);
        Assert.Equal(0, summarizer.Calls);
    }

    [Fact]
    public async Task LensSkippedForConsent_DoesntCount_SoOneCompletedLensGetsNoSummary()
    {
        // Sam agreed to role_profile but not pairs: the pairs lens is skipped, so only one lens completed (rule 5).
        var (pipeline, summarizer) = WithSummary();
        var consents = Everyone(ValidSession);
        consents["sam"] = ConsentPolicyTests.Record(ConsentMethod.Verbal, ConsentScope.Group, ConsentScope.RoleProfile);

        var result = await pipeline.AnalyzeAsync(ValidSession, [ActionModes, ActionModes with { Id = "replies", ConsentScope = ConsentScope.Pairs }], consents, Summary,
            TestContext.Current.CancellationToken);

        Assert.Equal([LensStatus.Completed, LensStatus.Skipped], result.Lenses.Select(l => l.Status));
        Assert.Null(result.Synthesis);
        Assert.Equal(0, summarizer.Calls);
    }

    [Fact]
    public async Task WithoutASynthesisDefinition_NoSummaryCall()
    {
        var (pipeline, summarizer) = WithSummary();

        var result = await pipeline.AnalyzeAsync(ValidSession, [ActionModes, ActionModes with { Id = "symlog" }], Everyone(ValidSession), TestContext.Current.CancellationToken);

        Assert.Null(result.Synthesis);
        Assert.Equal(0, summarizer.Calls);
    }

    [Fact]
    public async Task SeveralLenses_ShareOneRunner()
    {
        var log = new Log();
        var runner = new FakeLensRunner(log);
        var created = 0;
        var pipeline = new AnalysisPipeline(new FakeRedactor(log), () =>
        {
            created++;
            return runner;
        });

        var result = await pipeline.AnalyzeAsync(ValidSession, [ActionModes, ActionModes with { Id = "symlog" }], Everyone(ValidSession), TestContext.Current.CancellationToken);

        Assert.Equal(["action-modes", "symlog"], result.Lenses.Select(l => l.LensId));
        Assert.Equal(1, created);
    }

    private const string Overloaded = "The API call failed with HTTP 529 (overloaded) after retrying.";

    // Counts calls in flight; each lens waits longer the earlier it is in the list, so results finish in reverse.
    private sealed class SlowLensRunner(params string[] failing) : ILensRunner
    {
        private int _inFlight;

        public int MostAtOnce { get; private set; }

        public async Task<LensResult> RunAsync(LensDefinition lens, RedactedSession session, CancellationToken cancellationToken)
        {
            var now = Interlocked.Increment(ref _inFlight);
            lock (this)
            {
                MostAtOnce = Math.Max(MostAtOnce, now);
            }

            try
            {
                await Task.Delay(TimeSpan.FromMilliseconds(20 * (10 - int.Parse(lens.Id[1..], System.Globalization.CultureInfo.InvariantCulture))), cancellationToken);
            }
            finally
            {
                Interlocked.Decrement(ref _inFlight);
            }

            return failing.Contains(lens.Id)
                ? new LensResult(lens.Id, LensStatus.Failed, [], 0, 1, Overloaded, CanRetry: true)
                : new LensResult(lens.Id, LensStatus.Completed, [], 0, 1, null);
        }
    }

    private static LensDefinition[] Numbered(int count) =>
        [.. Enumerable.Range(1, count).Select(i => ActionModes with { Id = $"l{i}", Requirements = LensRequirements.None })];

    [Fact]
    public async Task LensCalls_RunInParallelUpToTheCap_AndResultsKeepTheLensOrder()
    {
        var runner = new SlowLensRunner();
        var created = 0;
        var pipeline = new AnalysisPipeline(new FakeRedactor(new Log()), () =>
        {
            Interlocked.Increment(ref created);
            return runner;
        });

        var result = await pipeline.AnalyzeAsync(ValidSession, Numbered(6), Everyone(ValidSession), TestContext.Current.CancellationToken);

        Assert.Equal(AnalysisPipeline.MaxParallelLensCalls, runner.MostAtOnce);
        Assert.Equal(["l1", "l2", "l3", "l4", "l5", "l6"], result.Lenses.Select(l => l.LensId));
        Assert.All(result.Lenses, l => Assert.Equal(LensStatus.Completed, l.Status));
        Assert.Equal(1, created);
    }

    [Fact]
    public async Task FailedLens_LeavesTheOtherLensesCompleted()
    {
        var pipeline = new AnalysisPipeline(new FakeRedactor(new Log()), () => new SlowLensRunner("l2"));

        var result = await pipeline.AnalyzeAsync(ValidSession, Numbered(3), Everyone(ValidSession), TestContext.Current.CancellationToken);

        Assert.Equal([LensStatus.Completed, LensStatus.Failed, LensStatus.Completed], result.Lenses.Select(l => l.Status));
        Assert.Equal(Overloaded, result.Lenses[1].Reason);
        Assert.NotNull(result.TurnTaking);
    }

    // The first lens throws once the others are in flight; they wait for the token, so they end only if the throw
    // cancels them.
    private sealed class ThrowingLensRunner : ILensRunner
    {
        public int Cancelled;

        public async Task<LensResult> RunAsync(LensDefinition lens, RedactedSession session, CancellationToken cancellationToken)
        {
            if (lens.Id == "l1")
            {
                await Task.Delay(50, CancellationToken.None);
                throw new InvalidOperationException("A bug in one lens.");
            }

            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                Interlocked.Increment(ref Cancelled);
                throw;
            }

            return new LensResult(lens.Id, LensStatus.Completed, [], 0, 1, null);
        }
    }

    [Fact]
    public async Task LensCallThatThrows_CancelsTheCallsStillInFlight()
    {
        var runner = new ThrowingLensRunner();
        var pipeline = new AnalysisPipeline(new FakeRedactor(new Log()), () => runner);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => pipeline.AnalyzeAsync(ValidSession, Numbered(3), Everyone(ValidSession), TestContext.Current.CancellationToken));

        Assert.Equal("A bug in one lens.", ex.Message);
        Assert.Equal(2, runner.Cancelled);
    }

    // Codes every utterance it is sent, context included, as a careless model might; records what each call got.
    private sealed class EveryUtteranceRunner : ILensRunner
    {
        public System.Collections.Concurrent.ConcurrentBag<RedactedSession> Received { get; } = [];

        public Task<LensResult> RunAsync(LensDefinition lens, RedactedSession session, CancellationToken cancellationToken)
        {
            Received.Add(session);
            return Task.FromResult(new LensResult(lens.Id, LensStatus.Completed,
                [.. session.Utterances.Select(u => new LensFinding("move", [u.Pseudonym], [u.Id], "P1 moves.", FindingConfidence.High))], 0, 1, null));
        }
    }

    [Fact]
    public async Task LongSession_IsSentInChunks_AndEachUtteranceIsCodedOnce()
    {
        var session = ValidSession with
        {
            Utterances = [.. Enumerable.Range(1, 7).Select(i => new Utterance($"u{i:0000}", i % 2 == 1 ? "dana" : "sam", i * 10, i * 10 + 9, "Okay.", false))],
        };
        var chunked = ActionModes with { Requirements = LensRequirements.None, Chunking = new LensChunking(MaxUtterances: 3, MaxTokens: 12000, OverlapUtterances: 1) };
        var runner = new EveryUtteranceRunner();
        var pipeline = new AnalysisPipeline(new FakeRedactor(new Log()), () => runner);

        var result = await pipeline.AnalyzeAsync(session, [chunked, ActionModes with { Id = "whole", Requirements = LensRequirements.None }], Everyone(session),
            TestContext.Current.CancellationToken);

        Assert.Equal(4, runner.Received.Count); // three chunks for action-modes, the whole session for the lens without chunking
        var actionModes = result.Lenses[0];
        Assert.Equal(LensStatus.Completed, actionModes.Status);
        Assert.Equal(["u0001", "u0002", "u0003", "u0004", "u0005", "u0006", "u0007"], actionModes.Findings.Select(f => f.Evidence[0]));
        Assert.Equal(0, actionModes.DroppedFindings); // u0003 and u0006 coded again as context is expected overlap, not a drop
        Assert.Equal(3, actionModes.Attempts);
        Assert.Equal(7, result.Lenses[1].Findings.Count);
        Assert.Equal("Dana Lee moves.", actionModes.Findings[0].Rationale);
    }

    // No timers, so a slow machine can't reorder it: the chunk starting at u0001 fails only once the cap's worth of
    // chunks is in flight, and the others are held until that failure has been handed back to the pipeline (its
    // continuation runs inline in SetResult), so they're still running when it returns.
    private sealed class FirstChunkFailsRunner : ILensRunner
    {
        private readonly TaskCompletionSource<LensResult> _failed = new();
        private readonly TaskCompletionSource _release = new();
        private int _calls;

        public int Calls => _calls;

        public Task<LensResult> RunAsync(LensDefinition lens, RedactedSession session, CancellationToken cancellationToken)
        {
            var calls = Interlocked.Increment(ref _calls);
            var answer = session.Utterances[0].Id == "u0001" ? _failed.Task : Completed(lens.Id);
            if (calls == AnalysisPipeline.MaxParallelLensCalls)
            {
                _failed.SetResult(new LensResult(lens.Id, LensStatus.Failed, [], 0, 1, Overloaded, CanRetry: true));
                _release.SetResult();
            }

            return answer;
        }

        private async Task<LensResult> Completed(string lensId)
        {
            await _release.Task.ConfigureAwait(false);
            return new LensResult(lensId, LensStatus.Completed, [], 0, 1, null);
        }
    }

    [Fact]
    public async Task FailedChunk_SkipsTheLensesChunksNotYetSent()
    {
        var session = ValidSession with
        {
            Utterances = [.. Enumerable.Range(1, 6).Select(i => new Utterance($"u{i:0000}", i % 2 == 1 ? "dana" : "sam", i * 10, i * 10 + 9, "Okay.", false))],
        };
        var chunked = ActionModes with { Requirements = LensRequirements.None, Chunking = new LensChunking(MaxUtterances: 1, MaxTokens: 12000, OverlapUtterances: 0) };
        var runner = new FirstChunkFailsRunner();
        var pipeline = new AnalysisPipeline(new FakeRedactor(new Log()), () => runner);

        var result = await pipeline.AnalyzeAsync(session, [chunked], Everyone(session), TestContext.Current.CancellationToken);

        // Six chunks: the first four start at once (the cap); the failure ends the first, so the last two never go out.
        Assert.Equal(AnalysisPipeline.MaxParallelLensCalls, runner.Calls);
        var lens = Assert.Single(result.Lenses);
        Assert.Equal((LensStatus.Failed, true), (lens.Status, lens.CanRetry));
        Assert.StartsWith("Chunk 1 of 6 (utterances 1–1 of 6): ", lens.Reason, StringComparison.Ordinal);
    }

    private sealed class TurnTakingComparer : IEqualityComparer<TurnTakingResult?>
    {
        public bool Equals(TurnTakingResult? x, TurnTakingResult? y) =>
            x is not null && y is not null
            && x.TotalSpeakingSeconds.Equals(y.TotalSpeakingSeconds)
            && x.TotalWords == y.TotalWords
            && x.Participants.SequenceEqual(y.Participants)
            && x.Interruptions.SequenceEqual(y.Interruptions);

        public int GetHashCode(TurnTakingResult? obj) => 0;
    }
}
