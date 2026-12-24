namespace Huddlefield.Core;

/// <summary>
/// Splits a redacted session into lens-call chunks (M4 Step 7). Pure and deterministic: the same session and limits
/// always give the same chunks. A session within the limits stays one chunk, identical to the session.
/// </summary>
public static class SessionChunks
{
    // A transcript line also carries its id, time, pseudonym and markers ("u0042 [12:05] P3 (overlap): " is 28
    // characters, plus a line break) and its text as sent, with &, < and > escaped; English runs at about four
    // characters a token. An estimate on purpose: exact counts would need an API call per chunk.
    private const int LineOverheadCharacters = 30;
    private const int CharactersPerToken = 4;

    /// <summary>The chunks in transcript order; each one's first <see cref="RedactedSession.ContextUtterances"/>
    /// utterances are context from the chunk before.</summary>
    public static IReadOnlyList<RedactedSession> Split(RedactedSession session, LensChunking chunking)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(chunking);
        ArgumentOutOfRangeException.ThrowIfLessThan(chunking.MaxUtterances, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(chunking.MaxTokens, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(chunking.OverlapUtterances);

        var utterances = session.Utterances;
        var chunks = new List<RedactedSession>();
        var start = 0;
        while (start < utterances.Count)
        {
            // At least one utterance per chunk, even one longer than the token limit on its own.
            var end = start + 1;
            var tokens = Tokens(utterances[start]);
            while (end < utterances.Count && end - start < chunking.MaxUtterances && tokens + Tokens(utterances[end]) <= chunking.MaxTokens)
            {
                tokens += Tokens(utterances[end]);
                end++;
            }

            var context = Math.Min(chunking.OverlapUtterances, start);
            chunks.Add(start == 0 && end == utterances.Count
                ? session
                : session with { Utterances = [.. utterances.Skip(start - context).Take(end - start + context)], ContextUtterances = context });
            start = end;
        }

        return chunks.Count == 0 ? [session] : chunks;
    }

    private static int Tokens(RedactedUtterance utterance) =>
        (SentLength(utterance.Text) + LineOverheadCharacters + CharactersPerToken - 1) / CharactersPerToken;

    // &amp; adds 4 characters, &lt; and &gt; 3 each (LensRunner's escaping).
    private static int SentLength(string text) =>
        text.Length + text.Sum(c => c switch { '&' => 4, '<' or '>' => 3, _ => 0 });
}
