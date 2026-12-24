namespace Huddlefield.Core;

/// <summary>
/// Which stored lens runs can be compared across sessions (M3 Step 7, E1; M4 Step 2, C1): only those at the lens's
/// latest version and by the model that answered that latest run, since a prompt or model change makes them
/// incomparable. Used by <see cref="TrendRules"/> and <see cref="PlaybookMatcher"/>.
/// </summary>
internal static class ComparableRuns
{
    /// <summary>The lens's run in the newest session that has one; null when no session has it.</summary>
    public static T? Latest<T>(IEnumerable<IReadOnlyList<T>> sessions, string lensId)
        where T : class, ILensRun =>
        sessions.LastOrDefault(s => s.Any(l => l.LensId == lensId))?.First(l => l.LensId == lensId);

    /// <summary>The session's run of the same lens, version and model as <paramref name="latest"/>; null otherwise.</summary>
    public static T? In<T>(IReadOnlyList<T> session, T? latest)
        where T : class, ILensRun =>
        latest is null
            ? null
            : session.FirstOrDefault(l => l.LensId == latest.LensId && l.LensVersion == latest.LensVersion && l.Model == latest.Model);
}
