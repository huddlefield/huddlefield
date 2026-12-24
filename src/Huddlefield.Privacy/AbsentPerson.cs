namespace Huddlefield.Privacy;

/// <summary>
/// A workspace person who didn't speak in this session. Their names are scrubbed from text all the same, to their own
/// stable workspace pseudonym (M4 Step 0, rule 2); they are never a participant.
/// </summary>
/// <param name="Pseudonym">Their workspace pseudonym, e.g. P3.</param>
/// <param name="DisplayName">Their name, which re-identification restores in the local report only.</param>
/// <param name="Aliases">Every speaker label they appeared under; generic ones such as "Speaker 4" are skipped.</param>
public sealed record AbsentPerson(string Pseudonym, string DisplayName, IReadOnlyList<string> Aliases);
