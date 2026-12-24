namespace Huddlefield.Core;

/// <summary>
/// What one remedy-selection call sees (ADR 0012): the matched entry and its remedies, the numbers that triggered it and
/// a bounded set of redacted lines from the meeting just analysed. Pseudonyms only, never names or the map (rule 2).
/// Built by <see cref="RemedySelection.BuildInput"/>.
/// </summary>
/// <param name="Entry">The matched entry.</param>
/// <param name="Remedies">The entry's remedies, the only ids an answer may pick.</param>
/// <param name="Subject">The pseudonym a person entry is about; null for a group entry.</param>
/// <param name="People">Everyone in the meeting.</param>
/// <param name="Conditions">The trigger's conditions, in trigger order.</param>
/// <param name="MatchedSessions">How many sessions in a row the trigger held in, this one included; their numbers aren't
/// sent (rule 2: no raw metrics history).</param>
/// <param name="CurrentValues">This meeting's value per condition, in condition order.</param>
/// <param name="Evidence">Lines of the meeting just analysed, in transcript order; the only ids an answer may cite.</param>
public sealed record SelectionInput(
    SelectionEntry Entry,
    IReadOnlyList<Remedy> Remedies,
    string? Subject,
    IReadOnlyList<RedactedParticipant> People,
    IReadOnlyList<SelectionCondition> Conditions,
    int MatchedSessions,
    IReadOnlyList<double> CurrentValues,
    IReadOnlyList<SelectionLine> Evidence)
{
    /// <summary>The utterance ids an answer may cite; read from <see cref="Evidence"/> each time, so a copy made with
    /// <c>with</c> never keeps the old ids.</summary>
    public IReadOnlySet<string> CitableIds => Evidence.Select(l => l.Id).ToHashSet(StringComparer.Ordinal);
}
