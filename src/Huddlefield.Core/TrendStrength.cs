namespace Huddlefield.Core;

/// <summary>
/// How far a trend line is established (A1: the person's latest consecutive sessions).
/// </summary>
public enum TrendStrength
{
    /// <summary>Held in each of the latest 3 or more sessions.</summary>
    Pattern,

    /// <summary>Held in the latest 1 or 2 sessions only.</summary>
    Emerging,
}
