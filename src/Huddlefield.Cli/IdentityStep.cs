using System.Globalization;
using System.Text;
using Huddlefield.Core;
using Huddlefield.Privacy;
using Huddlefield.Store;

namespace Huddlefield.Cli;

/// <summary>
/// The identity step of <c>analyze</c> (rule 6, ADR 0007): link each speaker label to a person in the team's
/// workspace and read their current consent, before the pipeline runs; or stop and tell the coach exactly which
/// commands settle it. Without a workspace nothing runs, because consent can't be checked (rule 5).
/// </summary>
internal static class IdentityStep
{
    /// <summary>The session with workspace pseudonyms, the linked people's names and consent; or null after writing
    /// to <paramref name="error"/> why the run must stop.</summary>
    public static async Task<IdentityOutcome?> ResolveAsync(
        Session session, string team, string fileName, string databasePath, TextWriter error, CancellationToken cancellationToken)
    {
        if (await StoreAccess.FullPathAsync(databasePath, error).ConfigureAwait(false) is not { } fullPath)
        {
            return null;
        }

        var name = team.Trim();
        var setUp = string.Join(Environment.NewLine,
            $"No workspace '{name}' in {fullPath}. Huddlefield checks each person's consent before any analysis, so set the team up first:",
            $"  {StoreAccess.CreateWorkspaceHint(team, fullPath)}",
            $"  huddlefield people new \"<speaker label>\" --team \"{name}\"{StoreAccess.DbOption(fullPath)}   (once per speaker)",
            $"  huddlefield consent new --person <P1> --team \"{name}\"{StoreAccess.DbOption(fullPath)}   (then consent record, verbal or attest)");
        try
        {
            // No store yet: say how to start, but don't create one.
            if (!File.Exists(fullPath))
            {
                await error.WriteLineAsync(setUp).ConfigureAwait(false);
                return null;
            }

            await using var database = await StoreDatabase.OpenAsync(fullPath, cancellationToken).ConfigureAwait(false);
            var workspace = await WorkspaceStore.FindAsync(database, team, cancellationToken).ConfigureAwait(false);
            if (workspace is null)
            {
                await error.WriteLineAsync(setUp).ConfigureAwait(false);
                return null;
            }

            var people = await PersonStore.ListAsync(database, workspace, cancellationToken).ConfigureAwait(false);
            var resolution = IdentityResolver.Resolve(session, people);
            if (resolution.IsComplete)
            {
                // The label is one name the person goes by; their stored name and other aliases must not reach a
                // model either ("Speaker 2" linked to Dana Lee, and "Dana" said in the meeting).
                var otherNames = resolution.Labels.ToDictionary(
                    l => l.Participant.Id,
                    l => (IReadOnlyList<string>)[.. l.Match!.Aliases.Prepend(l.Match.DisplayName).Distinct(StringComparer.Ordinal)],
                    StringComparer.Ordinal);
                var ids = resolution.Labels.ToDictionary(l => l.Participant.Id, l => l.Match!.Id, StringComparer.Ordinal);
                var names = resolution.Labels.ToDictionary(l => l.Participant.Id, l => l.Match!.DisplayName, StringComparer.Ordinal);

                // Consent is read once, now: a withdrawal recorded during the run applies from the next run (rule 5).
                var current = await ConsentStore.CurrentAsync(database, workspace, cancellationToken).ConfigureAwait(false);
                var consents = resolution.Labels
                    .Where(l => current.ContainsKey(l.Match!.Id))
                    .ToDictionary(l => l.Participant.Id, l => current[l.Match!.Id], StringComparer.Ordinal);
                // Everyone else in the workspace may still be mentioned by name ("ask Dana"): scrub them too (M4 Step 0).
                var speaking = ids.Values.ToHashSet();
                IReadOnlyList<AbsentPerson> absent =
                [
                    .. people.Where(p => !speaking.Contains(p.Id)).Select(p => new AbsentPerson(p.Pseudonym, p.DisplayName, p.Aliases)),
                ];
                return new IdentityOutcome(IdentityResolver.Apply(session, resolution), workspace.Name, otherNames, ids, names, consents, absent);
            }

            await error.WriteAsync(Explain(resolution, fileName, workspace.Name, fullPath)).ConfigureAwait(false);
            return null;
        }
        catch (Exception ex) when (StoreAccess.IsStoreError(ex))
        {
            await error.WriteLineAsync(StoreAccess.CantUse(fullPath, ex)).ConfigureAwait(false);
            return null;
        }
    }

    private static string Explain(IdentityResolution resolution, string fileName, string workspace, string databasePath)
    {
        var text = new StringBuilder();
        var team = $"--team \"{workspace}\"{StoreAccess.DbOption(databasePath)}";
        var unlinked = resolution.Unlinked;
        if (unlinked.Count > 0)
        {
            text.AppendLine(unlinked.Count == 1
                ? $"1 speaker label in {fileName} is not linked to a person in workspace '{workspace}':"
                : $"{unlinked.Count} speaker labels in {fileName} are not linked to a person in workspace '{workspace}':");
            foreach (var label in unlinked)
            {
                var name = label.Participant.DisplayLabel.Trim();
                var create = $"huddlefield people new \"{name}\" {team} --name \"<real name>\"";
                if (label.Suggestions.Count == 0)
                {
                    text.AppendLine(CultureInfo.InvariantCulture, $"- \"{name}\": no match");
                    text.AppendLine(CultureInfo.InvariantCulture, $"    {create}");
                    continue;
                }

                var to = label.Suggestions.Count == 1
                    ? label.Suggestions[0].Pseudonym
                    : $"<{string.Join(" or ", label.Suggestions.Select(p => p.Pseudonym))}>";
                text.AppendLine(CultureInfo.InvariantCulture, $"- \"{name}\": maybe {string.Join(" or ", label.Suggestions.Select(p => $"{p.Pseudonym} ({p.DisplayName})"))}");
                text.AppendLine(CultureInfo.InvariantCulture, $"    huddlefield people link \"{name}\" --to {to} {team}");
                text.AppendLine(CultureInfo.InvariantCulture, $"    or, if this is someone new: {create}");
            }
        }

        foreach (var shared in resolution.SharedPeople)
        {
            var labels = shared.Select(l => $"\"{l.Participant.DisplayLabel.Trim()}\"").ToList();
            var person = shared.First().Match!;
            var all = labels.Count == 2 ? "both" : "all";
            text.AppendLine(
                CultureInfo.InvariantCulture,
                $"- {string.Join(", ", labels[..^1])} and {labels[^1]} are {all} linked to {person.Pseudonym} ({person.DisplayName}): "
                + $"one person can speak under only one label per session, so give them one speaker label in {fileName}.");
        }

        text.AppendLine("Then run analyze again.");
        return text.ToString();
    }
}
