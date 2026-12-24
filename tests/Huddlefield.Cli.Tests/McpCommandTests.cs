namespace Huddlefield.Cli.Tests;

/// <summary>
/// <c>huddlefield mcp</c> start-up (M6 Step 2): problems go to stderr with a hint, nothing reaches stdout (the
/// protocol), and nothing is created. The protocol itself is covered by Huddlefield.Mcp.Tests and the CI smoke test.
/// </summary>
public sealed class McpCommandTests : IDisposable
{
    private readonly TempFolder temp = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => temp.Dispose();

    private static readonly string LensesRoot = Path.Combine(AppContext.BaseDirectory, "lenses");

    private static readonly string PlaybookFolder = Path.Combine(AppContext.BaseDirectory, "playbook");

    private static async Task<(int Exit, byte[] Output, string Error)> RunAsync(
        string team, string databasePath, byte[]? input = null, string? lensesRoot = null, string? playbookFolder = null)
    {
        using var stdin = new MemoryStream(input ?? []);
        using var stdout = new MemoryStream();
        using var stderr = new StringWriter();
        var exit = await McpCommand.RunAsync(
            team, databasePath, lensesRoot ?? LensesRoot, playbookFolder ?? PlaybookFolder, stdin, stdout, stderr, Token);
        return (exit, stdout.ToArray(), stderr.ToString());
    }

    [Fact]
    public async Task MissingStore_ExitsWithTheInitHintAndCreatesNothing()
    {
        var (exit, output, error) = await RunAsync("Alpha", temp.DatabasePath);

        Assert.Equal(1, exit);
        Assert.Empty(output);
        Assert.Contains($"huddlefield workspace init \"Alpha\" --db \"{temp.DatabasePath}\"", error, StringComparison.Ordinal);
        Assert.False(Directory.Exists(temp.Path));
    }

    [Fact]
    public async Task MissingWorkspace_ExitsWithTheInitHint()
    {
        await ConsentedStore.CreateAsync(temp.DatabasePath, "Alpha", ["Alex Rivera"], Token);

        var (exit, output, error) = await RunAsync("Beta", temp.DatabasePath);

        Assert.Equal(1, exit);
        Assert.Empty(output);
        Assert.Contains("No workspace 'Beta'", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InvalidDbPath_ExitsWithoutOutput()
    {
        var (exit, output, error) = await RunAsync("Alpha", "  ");

        Assert.Equal(1, exit);
        Assert.Empty(output);
        Assert.Contains("Invalid --db path", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ClosedInput_EndsTheServerCleanlyWithNothingWritten()
    {
        await ConsentedStore.CreateAsync(temp.DatabasePath, "Alpha", ["Alex Rivera"], Token);

        var (exit, output, error) = await RunAsync("Alpha", temp.DatabasePath);

        Assert.Equal(0, exit);
        Assert.Empty(output);
        Assert.Empty(error);
    }

    private string CopyOfLenses()
    {
        var lenses = Path.Combine(temp.Path, "lenses");
        foreach (var file in Directory.EnumerateFiles(LensesRoot, "*", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(lenses, Path.GetRelativePath(LensesRoot, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }

        return lenses;
    }

    [Fact]
    public async Task BrokenLensFolder_StillServesAndNotesWhichFindingsAreHidden()
    {
        await ConsentedStore.CreateAsync(temp.DatabasePath, "Alpha", ["Alex Rivera"], Token);
        var lenses = CopyOfLenses();

        await File.WriteAllTextAsync(Path.Combine(lenses, "action-modes", "lens.json"), "{ not json", Token);

        var (exit, output, error) = await RunAsync("Alpha", temp.DatabasePath, lensesRoot: lenses);

        Assert.Equal(0, exit);
        Assert.Empty(output);
        Assert.Contains("hides the findings of lens folder action-modes", error, StringComparison.Ordinal);
        Assert.DoesNotContain("reply-relations", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MissingLensesFolder_StillServesAndNotesIt()
    {
        await ConsentedStore.CreateAsync(temp.DatabasePath, "Alpha", ["Alex Rivera"], Token);

        var (exit, output, error) = await RunAsync("Alpha", temp.DatabasePath, lensesRoot: Path.Combine(temp.Path, "no-lenses"));

        Assert.Equal(0, exit);
        Assert.Empty(output);
        Assert.Contains("get_findings shows no findings", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LensPromptWithoutCodesSection_StillServesAndNotesTheMissingResource()
    {
        await ConsentedStore.CreateAsync(temp.DatabasePath, "Alpha", ["Alex Rivera"], Token);
        var lenses = CopyOfLenses();
        await File.WriteAllTextAsync(Path.Combine(lenses, "action-modes", "prompt.md"), "# Role\nYou code utterances.\n", Token);

        var (exit, output, error) = await RunAsync("Alpha", temp.DatabasePath, lensesRoot: lenses);

        Assert.Equal(0, exit);
        Assert.Empty(output);
        Assert.Contains("there is no lens://action-modes resource", error, StringComparison.Ordinal);
        Assert.DoesNotContain("reply-relations", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MissingPlaybookFolder_StillServesAndNotesIt()
    {
        await ConsentedStore.CreateAsync(temp.DatabasePath, "Alpha", ["Alex Rivera"], Token);

        var (exit, output, error) = await RunAsync(
            "Alpha", temp.DatabasePath, playbookFolder: Path.Combine(temp.Path, "no-playbook"));

        Assert.Equal(0, exit);
        Assert.Empty(output);
        Assert.Contains("there are no playbook:// resources", error, StringComparison.Ordinal);
    }
}
