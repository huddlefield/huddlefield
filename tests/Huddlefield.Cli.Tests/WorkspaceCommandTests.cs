namespace Huddlefield.Cli.Tests;

public sealed class WorkspaceCommandTests : IDisposable
{
    private readonly TempFolder temp = new();

    private string DatabasePath => temp.DatabasePath;

    public void Dispose() => temp.Dispose();

    private sealed record Run(int ExitCode, string Output, string Error);

    private async Task<Run> InitAsync(string team, string? databasePath = null)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var exit = await WorkspaceCommand.InitAsync(
            team, databasePath ?? DatabasePath, output, error, TestContext.Current.CancellationToken);
        return new Run(exit, output.ToString(), error.ToString());
    }

    [Fact]
    public async Task Init_CreatesTheWorkspaceAndTheDatabase()
    {
        var run = await InitAsync("Alpha");

        Assert.Equal(0, run.ExitCode);
        Assert.Equal($"Created workspace 'Alpha' in {DatabasePath}.{Environment.NewLine}", run.Output);
        Assert.Empty(run.Error);
        Assert.True(File.Exists(DatabasePath));
    }

    [Theory]
    [InlineData("Alpha")]
    [InlineData("alpha")]
    public async Task Init_ExistingWorkspace_FailsWithExitCode1(string again)
    {
        await InitAsync("Alpha");

        var run = await InitAsync(again);

        Assert.Equal(1, run.ExitCode);
        Assert.Empty(run.Output);
        Assert.Contains("already exists", run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Init_BlankName_FailsWithoutCreatingADatabase()
    {
        var run = await InitAsync("  ");

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("name", run.Error, StringComparison.Ordinal);
        Assert.False(File.Exists(DatabasePath));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("bad\0name.db")]
    public async Task Init_InvalidDatabasePath_FailsWithExitCode1(string databasePath)
    {
        var run = await InitAsync("Alpha", databasePath);

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("Invalid --db path", run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Init_Cancelled_Returns130WithoutAWorkspace()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exit = await WorkspaceCommand.InitAsync("Alpha", DatabasePath, output, error, new CancellationToken(canceled: true));

        Assert.Equal(130, exit);
        Assert.Contains("Cancelled", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Init_FileThatIsNotADatabase_FailsWithExitCode1()
    {
        Directory.CreateDirectory(temp.Path);
        var notADatabase = Path.Combine(temp.Path, "notes.db");
        await File.WriteAllTextAsync(notADatabase, "this is not SQLite, just some text that fills the header", TestContext.Current.CancellationToken);

        var run = await InitAsync("Alpha", notADatabase);

        Assert.Equal(1, run.ExitCode);
        Assert.Contains(notADatabase, run.Error, StringComparison.Ordinal);
    }
}
