namespace Huddlefield.Core;

/// <summary>
/// One named stuck-pattern detector (ADR 0009): code that finds a sequence of acts in validated findings. A lens opts
/// in with lens.json <c>patterns</c>; its codes must include <see cref="Codes"/>.
/// </summary>
/// <param name="Id">The id lens.json uses, e.g. action-modes.untested_agreement.</param>
/// <param name="Name">The pattern's name for the report: neutral, never the framework author's term (ADR 0017).</param>
/// <param name="Codes">The codes the detector reads.</param>
/// <param name="Describe">What made the pattern, in behaviour terms (rule 4), for the report.</param>
/// <param name="Find">Finds every occurrence in acts that are in transcript order.</param>
public sealed record PatternDetector(
    string Id,
    string Name,
    IReadOnlyList<string> Codes,
    Func<DetectedPattern, string> Describe,
    Func<IReadOnlyList<LensFinding>, IReadOnlyList<DetectedPattern>> Find);
