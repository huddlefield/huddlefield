namespace Huddlefield.Core;

/// <summary>
/// What a session must provide for a lens to run; a lens that cannot run is skipped with a reason.
/// </summary>
/// <param name="NeedsTimestamps">Every utterance must have a start time.</param>
/// <param name="MinimumDurationSeconds">From the first start to the last end; 0 for no minimum.</param>
public sealed record LensRequirements(bool NeedsTimestamps, double MinimumDurationSeconds)
{
    public static LensRequirements None { get; } = new(false, 0);
}
