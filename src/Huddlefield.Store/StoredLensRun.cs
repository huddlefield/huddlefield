using Huddlefield.Core;

namespace Huddlefield.Store;

/// <summary>
/// One lens's stored result for a session, with what is needed to compare it across prompt changes. Why a run was
/// skipped or inconclusive is not stored: the reason can name people or carry model text.
/// </summary>
/// <param name="LensId">The lens.</param>
/// <param name="LensVersion">lens.json <c>version</c> when it ran.</param>
/// <param name="Model">The model the lens asked for.</param>
/// <param name="Status">Completed, inconclusive or skipped; a failed run is never stored.</param>
/// <param name="Attempts">Model calls made.</param>
/// <param name="DroppedFindings">Findings dropped for invalid evidence.</param>
/// <param name="DroppedForWording">Findings dropped for personality or diagnosis wording.</param>
/// <param name="Usage">Tokens used, if any call was made.</param>
/// <param name="Findings">The kept findings.</param>
/// <param name="AnsweredModel">The model that answered, when it was recorded (migration 0004).</param>
/// <param name="Patterns">The stuck patterns its detectors found (migration 0006).</param>
/// <param name="PatternsComplete">For a completed run whose lens declared detectors: true when every pattern they found
/// is stored, false when consent left some out or a withdrawal deleted some. Null for a lens without detectors, a run
/// that didn't complete, or a run stored before migration 0006, so "none found" differs from "never looked".</param>
internal sealed record StoredLensRun(
    string LensId,
    int LensVersion,
    string Model,
    LensStatus Status,
    int Attempts,
    int DroppedFindings,
    int DroppedForWording,
    LensUsage? Usage,
    IReadOnlyList<StoredFinding> Findings,
    string? AnsweredModel,
    IReadOnlyList<StoredPattern> Patterns,
    bool? PatternsComplete);
