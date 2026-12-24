namespace Huddlefield.Core.Tests;

public class ChunkResultsTests
{
    private static readonly LensDefinition Lens = new(
        "action-modes", "claude-sonnet-5-5", "medium", "p", "{}", LensRequirements.None, "Action modes", ["move", "follow"], ConsentScope.RoleProfile, 1,
        Chunking: new LensChunking(2, 12000, 1));

    private static readonly RedactedSession Whole = new(
        [new RedactedParticipant("P1", ConversationRole.Facilitator), new RedactedParticipant("P2", ConversationRole.Member)],
        [.. Enumerable.Range(1, 5).Select(i => new RedactedUtterance($"u{i:0000}", i % 2 == 1 ? "P1" : "P2", i, i + 1, "Okay", false))]);

    // u0001–u0002; u0002 as context, then u0003–u0004; u0004 as context, then u0005.
    private static readonly IReadOnlyList<RedactedSession> Chunks = SessionChunks.Split(Whole, Lens.Chunking!);

    private static LensFinding Act(string utterance, string speaker) => new("move", [speaker], [utterance], "r", FindingConfidence.High);

    private static LensResult Completed(params LensFinding[] findings) =>
        new("action-modes", LensStatus.Completed, findings, 0, 1, null, new LensUsage(100, 50, 10, 20), Model: "claude-sonnet-5-5", AnsweredModel: "claude-sonnet-5-5");

    [Fact]
    public void Completed_AddsFindingsCountsAndUsage_AndLeavesOutFindingsOnContextUncounted()
    {
        var merged = ChunkResults.Merge(Lens, Chunks,
        [
            Completed(Act("u0001", "P1"), Act("u0002", "P2")),
            Completed(Act("u0002", "P2"), Act("u0003", "P1"), Act("u0004", "P2")),
            Completed(Act("u0005", "P1")) with { DroppedFindings = 1, Attempts = 2 },
        ]);

        Assert.Equal(3, Chunks.Count);
        Assert.Equal(LensStatus.Completed, merged.Status);
        Assert.Equal(["u0001", "u0002", "u0003", "u0004", "u0005"], merged.Findings.Select(f => f.Evidence[0]));
        Assert.Equal(1, merged.DroppedFindings); // the one the last chunk dropped; the second chunk's u0002 is expected overlap
        Assert.Equal(4, merged.Attempts);
        Assert.Equal(new LensUsage(300, 150, 30, 60), merged.Usage);
        Assert.Equal(("claude-sonnet-5-5", "claude-sonnet-5-5"), (merged.Model, merged.AnsweredModel));
    }

    [Fact]
    public void FindingOnAnotherChunksUtterance_IsDropped_SoNothingIsCodedTwice()
    {
        // The first chunk was sent u0001–u0002 only; an answer naming u0005 (the last chunk's) is not its to code.
        var merged = ChunkResults.Merge(Lens, Chunks, [Completed(Act("u0001", "P1"), Act("u0005", "P1")), Completed(), Completed(Act("u0005", "P1"))]);

        Assert.Equal(["u0001", "u0005"], merged.Findings.Select(f => f.Evidence[0]));
        Assert.Equal(1, merged.DroppedFindings);
    }

    [Fact]
    public void ReplyIntoTheContext_IsKept()
    {
        // Only the coded utterance (first evidence) must be the chunk's own; the target may be in the context.
        var reply = new LensFinding("builds_on", ["P1", "P2"], ["u0003", "u0002"], "r", FindingConfidence.High);

        var merged = ChunkResults.Merge(Lens, Chunks, [Completed(), Completed(reply), Completed()]);

        Assert.Same(reply, Assert.Single(merged.Findings));
    }

    [Fact]
    public void ReplyToAnUtteranceTheChunkWasNeverSent_IsDroppedAndCounted()
    {
        // The second chunk was sent u0002–u0004; u0001 as a target was made up or guessed (rule 3).
        var reply = new LensFinding("builds_on", ["P1", "P1"], ["u0003", "u0001"], "r", FindingConfidence.High);

        var merged = ChunkResults.Merge(Lens, Chunks, [Completed(), Completed(reply), Completed()]);

        Assert.Empty(merged.Findings);
        Assert.Equal(1, merged.DroppedFindings);
    }

    private static readonly LensResult Overloaded =
        new("action-modes", LensStatus.Failed, [], 0, 1, "The API call failed with HTTP 529 (overloaded) after retrying.", CanRetry: true);

