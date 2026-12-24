using System.Globalization;
using System.Text.RegularExpressions;
using Huddlefield.Core;

namespace Huddlefield.Privacy;

/// <summary>
/// Turns a validated <see cref="Session"/> into a <see cref="RedactedSession"/> plus a local
/// <see cref="PseudonymMap"/>.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Pseudonyms: when every participant has one (workspace pseudonyms from identity resolution, ADR 0007), they
/// are used as given; when none has one, P1…Pn follow the order in which participants first speak.</item>
/// <item>Participant names in text: the full label and each part (split on spaces and hyphens, punctuation at a part's ends
/// dropped, single letters skipped), with and without accents, whole words, matched with the name's own
/// capitalization or in all caps ("Will" and "WILL", not the word "will"). The same goes for any other names the
/// caller gives for a participant, such as the linked person's name and aliases when the label is "Speaker 2"
/// (ADR 0007).</item>
/// <item>A name part shared by several participants becomes "[person]".</item>
/// <item>Workspace people who didn't speak (M4 Step 0): their names and non-generic aliases become their own workspace
/// pseudonym; a part they share with a speaker stays the speaker's.</item>
/// <item>Emails, URLs, IP addresses, @handles and phone numbers become "[email]", "[url]", "[ip]",
/// "[handle]" and "[phone]" (see <see cref="ContactDetails"/>).</item>
/// <item>Not covered yet: names of people outside the workspace, organisations and places (needs NER); nicknames and
/// initials ("Dan", "D.L."); IPv6; phone numbers without a country code from outside North America. Text that already looks like a pseudonym ("P1") is escaped to "P#1".</item>
/// </list>
/// </remarks>
public static partial class Redactor
{
    private const string AmbiguousName = "[person]";
    private static readonly char[] NameSeparators = [' ', '\t', '-'];
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(1);

    /// <param name="session">A validated session.</param>
    /// <param name="otherNames">Participant id → further names that person goes by, scrubbed from text like the
    /// label. They never become labels in the map.</param>
    /// <param name="absent">Workspace people who didn't speak: their names and aliases become their own pseudonym in
    /// text (a speaker wins a name part they share), and the map can re-identify them in local text only. Their
    /// pseudonyms are workspace pseudonyms, so pass them only with a session that has workspace pseudonyms too.</param>
    public static RedactionResult Redact(
        Session session, IReadOnlyDictionary<string, IReadOnlyList<string>>? otherNames = null, IReadOnlyList<AbsentPerson>? absent = null)
    {
        ArgumentNullException.ThrowIfNull(session);

        var pseudonyms = AssignPseudonyms(session);
        // Someone who did speak is a participant, not absent, even if the caller listed them.
        var speaking = pseudonyms.Values.ToHashSet(StringComparer.Ordinal);
        IReadOnlyList<AbsentPerson> others = [.. (absent ?? []).Where(a => !speaking.Contains(a.Pseudonym))];
        var replacements = BuildNameReplacements(session, pseudonyms, otherNames, others);
        var namePattern = BuildNamePattern(replacements.Keys);

        var participants = session.Participants
            .OrderBy(p => int.Parse(pseudonyms[p.Id].AsSpan(1), CultureInfo.InvariantCulture))
            .Select(p => new RedactedParticipant(pseudonyms[p.Id], p.Role))
            .ToList();

        var utterances = session.Utterances
            .Select(u => new RedactedUtterance(
                u.Id,
                pseudonyms[u.ParticipantId],
                u.StartSeconds,
                u.EndSeconds,
                RedactText(u.Text, namePattern, replacements),
                u.Overlap))
            .ToList();

        var labels = session.Participants.ToDictionary(p => pseudonyms[p.Id], p => p.DisplayLabel, StringComparer.Ordinal);
        foreach (var person in others)
        {
            labels.TryAdd(person.Pseudonym, person.DisplayName);
        }

        var ids = session.Participants.ToDictionary(p => pseudonyms[p.Id], p => p.Id, StringComparer.Ordinal);
        return new RedactionResult(new RedactedSession(participants, utterances), new PseudonymMap(labels, ids));
    }

    private static Dictionary<string, string> AssignPseudonyms(Session session)
    {
        var given = session.Participants.Count(p => p.Pseudonym is not null);
        if (given == session.Participants.Count && given > 0)
        {
            return session.Participants.ToDictionary(p => p.Id, p => p.Pseudonym!, StringComparer.Ordinal);
        }

        if (given > 0)
        {
            throw new ArgumentException(
                "Some participants have a pseudonym and some don't; validate the session first.", nameof(session));
        }

        var order = session.Utterances.Select(u => u.ParticipantId)
            .Concat(session.Participants.Select(p => p.Id))
            .Distinct(StringComparer.Ordinal);

        var pseudonyms = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var id in order)
        {
            pseudonyms[id] = PseudonymText.Of(pseudonyms.Count + 1);
        }

