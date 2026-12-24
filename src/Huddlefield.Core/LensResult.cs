namespace Huddlefield.Core;

/// <summary>
/// Result of one lens on one session.
/// </summary>
/// <param name="LensId">The lens that ran.</param>
/// <param name="Status">How the run ended.</param>
/// <param name="Findings">Validated findings; empty unless <see cref="LensStatus.Completed"/>.</param>
/// <param name="DroppedFindings">Findings dropped for unknown evidence or participants (rule 3).</param>
/// <param name="Attempts">Model calls made: 0 when skipped, 1, or 2 after a retry; for a chunked session, summed over
/// its chunks.</param>
/// <param name="Reason">Why the lens is inconclusive, skipped or failed; null when completed.</param>
/// <param name="Usage">Tokens used over the attempts whose responses reported usage; null when skipped or when no
/// response reported any.</param>
/// <param name="DroppedForWording">Findings dropped because their rationale used personality or diagnosis wording
/// (rule 4); counted apart from <paramref name="DroppedFindings"/>.</param>
/// <param name="Model">The model id the lens asked for; null when no call was made.</param>
/// <param name="AnsweredModel">The model id the last response named. It differs from <paramref name="Model"/> when a
/// refusal fallback answered; null when no call was made or the response named none.</param>
/// <param name="Patterns">Stuck patterns the lens's detectors found in the kept findings (ADR 0009); empty when the
/// lens opts into none or did not complete.</param>
/// <param name="CanRetry">For a <see cref="LensStatus.Failed"/> lens: true when running it again later can help (the API
/// was overloaded, rate limited, unreachable or timed out), false when something must be fixed first (a rejected key,
/// an unknown model, a request the API refuses).</param>
public sealed record LensResult(
    string LensId,
    LensStatus Status,
    IReadOnlyList<LensFinding> Findings,
    int DroppedFindings,
    int Attempts,
    string? Reason,
    LensUsage? Usage = null,
    int DroppedForWording = 0,
    string? Model = null,
    string? AnsweredModel = null,
    IReadOnlyList<DetectedPattern>? Patterns = null,
    bool CanRetry = false)
{
    public IReadOnlyList<DetectedPattern> Patterns { get; init; } = Patterns ?? [];
}
