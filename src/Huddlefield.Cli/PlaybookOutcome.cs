using Huddlefield.Core;
using Huddlefield.Reports;

namespace Huddlefield.Cli;

/// <summary>What the playbook part of <c>analyze</c> found (M5 Steps 4, 6 and 7).</summary>
/// <param name="Matches">The playbook matches, in matcher order.</param>
/// <param name="Checks">Earlier suggestions' checks for the report: each one changed this run, and the latest one per entry
/// for each subject of this meeting (or the team).</param>
/// <param name="Hidden">Earlier suggestions left out of <paramref name="Checks"/> because their person's consent doesn't
/// cover them (rule 5).</param>
/// <param name="Consents">Person id → the scopes of their current consent, as the matcher read them; the suggestion step
/// cites only what the matcher counted.</param>
internal sealed record PlaybookOutcome(
    IReadOnlyList<PlaybookMatch> Matches, IReadOnlyList<CheckShown> Checks, int Hidden,
    IReadOnlyDictionary<Guid, IReadOnlySet<ConsentScope>> Consents)
{
    public static PlaybookOutcome None { get; } = new([], [], 0, new Dictionary<Guid, IReadOnlySet<ConsentScope>>());
}
