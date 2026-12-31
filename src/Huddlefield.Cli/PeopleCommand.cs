using Huddlefield.Core;
using Huddlefield.Store;

namespace Huddlefield.Cli;

/// <summary>
/// <c>huddlefield people list / new / link / merge --team &lt;team&gt;</c>: the coach's side of identity resolution
/// (rule 6, ADR 0007). Everything here stays in the local store and the terminal; nothing reaches a model.
/// </summary>
public static class PeopleCommand
{
    /// <summary><c>people list --team &lt;team&gt;</c>.</summary>
    public static Task<int> ListAsync(
        string team, string databasePath, TextWriter output, TextWriter error, CancellationToken cancellationToken) =>
        WorkspaceAccess.WithWorkspaceAsync(team, databasePath, error, async (database, workspace) =>
        {
            ArgumentNullException.ThrowIfNull(output);
            var people = await PersonStore.ListAsync(database, workspace, cancellationToken).ConfigureAwait(false);
            if (people.Count == 0)
            {
                await output.WriteLineAsync(
                    $"Workspace '{workspace.Name}' has no people yet. Add them with: huddlefield people new \"<label>\" --team \"{workspace.Name}\"{StoreAccess.DbOption(databasePath)}")
                    .ConfigureAwait(false);
                return 0;
            }

            await output.WriteLineAsync($"Workspace '{workspace.Name}', {people.Count} {(people.Count == 1 ? "person" : "people")}:").ConfigureAwait(false);
            foreach (var person in people)
            {
                await output.WriteLineAsync($"{person.Pseudonym}  {person.DisplayName}  labels: {Quoted(person.Aliases)}").ConfigureAwait(false);
            }

            return 0;
        }, cancellationToken);

    /// <summary><c>people new &lt;label&gt; --team &lt;team&gt; [--name &lt;name&gt;]</c>.</summary>
    public static async Task<int> NewAsync(
        string team, string label, string? name, string databasePath, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        if (string.IsNullOrWhiteSpace(label))
        {
            await error.WriteLineAsync("The label is empty: give the speaker label as the transcript shows it.").ConfigureAwait(false);
            return 1;
        }

        return await WorkspaceAccess.WithWorkspaceAsync(team, databasePath, error, async (database, workspace) =>
        {
            var displayName = string.IsNullOrWhiteSpace(name) ? label : name;
            var person = await PersonStore.CreateAsync(database, workspace, displayName, label, cancellationToken).ConfigureAwait(false);
            await output.WriteLineAsync($"Created {person.Pseudonym} ({person.DisplayName}) with the label \"{label.Trim()}\".").ConfigureAwait(false);
            return 0;
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary><c>people link &lt;label&gt; --to &lt;person&gt; --team &lt;team&gt;</c>.</summary>
    public static async Task<int> LinkAsync(
        string team, string label, string person, string databasePath, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        if (string.IsNullOrWhiteSpace(label))
        {
            await error.WriteLineAsync("The label is empty: give the speaker label as the transcript shows it.").ConfigureAwait(false);
            return 1;
        }

        return await WorkspaceAccess.WithWorkspaceAsync(team, databasePath, error, async (database, workspace) =>
        {
            var people = await PersonStore.ListAsync(database, workspace, cancellationToken).ConfigureAwait(false);
            var (target, problem) = WorkspaceAccess.FindPerson(people, person, workspace, databasePath);
            if (target is null)
            {
                await error.WriteLineAsync(problem).ConfigureAwait(false);
                return 1;
            }

            try
            {
                await PersonStore.AddAliasAsync(database, workspace, target, label, cancellationToken).ConfigureAwait(false);
            }
            catch (AliasExistsException ex) when (ex.Owner.Id == target.Id)
            {
                await output.WriteLineAsync($"\"{ex.Label}\" is already linked to {WorkspaceAccess.Describe(target)}.").ConfigureAwait(false);
                return 0;
            }

            await output.WriteLineAsync($"Linked \"{label.Trim()}\" to {WorkspaceAccess.Describe(target)}.").ConfigureAwait(false);
            return 0;
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary><c>people merge &lt;person&gt; &lt;person&gt; --team &lt;team&gt;</c>: keeps the older pseudonym.</summary>
    public static Task<int> MergeAsync(
        string team, string first, string second, string databasePath, TextWriter output, TextWriter error, CancellationToken cancellationToken) =>
        WorkspaceAccess.WithWorkspaceAsync(team, databasePath, error, async (database, workspace) =>
        {
            ArgumentNullException.ThrowIfNull(output);
            var people = await PersonStore.ListAsync(database, workspace, cancellationToken).ConfigureAwait(false);
            var (a, problemA) = WorkspaceAccess.FindPerson(people, first, workspace, databasePath);
            var (b, problemB) = WorkspaceAccess.FindPerson(people, second, workspace, databasePath);
            if (a is null || b is null)
            {
                await error.WriteLineAsync(problemA ?? problemB).ConfigureAwait(false);
                return 1;
            }

            if (a.Id == b.Id)
            {
                await error.WriteLineAsync($"{WorkspaceAccess.Describe(a)} can't be merged with itself.").ConfigureAwait(false);
                return 1;
            }

            var kept = await PersonStore.MergeAsync(database, workspace, a, b, cancellationToken).ConfigureAwait(false);
            var retired = kept.Id == a.Id ? b : a;
            await output.WriteLineAsync(
                $"Merged {WorkspaceAccess.Describe(retired)} into {WorkspaceAccess.Describe(kept)}; {retired.Pseudonym} is retired. Labels: {Quoted(kept.Aliases)}.")
                .ConfigureAwait(false);
            return 0;
        }, cancellationToken);

    private static string Quoted(IEnumerable<string> labels) => string.Join(", ", labels.Select(l => $"\"{l}\""));
}
