namespace Huddlefield.Core;

/// <summary>
/// An utterance with its speaker pseudonymized and names, emails and phone numbers removed from the text.
/// </summary>
/// <param name="Id">Same evidence id as the source <see cref="Utterance"/> (u0001…).</param>
/// <param name="Pseudonym">The speaker's pseudonym.</param>
/// <param name="StartSeconds">Offset from the start of the session, if known.</param>
/// <param name="EndSeconds">Offset from the start of the session, if known.</param>
/// <param name="Text">Redacted text.</param>
/// <param name="Overlap">True when the utterance started before the previous speaker finished.</param>
public sealed record RedactedUtterance(
    string Id,
    string Pseudonym,
    double? StartSeconds,
    double? EndSeconds,
    string Text,
    bool Overlap);
