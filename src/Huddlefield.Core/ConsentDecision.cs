namespace Huddlefield.Core;

/// <summary>
/// What <see cref="ConsentPolicy.Check"/> decided for one run.
/// </summary>
/// <param name="Blocked">Participants without <c>group</c> consent; when any are listed, nothing is analysed.</param>
/// <param name="LensSkips">Lens id → participants missing that lens's scope; a lens with any is skipped.</param>
public sealed record ConsentDecision(
    IReadOnlyList<ConsentGap> Blocked,
    IReadOnlyDictionary<string, IReadOnlyList<ConsentGap>> LensSkips)
{
    /// <summary>The participants who stop a lens from running, or none.</summary>
    public IReadOnlyList<ConsentGap> SkipsFor(string lensId) => LensSkips.TryGetValue(lensId, out var gaps) ? gaps : [];
}
