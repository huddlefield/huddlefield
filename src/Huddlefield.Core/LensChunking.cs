namespace Huddlefield.Core;

/// <summary>
/// How a long session is split into lens calls (lens.json <c>chunking</c>, M4 Step 7). A chunk ends at whichever
/// limit it reaches first, on an utterance boundary; each chunk after the first also gets the utterances just before
/// it as context, which the model reads but does not code.
/// </summary>
/// <param name="MaxUtterances">Utterances a chunk codes at most. Every lens writes about one finding per utterance, so
/// this keeps the answer within the output token limit.</param>
/// <param name="MaxTokens">Estimated transcript tokens a chunk codes at most (characters ÷ 4, see
/// <see cref="SessionChunks"/>).</param>
/// <param name="OverlapUtterances">Utterances before a chunk passed along as context.</param>
public sealed record LensChunking(int MaxUtterances, int MaxTokens, int OverlapUtterances);
