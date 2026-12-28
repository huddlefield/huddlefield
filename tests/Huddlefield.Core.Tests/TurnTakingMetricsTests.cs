using Huddlefield.Ingest;

namespace Huddlefield.Core.Tests;

public class TurnTakingMetricsTests
{
    private const int Precision = 4;

    private static async Task<(Session Session, TurnTakingResult Result)> CalculateSampleAsync()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "samples", "team-sync.vtt");
        var session = await VttAdapter.ReadAsync(path, TestContext.Current.CancellationToken);
        return (session, TurnTakingMetrics.Calculate(session));
    }

    private static Session CreateSession(params Utterance[] utterances) => new(
        "s1",
        null,
        null,
        "test",
        null,
        [
            new("a", "A", null, ConversationRole.Unknown),
            new("b", "B", null, ConversationRole.Unknown),
        ],
        utterances,
        []);

    private static ParticipantTurnTaking For(TurnTakingResult result, string participantId) =>
        result.Participants.Single(p => p.ParticipantId == participantId);

    [Fact]
    public async Task Sample_Totals()
    {
        // Seconds: Dana 28.8 + Sam 13.1 + Priya 18.3 = 60.2. Words: 57 + 25 + 43 = 125.
        var (_, result) = await CalculateSampleAsync();

        Assert.Equal(60.2, result.TotalSpeakingSeconds, Precision);
        Assert.Equal(125, result.TotalWords);
        Assert.Equal(3, result.Participants.Count);
    }

    [Fact]
    public async Task Sample_LengthRunsFromTheFirstStartToTheLastEnd()
    {
        // u1 starts at 1.0 and u10 ends at 65.0.
        var (_, result) = await CalculateSampleAsync();

        Assert.NotNull(result.LengthSeconds);
        Assert.Equal(64.0, result.LengthSeconds.Value, Precision);
    }

    [Fact]
    public void Length_IsUnknownWithoutTiming() =>
        Assert.Null(TurnTakingMetrics.Calculate(CreateSession(new Utterance("u1", "a", null, null, "Hello.", false))).LengthSeconds);

    // Hand-calculated from samples/team-sync.vtt:
    // Dana  u1 1.0–9.5 (8.5s, 20 words), u4 20.4–26.0 (5.6s, 11 words, ?), u6 29.5–37.8 (8.3s, 10 words, ?),
    //       u9 55.6–62.0 (6.4s, 16 words, ?)          => 28.8s, 57 words, 4 turns, 3 questions; interrupts Priya at u4
    // Sam   u2 10.0–13.2 (3.2s, 4 words), u5 26.5–28.9 (2.4s, 5 words), u8 47.5–55.0 (7.5s, 16 words)
    //                                                 => 13.1s, 25 words, 3 turns, 0 questions
    // Priya u3 13.8–21.0 (7.2s, 18 words), u7 38.4–47.0 (8.6s, 20 words, ?), u10 62.5–65.0 (2.5s, 5 words)
    //                                                 => 18.3s, 43 words, 3 turns, 1 question; interrupted at u3
    // Shares: seconds / 60.2 and words / 125.
    [Theory]
    [InlineData("Dana Lee", 28.8, 0.4784, 57, 0.456, 4, 1, 0, 3)]
    [InlineData("Sam Ortiz", 13.1, 0.2176, 25, 0.200, 3, 0, 0, 0)]
    [InlineData("Priya Nair", 18.3, 0.3040, 43, 0.344, 3, 0, 1, 1)]
    public async Task Sample_PerParticipant(
        string speaker,
        double seconds,
        double secondsShare,
        int words,
        double wordShare,
        int turns,
        int interruptionsGiven,
        int interruptionsReceived,
        int questions)
    {
        var (session, result) = await CalculateSampleAsync();
        var participantId = session.Participants.Single(p => p.DisplayLabel == speaker).Id;

        var metrics = For(result, participantId);

        Assert.Equal(seconds, metrics.SpeakingSeconds, Precision);
        Assert.Equal(secondsShare, metrics.SpeakingShare!.Value, Precision);
        Assert.Equal(words, metrics.Words);
        Assert.Equal(wordShare, metrics.WordShare!.Value, Precision);
        Assert.Equal(turns, metrics.Turns);
        Assert.Equal(interruptionsGiven, metrics.InterruptionsGiven);
        Assert.Equal(interruptionsReceived, metrics.InterruptionsReceived);
        Assert.Equal(questions, metrics.Questions);
    }

    [Fact]
    public async Task Sample_HasOneInterruption_DanaCutsInOnPriya()
    {
        var (session, result) = await CalculateSampleAsync();
        string IdOf(string label) => session.Participants.Single(p => p.DisplayLabel == label).Id;

        var interruption = Assert.Single(result.Interruptions);
        Assert.Equal("u0004", interruption.UtteranceId);
        Assert.Equal(IdOf("Dana Lee"), interruption.InterrupterId);
        Assert.Equal(IdOf("Priya Nair"), interruption.InterruptedId);
        Assert.Equal(20.4, interruption.AtSeconds!.Value, Precision);
    }

    [Fact]
    public void ConsecutiveUtterancesBySameSpeaker_AreOneTurn()
    {
        // a, a, b, a => a has 2 turns, b has 1.
        var result = TurnTakingMetrics.Calculate(CreateSession(
            new("u0001", "a", 0, 1, "One.", false),
            new("u0002", "a", 1, 2, "Still me.", false),
            new("u0003", "b", 2, 3, "Me now.", false),
            new("u0004", "a", 3, 4, "Back.", false)));

        Assert.Equal(2, For(result, "a").Turns);
        Assert.Equal(1, For(result, "b").Turns);
    }

    [Fact]
    public void OverlapWithOwnPreviousUtterance_IsNotAnInterruption()
    {
        var result = TurnTakingMetrics.Calculate(CreateSession(
            new("u0001", "a", 0, 5, "Long point.", false),
            new("u0002", "a", 4, 6, "Continuing.", true)));

        Assert.Empty(result.Interruptions);
        Assert.Equal(0, For(result, "a").InterruptionsGiven);
        Assert.Equal(0, For(result, "a").InterruptionsReceived);
    }

    [Fact]
    public void UntimedUtterances_CountWordsButHaveNoSecondsShare()
    {
        var result = TurnTakingMetrics.Calculate(CreateSession(
            new("u0001", "a", null, null, "Three words here.", false),
            new("u0002", "b", null, null, "One.", false)));

        Assert.Equal(0, result.TotalSpeakingSeconds);
        Assert.Null(For(result, "a").SpeakingShare);
        Assert.Equal(3, For(result, "a").Words);
        Assert.Equal(0.75, For(result, "a").WordShare!.Value, Precision);
    }

    [Fact]
    public void EmptySession_HasZeroTotalsAndNullShares()
    {
        var result = TurnTakingMetrics.Calculate(CreateSession());

        Assert.Equal(0, result.TotalWords);
        Assert.Empty(result.Interruptions);
        Assert.All(result.Participants, p =>
        {
            Assert.Equal(0, p.Turns);
            Assert.Null(p.SpeakingShare);
            Assert.Null(p.WordShare);
        });
    }

    [Fact]
    public void UtteranceWithSeveralQuestionMarks_IsOneQuestion()
    {
        var result = TurnTakingMetrics.Calculate(CreateSession(
            new Utterance("u0001", "a", 0, 1, "Why? And when?", false)));

        Assert.Equal(1, For(result, "a").Questions);
    }

    [Theory]
    [InlineData("Notes are at https://wiki.example.com/page?id=42", false)] // the lenses only see "[url]"
    [InlineData("See www.example.com/search?q=budget", false)]
    [InlineData("Is it at https://wiki.example.com/page?id=42?", true)]
    public void QuestionMarkInsideALink_IsNoQuestion(string text, bool question) =>
        Assert.Equal(question, TurnTakingMetrics.IsQuestion(new Utterance("u0001", "a", 0, 1, text, false)));

    [Fact]
    public void PunctuationOnlyTokens_AreNotWords()
    {
        var result = TurnTakingMetrics.Calculate(CreateSession(
            new Utterance("u0001", "a", 0, 1, "Well — maybe... 24th?", false)));

        Assert.Equal(3, For(result, "a").Words);
    }
}
