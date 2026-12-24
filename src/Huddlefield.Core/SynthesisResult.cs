namespace Huddlefield.Core;

/// <summary>
/// The summary of one analysis (ADR 0010). Shown in the report only, never stored: it is model prose.
/// </summary>
/// <param name="Status">Completed, Inconclusive (no valid answer after the retry), or Failed (the API call failed).</param>
/// <param name="Observations">Checked observations; empty unless completed.</param>
/// <param name="Dropped">Observations dropped for citing what wasn't sent, an unknown person or pattern, or disallowed
/// wording (rules 3 and 4).</param>
/// <param name="Attempts">Model calls made: 1, or 2 after a retry.</param>
/// <param name="Reason">Why it is inconclusive or failed; null when completed.</param>
/// <param name="Usage">Tokens used, when the responses reported any.</param>
/// <param name="Model">The model the synthesis asked for.</param>
/// <param name="AnsweredModel">The model that answered, when the response named one.</param>
/// <param name="Version">synthesis.json <c>version</c>.</param>
public sealed record SynthesisResult(
    LensStatus Status,
    IReadOnlyList<SynthesisObservation> Observations,
    int Dropped,
    int Attempts,
    string? Reason,
    LensUsage? Usage,
    string Model,
    string? AnsweredModel,
    int Version);
