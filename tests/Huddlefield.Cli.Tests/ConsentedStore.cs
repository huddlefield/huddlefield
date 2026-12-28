namespace Huddlefield.Cli.Tests;

/// <summary>
/// A temp store with a workspace whose people have all agreed to <c>group</c> and <c>role_profile</c>, set up through
/// the real commands, so <c>analyze</c> tests can run past the consent check (rule 5).
/// </summary>
internal static class ConsentedStore
{
    /// <summary>
    /// The speakers of both samples. The offsite ones come first, in speaking order, so they get P1–P3 like the
    /// recorded action-modes answer (recorded before workspace pseudonyms); otherwise its findings would be dropped.
    /// </summary>
    public static readonly string[] SampleSpeakers = ["Alex Rivera", "Bea Novak", "Chen Wu", "Dana Lee", "Sam Ortiz", "Priya Nair"];

    public const string GivenOn = "2026-10-20";

    private const string DefaultScopes = "group,role_profile";

    /// <summary>Creates <paramref name="team"/> in <paramref name="databasePath"/> with consented people for <paramref name="labels"/>.</summary>
    public static async Task CreateAsync(
        string databasePath, string team, IEnumerable<string> labels, CancellationToken cancellationToken, string scopes = DefaultScopes, string template = "v4")
    {
        await RunAsync((o, e) => WorkspaceCommand.InitAsync(team, databasePath, o, e, cancellationToken));
        foreach (var label in labels)
        {
            await AddAsync(databasePath, team, label, cancellationToken, scopes: scopes, template: template);
        }
    }

    /// <summary>Adds one person with consent to an existing workspace.</summary>
    public static async Task AddAsync(
        string databasePath, string team, string label, CancellationToken cancellationToken, string? name = null, string scopes = DefaultScopes,
        string template = "v4")
    {
        await RunAsync((o, e) => PeopleCommand.NewAsync(team, label, name, databasePath, o, e, cancellationToken));
        await RunAsync((o, e) => ConsentCommand.VerbalAsync(
            team, name ?? label, scopes, "Fine by me.", GivenOn, template, ConsentCommandTests.TemplatesRoot, databasePath, o, e, cancellationToken));
    }

    private static async Task RunAsync(Func<TextWriter, TextWriter, Task<int>> command)
    {
        var run = await PeopleCommandTests.RunAsync(command);
        Assert.True(run.ExitCode == 0, run.Error);
    }
}