        return pseudonyms;
    }

    // Spelling of a name as it may appear in text → its replacement.
    private static Dictionary<string, string> BuildNameReplacements(
        Session session, Dictionary<string, string> pseudonyms, IReadOnlyDictionary<string, IReadOnlyList<string>>? otherNames,
        IReadOnlyList<AbsentPerson> absent)
    {
        var replacements = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var participant in session.Participants.Where(p => p.Id != Participant.UnknownSpeakerId))
        {
            // A generic label ("Speaker 2"), as the speaker's label or a stored alias, is no name: its parts would turn the
            // ordinary word "Speaker" into a pseudonym.
            IReadOnlyList<string> extra = otherNames is not null && otherNames.TryGetValue(participant.Id, out var given) ? given : [];
            var names = extra.Prepend(participant.DisplayLabel).Where(n => !GenericLabel().IsMatch(n.Trim()));
            Add(replacements, Spellings(names), pseudonyms[participant.Id], fixedSpellings: null);
        }

        // Speakers win name parts they share with absent people (B1): the name is removed either way, and the speaker's
        // references stay meaningful. Absent people's full names are still theirs.
        var speakerSpellings = replacements.Keys.ToHashSet(StringComparer.Ordinal);
        foreach (var person in absent)
        {
            // A person created from a generic label ("people new 'Speaker 4'") has it as their name too.
            var names = person.Aliases.Prepend(person.DisplayName).Where(n => !GenericLabel().IsMatch(n.Trim()));
            Add(replacements, Spellings(names), person.Pseudonym, speakerSpellings);
        }

        return replacements;
    }

    // Every way a person's names may be written: full names and parts (punctuation trimmed, single letters skipped),
    // with and without accents, as written and in all caps.
    private static IEnumerable<string> Spellings(IEnumerable<string> names) => names
        .Select(n => n.Trim())
        .Where(n => n.Length > 1)
        .SelectMany(name => name.Split(NameSeparators, StringSplitOptions.RemoveEmptyEntries)
            .Select(TrimPunctuation)
            .Where(part => part.Length > 1)
            .Prepend(name))
        .SelectMany(v => new[] { v, AccentFolding.Remove(v) })
        .SelectMany(v => new[] { v, v.ToUpperInvariant() })
        .Distinct(StringComparer.Ordinal);

    // A spelling that maps to two different people becomes "[person]"; spellings in fixedSpellings are left alone.
    private static void Add(Dictionary<string, string> replacements, IEnumerable<string> spellings, string pseudonym, HashSet<string>? fixedSpellings)
    {
        foreach (var spelling in spellings)
        {
            if (fixedSpellings is not null && fixedSpellings.Contains(spelling))
            {
                continue;
            }

            replacements[spelling] = replacements.TryGetValue(spelling, out var existing) && existing != pseudonym ? AmbiguousName : pseudonym;
        }
    }

    // Labels a transcript gives instead of a name ("Speaker 4", "Guest", "Unknown speaker"); as words they're ordinary
    // speech, so an absent person's alias like that is not scrubbed (C1).
    [GeneratedRegex(@"^(?:speaker|participant|guest|unknown speaker)(?:\s*\d+)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex GenericLabel();

    // Longest spelling first, so "Sam Ortiz" wins over "Sam". Letters or digits on either side mean it's part
    // of a longer word ("Samantha").
    private static Regex? BuildNamePattern(IEnumerable<string> spellings)
    {
        var alternatives = spellings.OrderByDescending(s => s.Length).Select(Regex.Escape).ToList();
        return alternatives.Count == 0
            ? null
            : new Regex($@"(?<![\p{{L}}\p{{N}}])(?:{string.Join('|', alternatives)})(?![\p{{L}}\p{{N}}])", RegexOptions.CultureInvariant, MatchTimeout);
    }

    // "Rivera," → "Rivera", "Jr." → "Jr": a name part is the letters and digits between its outer punctuation.
    private static string TrimPunctuation(string part)
    {
        var start = 0;
        var end = part.Length;
        while (start < end && !char.IsLetterOrDigit(part[start]))
        {
            start++;
        }

        while (end > start && !char.IsLetterOrDigit(part[end - 1]))
        {
            end--;
        }

        return part[start..end];
    }

    private static string RedactText(string text, Regex? namePattern, Dictionary<string, string> replacements)
    {
        // Text that already looks like a pseudonym ("the P1 project") becomes "P#1", so neither the model nor
        // re-identification can mistake it for a participant. Then contact details: an email often contains a
        // name ("dana.lee@…") and must go as a whole.
        var redacted = ContactDetails.Redact(PseudonymText.Pattern().Replace(text, "P#$1"));
        return namePattern is null ? redacted : namePattern.Replace(redacted, m => replacements[m.Value]);
    }
}
