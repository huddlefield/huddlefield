namespace Huddlefield.Core;

/// <summary>The replies from one person to another in one session, counted per code.</summary>
/// <param name="From">Participant id of the person replying.</param>
/// <param name="To">Participant id of the person replied to.</param>
/// <param name="Codes">Code → number of replies; only codes that occur.</param>
public sealed record ReplyPair(string From, string To, IReadOnlyDictionary<string, int> Codes)
{
    /// <summary>All replies from <see cref="From"/> to <see cref="To"/>.</summary>
    public int Replies => Codes.Values.Sum();
}
