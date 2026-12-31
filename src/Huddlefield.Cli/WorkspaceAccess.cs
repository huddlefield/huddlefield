using System.Text.RegularExpressions;
using Huddlefield.Core;
using Huddlefield.Store;

namespace Huddlefield.Cli;

/// <summary>
/// What the <c>people</c> and <c>consent</c> commands share: opening the store at an existing team's workspace,
/// turning store errors into exit codes, and finding a person by pseudonym or name.
/// </summary>
internal static partial class WorkspaceAccess
{
    [GeneratedRegex(@"^[Pp][0-9]+$", RegexOptions.CultureInvariant)]
    private static partial Regex PseudonymReference();

    /// <summary>"P3 (Sarah Chen)".</summary>
    public static string Describe(Person person) => $"{person.Pseudonym} ({person.DisplayName})";

    // A person is named by pseudonym (P3, any case) or by display name (ignoring case) when that is unambiguous.
    public static (Person? Person, string? Problem) FindPerson(IReadOnlyList<Person> people, string reference, Workspace workspace, string databasePath)
    {
        var trimmed = reference.Trim();
        var matches = PseudonymReference().IsMatch(trimmed)
            ? people.Where(p => string.Equals(p.Pseudonym, trimmed, StringComparison.OrdinalIgnoreCase)).ToList()
            : people.Where(p => string.Equals(p.DisplayName, trimmed, StringComparison.OrdinalIgnoreCase)).ToList();
        return matches.Count switch
        {
            1 => (matches[0], null),
            0 => (null, $"No person '{trimmed}' in workspace '{workspace.Name}'. See who is there: huddlefield people list --team \"{workspace.Name}\"{StoreAccess.DbOption(databasePath)}"),
            _ => (null, $"Several people are called '{trimmed}' ({string.Join(", ", matches.Select(p => p.Pseudonym))}): use the pseudonym."),
        };
    }

    /// <summary>
    /// Opens the store at <paramref name="databasePath"/>, finds the workspace named <paramref name="team"/> and runs
    /// <paramref name="action"/> on it. A missing store or workspace is reported, never created.
    /// </summary>
    public static async Task<int> WithWorkspaceAsync(
        string team, string databasePath, TextWriter error, Func<StoreDatabase, Workspace, Task<int>> action,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(team);
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(action);
        if (await StoreAccess.FullPathAsync(databasePath, error).ConfigureAwait(false) is not { } fullPath)
        {
            return 1;
        }

        var noWorkspace = $"No workspace '{team.Trim()}' in {fullPath}: create it with: {StoreAccess.CreateWorkspaceHint(team, fullPath)}";
        try
        {
            // A missing store means no workspace yet; don't create an empty file just to say so.
            if (!File.Exists(fullPath))
            {
                await error.WriteLineAsync(noWorkspace).ConfigureAwait(false);
                return 1;
            }

            await using var database = await StoreDatabase.OpenAsync(fullPath, cancellationToken).ConfigureAwait(false);
            var workspace = await WorkspaceStore.FindAsync(database, team, cancellationToken).ConfigureAwait(false);
            if (workspace is null)
            {
                await error.WriteLineAsync(noWorkspace).ConfigureAwait(false);
                return 1;
            }

            return await action(database, workspace).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is AliasExistsException or MergeConflictException)
        {
            await error.WriteLineAsync(ex.Message).ConfigureAwait(false);
            return 1;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await error.WriteLineAsync("Cancelled; nothing was changed.").ConfigureAwait(false);
            return 130;
        }
        catch (Exception ex) when (StoreAccess.IsStoreError(ex))
        {
            await error.WriteLineAsync(StoreAccess.CantUse(fullPath, ex)).ConfigureAwait(false);
            return 1;
        }
    }
}
