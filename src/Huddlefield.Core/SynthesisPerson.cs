namespace Huddlefield.Core;

/// <summary>One person's turn-taking numbers in a synthesis input, by pseudonym only (rule 2).</summary>
/// <param name="Pseudonym">P1, P2…</param>
/// <param name="Role">facilitator, member or observer.</param>
/// <param name="SpeakingShare">Share of speaking time (0–1), or null without timing.</param>
/// <param name="Turns">Turns taken.</param>
/// <param name="InterruptionsGiven">Times this person started while someone else spoke.</param>
/// <param name="InterruptionsReceived">Times someone started while this person spoke.</param>
/// <param name="Questions">Utterances with a question mark.</param>
public sealed record SynthesisPerson(
    string Pseudonym,
    string Role,
    double? SpeakingShare,
    int Turns,
    int InterruptionsGiven,
    int InterruptionsReceived,
    int Questions);
