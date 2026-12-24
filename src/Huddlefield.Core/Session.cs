namespace Huddlefield.Core;

/// <summary>
/// A normalized conversation transcript. Every ingest adapter produces one; every lens consumes one.
/// Check invariants with <see cref="SessionValidator.Validate"/>.
/// </summary>
/// <param name="Id">Session id.</param>
/// <param name="Title">Meeting title, if the source has one.</param>
/// <param name="StartTime">When the session started, if known.</param>
/// <param name="Source">Where the transcript came from, e.g. the file name.</param>
/// <param name="Language">BCP 47 language tag, if known.</param>
/// <param name="Participants">Everyone who speaks in the session.</param>
/// <param name="Utterances">Utterances in transcript order.</param>
/// <param name="AdapterWarnings">Problems the adapter worked around, e.g. a cue without a speaker.</param>
public sealed record Session(
    string Id,
    string? Title,
    DateTimeOffset? StartTime,
    string Source,
    string? Language,
    IReadOnlyList<Participant> Participants,
    IReadOnlyList<Utterance> Utterances,
    IReadOnlyList<string> AdapterWarnings);
