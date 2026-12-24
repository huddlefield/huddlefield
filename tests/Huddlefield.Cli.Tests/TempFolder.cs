namespace Huddlefield.Cli.Tests;

/// <summary>
/// A fresh folder under the temp directory, deleted afterwards. Store tests never touch <c>~/.huddlefield</c>.
/// </summary>
internal sealed class TempFolder : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "huddlefield-tests", Guid.NewGuid().ToString("N"));

    /// <summary>A store path in this folder; the file exists only once a command creates it.</summary>
    public string DatabasePath => System.IO.Path.Combine(Path, "huddlefield.db");

    public void Dispose()
    {
        if (Directory.Exists(Path))
        {
            Directory.Delete(Path, recursive: true);
        }
    }
}
