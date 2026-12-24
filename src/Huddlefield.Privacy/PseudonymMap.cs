using Huddlefield.Core;

namespace Huddlefield.Privacy;

/// <summary>
/// Pseudonym → display label for one session. Lives in memory only; it has no way to list or serialize
/// its contents and must never reach a model (rule 2). Used to restore names in the local report.
/// </summary>
/// <remarks>
/// <see cref="Reidentify"/> replaces whole pseudonyms only (P1 never matches inside P12 or MP1). Text that already
/// looked like a pseudonym before redaction was escaped to "P#1" by <see cref="Redactor"/>, so it is left alone.
/// </remarks>
public sealed class PseudonymMap : IReidentifier
{
    private readonly Dictionary<string, string> _labels;
    private readonly Dictionary<string, string> _participantIds;

    internal PseudonymMap(Dictionary<string, string> labels, Dictionary<string, string> participantIds)
    {
        _labels = labels;
        _participantIds = participantIds;
    }

    public bool TryGetLabel(string pseudonym, out string label) =>
        _labels.TryGetValue(pseudonym, out label!);

    public string Reidentify(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return PseudonymText.Pattern().Replace(text, m => _labels.TryGetValue(m.Value, out var label) ? label : m.Value);
    }

    public string? ParticipantId(string pseudonym) =>
        _participantIds.TryGetValue(pseudonym, out var id) ? id : null;

    // Never print the contents: a logged or interpolated map would leak every name.
    public override string ToString() => $"{nameof(PseudonymMap)} ({_labels.Count} entries)";
}
