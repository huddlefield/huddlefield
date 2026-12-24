namespace Huddlefield.Core.Tests;

public class SessionChunksTests
{
    // Seven short utterances: each estimates at (4 + 30 + 3) / 4 = 9 tokens.
    private static RedactedSession Session(int count = 7, string text = "Okay") => new(
        [new RedactedParticipant("P1", ConversationRole.Facilitator), new RedactedParticipant("P2", ConversationRole.Member)],
        [.. Enumerable.Range(1, count).Select(i => new RedactedUtterance($"u{i:0000}", i % 2 == 1 ? "P1" : "P2", i, i + 1, text, false))]);

    // "u0002 u0003 | 1": a chunk's utterance ids and how many of them are context (arrays would compare by reference).
    private static List<string> Shape(IReadOnlyList<RedactedSession> chunks) =>
        [.. chunks.Select(c => $"{string.Join(' ', c.Utterances.Select(u => u.Id))} | {c.ContextUtterances}")];

    [Fact]
    public void SessionWithinTheLimits_IsOneChunk_TheSessionItself()
    {
        var session = Session();

        var chunk = Assert.Single(SessionChunks.Split(session, new LensChunking(150, 12000, 6)));

        Assert.Same(session, chunk);
        Assert.Equal(0, chunk.ContextUtterances);
    }

    [Fact]
    public void MaxUtterances_EndsAChunk_AndTheOverlapComesAlongAsContext()
    {
        var chunks = SessionChunks.Split(Session(), new LensChunking(MaxUtterances: 3, MaxTokens: 12000, OverlapUtterances: 2));

        Assert.Equal(
            [
                "u0001 u0002 u0003 | 0",
                "u0002 u0003 u0004 u0005 u0006 | 2",
                "u0005 u0006 u0007 | 2",
            ],
            Shape(chunks));
        Assert.All(chunks, c => Assert.Equal(2, c.Participants.Count));
    }

    // Limits that end a chunk, with the chunks they give: (utterance count, text length) → ids | context lines per chunk.
    [Theory]
    // 100 characters estimate at 33 tokens; 70 tokens fit two.
    [InlineData(5, 100, 150, 70, 0, "u0001 u0002 | 0, u0003 u0004 | 0, u0005 | 0")]
    // 50 '&' are sent as 250 characters of "&amp;", 70 tokens: 70 tokens fit one, though 50 characters would fit three.
    [InlineData(3, 50, 150, 70, 0, "u0001 | 0, u0002 | 0, u0003 | 0", '&')]
    // One utterance over the token limit is a chunk on its own.
    [InlineData(2, 400, 150, 10, 1, "u0001 | 0, u0001 u0002 | 1")]
    // More overlap than came before: it takes what there is.
    [InlineData(3, 4, 1, 12000, 5, "u0001 | 0, u0001 u0002 | 1, u0001 u0002 u0003 | 2")]
    public void Limits_DecideWhereAChunkEnds(int count, int textLength, int maxUtterances, int maxTokens, int overlap, string expected, char fill = 'a')
    {
        var chunks = SessionChunks.Split(Session(count, new string(fill, textLength)), new LensChunking(maxUtterances, maxTokens, overlap));

        Assert.Equal(expected, string.Join(", ", Shape(chunks)));
    }

    [Fact]
    public void EveryUtteranceIsCodedInExactlyOneChunk()
    {
        var chunks = SessionChunks.Split(Session(40), new LensChunking(7, 12000, 3));

        var coded = chunks.SelectMany(c => c.CodedUtterances).Select(u => u.Id);
        Assert.Equal(Session(40).Utterances.Select(u => u.Id), coded);
    }

    [Theory]
    [InlineData(0, 1, 0)]
    [InlineData(1, 0, 0)]
    [InlineData(1, 1, -1)]
    public void InvalidLimits_Throw(int maxUtterances, int maxTokens, int overlap) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => SessionChunks.Split(Session(), new LensChunking(maxUtterances, maxTokens, overlap)));
}
