namespace Huddlefield.Store.Tests;

/// <summary>
/// A database path in its own temp folder, deleted with any side files afterwards. Tests never touch
/// <c>~/.huddlefield</c> (src/Huddlefield.Store/CLAUDE.md).
/// </summary>
internal sealed class TempDatabase : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(
        System.IO.Path.GetTempPath(), "huddlefield-tests", Guid.NewGuid().ToString("N"), "huddlefield.db");

    public void Dispose()
    {
        var folder = System.IO.Path.GetDirectoryName(Path)!;
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
