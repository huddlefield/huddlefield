namespace Huddlefield.Store;

/// <summary>
/// One person's stored turn-taking numbers in a session, as the MCP server may read them (ADR 0013). It has the
/// person's id (for the consent check, never returned) and pseudonym, but no field for a name or alias.
/// </summary>
/// <param name="PersonId">Whose numbers these are; used only to read their consent.</param>
/// <param name="Pseudonym">Their workspace pseudonym (P3).</param>
/// <param name="SpeakingSeconds">Seconds they spoke.</param>
/// <param name="SpeakingShare">Their share of speaking time; null when the transcript had no timing.</param>
/// <param name="Words">Words they spoke.</param>
/// <param name="WordShare">Their share of the words; null when nobody spoke a word.</param>
/// <param name="Turns">Their turns.</param>
/// <param name="InterruptionsGiven">Times they started while someone else was speaking.</param>
/// <param name="InterruptionsReceived">Times someone started while they were speaking.</param>
/// <param name="Questions">Their utterances with a question mark.</param>
public sealed record MetricsRow(
    Guid PersonId,
    string Pseudonym,
    double SpeakingSeconds,
    double? SpeakingShare,
    int Words,
    double? WordShare,
    int Turns,
    int InterruptionsGiven,
    int InterruptionsReceived,
    int Questions);
