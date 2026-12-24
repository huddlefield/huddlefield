using Huddlefield.Core;
using Huddlefield.Privacy;

namespace Huddlefield.Cli;

/// <summary>
/// What <see cref="IdentityStep"/> hands to the pipeline.
/// </summary>
/// <param name="Session">The session, with workspace pseudonyms set.</param>
/// <param name="Workspace">The team's workspace name, for messages.</param>
/// <param name="OtherNames">Participant id → the linked person's name and other aliases, for the redactor to scrub
/// from text (rule 2).</param>
/// <param name="PersonIds">Participant id → the linked person, for storing results.</param>
/// <param name="PersonNames">Participant id → the linked person's name, for messages and the consent footer.</param>
/// <param name="Consents">Participant id → that person's newest consent record; absent means none (rule 5).</param>
/// <param name="AbsentPeople">The workspace's other people, who didn't speak; their names are scrubbed too (rule 2).</param>
internal sealed record IdentityOutcome(
    Session Session,
    string Workspace,
    IReadOnlyDictionary<string, IReadOnlyList<string>> OtherNames,
    IReadOnlyDictionary<string, Guid> PersonIds,
    IReadOnlyDictionary<string, string> PersonNames,
    IReadOnlyDictionary<string, ConsentRecord> Consents,
    IReadOnlyList<AbsentPerson> AbsentPeople);
