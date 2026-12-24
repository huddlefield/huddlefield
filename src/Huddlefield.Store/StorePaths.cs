namespace Huddlefield.Store;

/// <summary>
/// Where the local store lives unless the caller passes another path (ADR 0006).
/// </summary>
public static class StorePaths
{
    /// <summary><c>~/.huddlefield/huddlefield.db</c>.</summary>
    public static string Default { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".huddlefield", "huddlefield.db");
}
