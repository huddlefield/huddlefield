namespace Huddlefield.Core;

/// <summary>
/// A block of a lens's report section, from the fixed catalogue in ADR 0009. lens.json <c>views</c> lists them in
/// render order; a lens without <c>views</c> gets <see cref="CodeTable"/> and <see cref="FindingList"/>.
/// </summary>
public enum LensView
{
    /// <summary>Codes per participant, with shares.</summary>
    CodeTable,

    /// <summary>Every finding in transcript order.</summary>
    FindingList,

    /// <summary>What act follows what, and the stuck patterns the lens's detectors found.</summary>
    SequencePatterns,

    /// <summary>Each person's interaction-field position from their coded acts; needs direction codes.</summary>
    PositionPlot,

    /// <summary>Who replied to whom, per code, and the questions no reply took up; needs reply findings.</summary>
    ReplyMatrix,
}
