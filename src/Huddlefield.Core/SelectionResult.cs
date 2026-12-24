namespace Huddlefield.Core;

/// <summary>
/// The answer of one remedy-selection call (ADR 0012). The remedy and evidence ids may be stored; the explanation is
/// model prose, shown to the coach only and never stored.
/// </summary>
/// <param name="Status">Completed, Inconclusive (no valid answer after the retry, or an answer code dropped), or Failed
/// (the API call failed).</param>
/// <param name="RemedyIds">One or two of the entry's remedy ids, best fit first; empty unless completed.</param>
/// <param name="Explanation">Why they fit, with pseudonyms until re-identified; empty unless completed.</param>
/// <param name="Evidence">Cited utterance ids; empty unless completed.</param>
/// <param name="Attempts">Model calls made: 1, or 2 after a retry.</param>
/// <param name="Reason">Why it is inconclusive or failed; null when completed.</param>
/// <param name="Usage">Tokens used, when the responses reported any.</param>
/// <param name="Model">The model the selection asked for.</param>
/// <param name="AnsweredModel">The model that answered, when the response named one.</param>
/// <param name="Version">selection.json <c>version</c>.</param>
public sealed record SelectionResult(
    LensStatus Status,
    IReadOnlyList<string> RemedyIds,
    string Explanation,
    IReadOnlyList<string> Evidence,
    int Attempts,
    string? Reason,
    LensUsage? Usage,
    string Model,
    string? AnsweredModel,
    int Version);
