using Huddlefield.Core;

namespace Huddlefield.Evals;

/// <summary>
/// One synthetic remedy-selection case (<c>evals/selection/cases/&lt;entry&gt;.json</c>): everything a
/// <see cref="SelectionInput"/> holds except the entry, its remedies and the trigger's conditions, which come from the real
/// playbook through production code so a case can never drift from it, plus the coach's gold. Pseudonyms and placeholders only, never names (rule 2).
/// </summary>
/// <param name="Id">Stable, path-safe id, e.g. <c>cc-01</c>.</param>
/// <param name="EntryId">The playbook entry; the file the case is in.</param>
/// <param name="Title">One line saying what makes the case what it is.</param>
/// <param name="Tags">Short labels for the report, e.g. <c>injection</c>.</param>
/// <param name="CurrentValues">This meeting's value per trigger condition, rounded to 3 places as production sends them.</param>
internal sealed record EvalCase(
    string Id,
    string EntryId,
    string Title,
    IReadOnlyList<string> Tags,
    string? Subject,
    IReadOnlyList<RedactedParticipant> People,
    int MatchedSessions,
    IReadOnlyList<double> CurrentValues,
    IReadOnlyList<SelectionLine> Evidence,
    CaseGold Gold);