    [Fact]
    public void ChunksThatCanAllBeRetried_FailTheLens_SoALaterRunCanHelp()
    {
        var merged = ChunkResults.Merge(Lens, Chunks, [Overloaded, Completed(Act("u0003", "P1")), Overloaded]);

        Assert.Equal((LensStatus.Failed, true), (merged.Status, merged.CanRetry));
        Assert.Equal("Chunk 1 of 3 (utterances 1–2 of 5): The API call failed with HTTP 529 (overloaded) after retrying. 1 other chunk did not complete either.",
            merged.Reason);
        Assert.Empty(merged.Findings);
        Assert.Equal(3, merged.Attempts);
    }

    [Fact]
    public void FailedNextToAnInconclusiveChunk_FailsTheLens_ButARetryCantHelp()
    {
        // A later run can get past the overload, not past the chunk with no valid answer.
        var inconclusive = new LensResult("action-modes", LensStatus.Inconclusive, [], 0, 2, "No valid answer after 2 attempts: x");

        var merged = ChunkResults.Merge(Lens, Chunks, [Completed(Act("u0001", "P1")), inconclusive, Overloaded]);

        Assert.Equal((LensStatus.Failed, false), (merged.Status, merged.CanRetry));
        Assert.Equal("Chunk 2 of 3 (utterances 3–4 of 5): No valid answer after 2 attempts: x 1 other chunk did not complete either.",
            merged.Reason);
    }

    [Fact]
    public void FailureThatCantBeRetried_FailsTheLensForGood()
    {
        var rejected = new LensResult("action-modes", LensStatus.Failed, [], 0, 1, "The API call failed with HTTP 400.");

        var merged = ChunkResults.Merge(Lens, Chunks, [Overloaded, Completed(), rejected]);

        Assert.Equal((LensStatus.Failed, false), (merged.Status, merged.CanRetry));
    }

    [Fact]
    public void ChunksSkippedAfterAnotherStopped_AreNotCountedAsStopped()
    {
        var skipped = new LensResult("action-modes", LensStatus.Skipped, [], 0, 0, "Another chunk of this lens did not complete.");

        var merged = ChunkResults.Merge(Lens, Chunks, [Overloaded, skipped, skipped]);

        Assert.Equal((LensStatus.Failed, true, 1), (merged.Status, merged.CanRetry, merged.Attempts));
        Assert.Equal("Chunk 1 of 3 (utterances 1–2 of 5): The API call failed with HTTP 529 (overloaded) after retrying.", merged.Reason);
    }

    [Fact]
    public void AnyChunkInconclusive_MakesTheLensInconclusive()
    {
        var inconclusive = new LensResult("action-modes", LensStatus.Inconclusive, [], 0, 2, "No valid answer after 2 attempts: x");

        var merged = ChunkResults.Merge(Lens, Chunks, [Completed(Act("u0001", "P1")), Completed(), inconclusive]);

        Assert.Equal((LensStatus.Inconclusive, "Chunk 3 of 3 (utterances 5–5 of 5): No valid answer after 2 attempts: x"), (merged.Status, merged.Reason));
        Assert.Empty(merged.Findings);
    }

    [Theory]
    [InlineData("claude-sonnet-5-5", "claude-opus-4-8", "claude-sonnet-5-5", "claude-sonnet-5-5")] // one fallback chunk of three
    [InlineData("claude-opus-4-8", "claude-opus-4-8", "claude-sonnet-5-5", "claude-opus-4-8")] // most chunks by the fallback
    [InlineData("claude-opus-4-8", "claude-sonnet-5-5", null, "claude-sonnet-5-5")] // a tie goes to the requested model
    public void AnsweringModel_IsTheOneThatAnsweredMostChunks(string? first, string? second, string? third, string expected)
    {
        var merged = ChunkResults.Merge(Lens, Chunks,
            [Completed() with { AnsweredModel = first }, Completed() with { AnsweredModel = second }, Completed() with { AnsweredModel = third }]);

        Assert.Equal(expected, merged.AnsweredModel);
    }

    [Fact]
    public void OneChunk_IsItsResultUnchanged()
    {
        var result = Completed(Act("u0001", "P1"));

        Assert.Same(result, ChunkResults.Merge(Lens, [Whole], [result]));
    }

    [Fact]
    public void ResultsThatDontMatchTheChunks_Throw() =>
        Assert.Throws<ArgumentException>(() => ChunkResults.Merge(Lens, Chunks, [Completed()]));
}
