namespace Huddlefield.Core;

/// <summary>
/// A detected pattern seen at least <paramref name="MinCount"/> times in a session. "At least" only: when consent or a
/// withdrawal left some patterns unstored, the stored count is a lower bound and can't show "at most".
/// </summary>
/// <param name="Detector">A <see cref="PatternDetectors"/> id that a loaded lens opts into.</param>
/// <param name="MinCount">Fewest patterns per session.</param>
public sealed record PatternCondition(string Detector, int MinCount);
