using System.Text.RegularExpressions;

namespace Huddlefield.Core;

/// <summary>
/// Checks the invariants every <see cref="Session"/> must hold before analysis.
/// </summary>
public static partial class SessionValidator
{
    /// <summary>
    /// Returns one message per violated invariant; an empty list means the session is valid.
    /// </summary>
    public static IReadOnlyList<string> Validate(Session session)
    {
        ArgumentNullException.ThrowIfNull(session);

        var errors = new List<string>();

        foreach (var id in Duplicates(session.Participants.Select(p => p.Id)))
        {
            errors.Add($"Participant id '{id}' is used more than once.");
        }

        // ADR 0007: workspace pseudonyms are given for everyone (identity resolution) or for no one (the
        // redactor numbers by speaking order).
        var given = session.Participants.Where(p => p.Pseudonym is not null).Select(p => p.Pseudonym!).ToList();
        if (given.Count > 0 && given.Count < session.Participants.Count)
        {
            errors.Add("Some participants have a pseudonym and some don't: either every participant has one or none does.");
        }

        foreach (var pseudonym in given.Where(p => !PseudonymPattern().IsMatch(p)))
        {
            errors.Add($"Pseudonym '{pseudonym}' must be P followed by a number, e.g. P3.");
        }

        if (session.Participants.Any(p => p.Pseudonym == "P0" && p.Id != Participant.UnknownSpeakerId))
        {
            errors.Add("Pseudonym 'P0' is reserved for the unknown speaker.");
        }

        foreach (var pseudonym in Duplicates(given))
        {
            errors.Add($"Pseudonym '{pseudonym}' is used more than once.");
        }

        foreach (var id in Duplicates(session.Utterances.Select(u => u.Id)))
        {
            errors.Add($"Utterance id '{id}' is used more than once.");
        }

        var participantIds = session.Participants.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var utterance in session.Utterances)
        {
            if (!participantIds.Contains(utterance.ParticipantId))
            {
                errors.Add($"Utterance {utterance.Id} references unknown participant '{utterance.ParticipantId}'.");
            }

            if (utterance.StartSeconds is { } start && utterance.EndSeconds is { } end && end < start)
            {
                errors.Add($"Utterance {utterance.Id} ends ({end}s) before it starts ({start}s).");
            }
        }

        return errors;
    }

    [GeneratedRegex(@"^P(?:0|[1-9][0-9]*)$", RegexOptions.CultureInvariant)]
    private static partial Regex PseudonymPattern();

    private static IEnumerable<string> Duplicates(IEnumerable<string> ids) =>
        ids.GroupBy(id => id, StringComparer.Ordinal)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key);
}
