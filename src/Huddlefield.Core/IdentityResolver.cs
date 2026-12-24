using System.Globalization;

namespace Huddlefield.Core;

/// <summary>
/// Links speaker labels to workspace people in code, never by asking a model (rule 6, ADR 0007).
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>An exact alias (the trimmed label, case-sensitive) links automatically.</item>
/// <item>A close match is only suggested: the same name after ignoring case, accents, dots and "Last, First"
/// order, or the same surname with a matching first initial ("S. Chen" and "Sarah Chen").</item>
/// <item>The unknown speaker is not a person: it never needs a link and gets <see cref="UnknownSpeakerPseudonym"/>.</item>
/// </list>
/// </remarks>
public static class IdentityResolver
{
    /// <summary>The unknown speaker's pseudonym; no person has it, because workspace numbering starts at 1.</summary>
    public const string UnknownSpeakerPseudonym = "P0";

    public static IdentityResolution Resolve(Session session, IReadOnlyList<Person> people)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(people);

        var labels = new List<LabelResolution>();
        foreach (var participant in session.Participants.Where(p => p.Id != Participant.UnknownSpeakerId))
        {
            var label = participant.DisplayLabel.Trim();
            var match = people.FirstOrDefault(p => p.Aliases.Contains(label, StringComparer.Ordinal));
            IReadOnlyList<Person> suggestions = match is not null
                ? []
                : [.. people
                    .Where(p => p.Aliases.Prepend(p.DisplayName).Any(name => IsClose(Normalize(name), Normalize(label))))
                    .OrderBy(p => PseudonymNumber(p.Pseudonym))];
            labels.Add(new LabelResolution(participant, match, suggestions));
        }

        return new IdentityResolution(labels);
    }

    /// <summary>The session with every participant's workspace pseudonym set.</summary>
    /// <exception cref="InvalidOperationException">The resolution is incomplete or belongs to another session.</exception>
    public static Session Apply(Session session, IdentityResolution resolution)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(resolution);
        if (!resolution.IsComplete)
        {
            throw new InvalidOperationException("Every speaker label must link to its own person before pseudonyms are applied.");
        }

        var pseudonyms = resolution.Labels.ToDictionary(l => l.Participant.Id, l => l.Match!.Pseudonym, StringComparer.Ordinal);
        pseudonyms[Participant.UnknownSpeakerId] = UnknownSpeakerPseudonym;
        return session with
        {
            Participants = [.. session.Participants.Select(p => p with
            {
                Pseudonym = pseudonyms.TryGetValue(p.Id, out var pseudonym)
                    ? pseudonym
                    : throw new InvalidOperationException($"The resolution has no entry for participant '{p.Id}'."),
            })],
        };
    }

    private static int PseudonymNumber(string pseudonym) =>
        int.TryParse(pseudonym.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : int.MaxValue;

    // Lower case without accents, "Last, First" turned round, dots as spaces, single spaces: "Chen, S." → "s chen".
    private static string Normalize(string name)
    {
        var text = AccentFolding.Remove(name.Trim()).ToLowerInvariant();
        var comma = text.IndexOf(',', StringComparison.Ordinal);
        if (comma > 0 && text.IndexOf(',', comma + 1) < 0)
        {
            text = $"{text[(comma + 1)..]} {text[..comma]}";
        }

        return string.Join(' ', text.Replace('.', ' ').Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries));
    }

    private static bool IsClose(string a, string b)
    {
        if (a == b)
        {
            return true;
        }

        var left = a.Split(' ');
        var right = b.Split(' ');
        return left.Length >= 2 && right.Length >= 2
            && left[^1] == right[^1]
            && (left[0].Length == 1 || right[0].Length == 1)
            && left[0][0] == right[0][0];
    }
}
