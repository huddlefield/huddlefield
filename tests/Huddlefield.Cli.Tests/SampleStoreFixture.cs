namespace Huddlefield.Cli.Tests;

/// <summary>
/// One consented store per test class: workspace "demo" with every sample speaker (see <see cref="ConsentedStore"/>).
/// Tests only read it, so they can share it.
/// </summary>
public sealed class SampleStoreFixture : IAsyncLifetime
{
    private readonly TempFolder temp = new();

    public string DatabasePath => temp.DatabasePath;

    public ValueTask InitializeAsync() =>
        new(ConsentedStore.CreateAsync(DatabasePath, "demo", ConsentedStore.SampleSpeakers, CancellationToken.None));

    public ValueTask DisposeAsync()
    {
        temp.Dispose();
        return ValueTask.CompletedTask;
    }
}
