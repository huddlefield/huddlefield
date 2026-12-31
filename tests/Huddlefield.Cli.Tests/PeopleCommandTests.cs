namespace Huddlefield.Cli.Tests;

public sealed class PeopleCommandTests : IDisposable
{
    private readonly TempFolder temp = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => temp.Dispose();

    internal sealed record Run(int ExitCode, string Output, string Error);

    internal static async Task<Run> RunAsync(Func<TextWriter, TextWriter, Task<int>> command)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var exit = await command(output, error);
        return new Run(exit, output.ToString(), error.ToString());
    }

    private Task<Run> InitAsync(string team = "Alpha") =>
        RunAsync((o, e) => WorkspaceCommand.InitAsync(team, temp.DatabasePath, o, e, Token));

    private Task<Run> NewAsync(string label, string? name = null, string team = "Alpha") =>
        RunAsync((o, e) => PeopleCommand.NewAsync(team, label, name, temp.DatabasePath, o, e, Token));

    private Task<Run> LinkAsync(string label, string person) =>
        RunAsync((o, e) => PeopleCommand.LinkAsync("Alpha", label, person, temp.DatabasePath, o, e, Token));

    private Task<Run> MergeAsync(string first, string second) =>
        RunAsync((o, e) => PeopleCommand.MergeAsync("Alpha", first, second, temp.DatabasePath, o, e, Token));

    private Task<Run> ListAsync(string team = "Alpha") =>
        RunAsync((o, e) => PeopleCommand.ListAsync(team, temp.DatabasePath, o, e, Token));

    [Fact]
    public async Task New_CreatesPeopleWithTheNextPseudonym()
    {
        await InitAsync();

        var first = await NewAsync("Sarah Chen");
        var second = await NewAsync("Speaker 2", name: "Tom Ruiz");

        Assert.Equal(0, first.ExitCode);
        Assert.Equal($"Created P1 (Sarah Chen) with the label \"Sarah Chen\".{Environment.NewLine}", first.Output);
        Assert.Equal($"Created P2 (Tom Ruiz) with the label \"Speaker 2\".{Environment.NewLine}", second.Output);
    }

    [Fact]
    public async Task List_ShowsPseudonymsNamesAndLabels()
    {
        await InitAsync();
        await NewAsync("Sarah Chen");
        await NewAsync("Speaker 2", name: "Tom Ruiz");
        await LinkAsync("S. Chen", "P1");

        var run = await ListAsync("alpha");

        Assert.Equal(0, run.ExitCode);
        Assert.Equal(
            string.Join(Environment.NewLine,
                "Workspace 'Alpha', 2 people:",
                "P1  Sarah Chen  labels: \"Sarah Chen\", \"S. Chen\"",
                "P2  Tom Ruiz  labels: \"Speaker 2\"",
                ""),
            run.Output);
    }

    [Fact]
    public async Task List_EmptyWorkspace_SaysHowToAddPeople()
    {
        await InitAsync();

        var run = await ListAsync();

        Assert.Equal(0, run.ExitCode);
        Assert.Contains("no people yet", run.Output, StringComparison.Ordinal);
        Assert.Contains($"huddlefield people new \"<label>\" --team \"Alpha\" --db \"{temp.DatabasePath}\"", run.Output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("P1")]
    [InlineData("p1")]
    [InlineData("sarah chen")]
    public async Task Link_FindsThePersonByPseudonymOrName(string person)
    {
        await InitAsync();
        await NewAsync("Sarah Chen");

        var run = await LinkAsync("S. Chen", person);

        Assert.Equal(0, run.ExitCode);
        Assert.Equal($"Linked \"S. Chen\" to P1 (Sarah Chen).{Environment.NewLine}", run.Output);
    }

    [Fact]
    public async Task Link_LabelAlreadyLinkedToThatPerson_IsFine()
    {
        await InitAsync();
        await NewAsync("Sarah Chen");

        var run = await LinkAsync("Sarah Chen", "P1");

        Assert.Equal(0, run.ExitCode);
        Assert.Contains("already linked to P1", run.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Link_LabelOfSomeoneElse_Fails()
    {
        await InitAsync();
        await NewAsync("Sarah Chen");
        await NewAsync("Tom Ruiz");

        var run = await LinkAsync("Sarah Chen", "P2");

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("already belongs to P1 (Sarah Chen)", run.Error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("P9", "No person 'P9' in workspace 'Alpha'")]
    [InlineData("Nobody", "No person 'Nobody' in workspace 'Alpha'")]
    [InlineData("Sam Chen", "Several people are called 'Sam Chen' (P1, P2): use the pseudonym.")]
    public async Task Link_UnknownOrAmbiguousPerson_Fails(string person, string message)
    {
        await InitAsync();
        await NewAsync("Sam Chen");
        await NewAsync("Speaker 2", name: "Sam Chen");

        var run = await LinkAsync("S. Chen", person);

        Assert.Equal(1, run.ExitCode);
        Assert.Contains(message, run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task New_LabelTaken_Fails()
    {
        await InitAsync();
        await NewAsync("Sarah Chen");

        var run = await NewAsync("Sarah Chen", name: "Another Sarah");

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("already belongs to P1 (Sarah Chen)", run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Merge_KeepsTheOlderPseudonym()
    {
        await InitAsync();
        await NewAsync("Sarah Chen");
        await NewAsync("S. Chen");

        var run = await MergeAsync("P2", "P1");

        Assert.Equal(0, run.ExitCode);
        Assert.Equal($"Merged P2 (S. Chen) into P1 (Sarah Chen); P2 is retired. Labels: \"Sarah Chen\", \"S. Chen\".{Environment.NewLine}", run.Output);
        Assert.Contains("1 person:", (await ListAsync()).Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Merge_OfSomeoneWhoWithdrew_IsRefusedWithTheReason()
    {
        await InitAsync();
        await NewAsync("Sarah Chen");
        await NewAsync("S. Chen");
        await RunAsync((o, e) => ConsentCommand.WithdrawAsync("Alpha", "P2", null, "2026-10-20", temp.DatabasePath, o, e, Token));

        var run = await MergeAsync("P2", "P1");

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("P2 (S. Chen) has withdrawn consent", run.Error, StringComparison.Ordinal);
        Assert.Contains("2 people", (await ListAsync()).Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Merge_OfTwoSpeakersInOneStoredSession_IsRefusedWithTheReason()
    {
        // Alex and Bea both spoke in the stored offsite meeting, so they can't be one person.
        await ConsentedStore.CreateAsync(temp.DatabasePath, "Alpha", ["Alex Rivera", "Bea Novak", "Chen Wu"], Token);
        var offsite = Path.Combine(AppContext.BaseDirectory, "samples", "offsite-compliance.vtt");
        var request = new AnalyzeRequest(new FileInfo(offsite), "Alpha", [], Path.Combine(AppContext.BaseDirectory, "lenses"), temp.DatabasePath);
        Assert.Equal(0, (await RunAsync((o, e) => AnalyzeCommand.RunAsync(request, o, e, () => throw new InvalidOperationException(), Token))).ExitCode);

        var run = await MergeAsync("P1", "P2");

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("both appear in 1 stored session", run.Error, StringComparison.Ordinal);
        Assert.Contains("3 people", (await ListAsync()).Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Merge_SamePerson_Fails()
    {
        await InitAsync();
        await NewAsync("Sarah Chen");

        var run = await MergeAsync("P1", "Sarah Chen");

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("can't be merged with itself", run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnknownWorkspace_FailsAndSaysHowToCreateIt()
    {
        await InitAsync();

        var run = await NewAsync("Sarah Chen", team: "Beta");

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("No workspace 'Beta'", run.Error, StringComparison.Ordinal);
        Assert.Contains($"huddlefield workspace init \"Beta\" --db \"{temp.DatabasePath}\"", run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MissingStore_FailsWithoutCreatingIt()
    {
        var run = await ListAsync();

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("No workspace 'Alpha'", run.Error, StringComparison.Ordinal);
        Assert.False(File.Exists(temp.DatabasePath));
    }

    [Fact]
    public async Task BlankLabel_Fails()
    {
        await InitAsync();

        var run = await NewAsync("  ");

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("label is empty", run.Error, StringComparison.Ordinal);
    }
}
