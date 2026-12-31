using System.Globalization;
using System.Text;
using Huddlefield.Core;
using Huddlefield.Reports;
using Huddlefield.Store;

namespace Huddlefield.Cli;

/// <summary>
/// <c>huddlefield trend person &lt;P3|name&gt; --team &lt;t&gt;</c>: one person's stored sessions and the patterns in them
/// (M3 Step 7), from stored numbers and never a model. Only for people whose current consent covers role_profile.
/// </summary>
public static class TrendCommand
{
    /// <param name="team">The team's workspace.</param>
    /// <param name="person">Pseudonym (P3) or name.</param>
    /// <param name="databasePath">The local store.</param>
    /// <param name="output">Receives the history and patterns.</param>
    /// <param name="error">Receives errors.</param>
    /// <param name="cancellationToken">Cancels the database work.</param>
    public static Task<int> PersonAsync(
        string team, string person, string databasePath, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        return WorkspaceAccess.WithWorkspaceAsync(team, databasePath, error, async (database, workspace) =>
        {
            var people = await PersonStore.ListAsync(database, workspace, cancellationToken).ConfigureAwait(false);
            var (target, problem) = WorkspaceAccess.FindPerson(people, person, workspace, databasePath);
            if (target is null)
            {
                await error.WriteLineAsync(problem).ConfigureAwait(false);
                return 1;
            }

            // B1: a personal trend is their "own profile and trends", which only role_profile covers.
            var consent = (await ConsentStore.CurrentAsync(database, workspace, cancellationToken).ConfigureAwait(false)).GetValueOrDefault(target.Id);
            if (consent is null || !consent.Scopes.Contains(ConsentScope.RoleProfile))
            {
                await error.WriteLineAsync(
                    $"{WorkspaceAccess.Describe(target)} has no role_profile consent, so Huddlefield shows no personal trend for them.")
                    .ConfigureAwait(false);
                return 1;
            }

            var history = await TrendStore.PersonHistoryAsync(database, workspace, target, cancellationToken).ConfigureAwait(false);
            if (history.Count == 0)
            {
                await output.WriteLineAsync($"No stored sessions for {WorkspaceAccess.Describe(target)} in workspace '{workspace.Name}' yet.")
                    .ConfigureAwait(false);
                return 0;
            }

            await output.WriteAsync(Render(target, workspace, history)).ConfigureAwait(false);
            return 0;
        }, cancellationToken);
    }

    private static string Render(Person person, Workspace workspace, IReadOnlyList<PersonSessionHistory> history)
    {
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture,
            $"{person.DisplayName} ({person.Pseudonym}), workspace '{workspace.Name}', {history.Count} stored {(history.Count == 1 ? "session" : "sessions")}");
        text.AppendLine();
        text.AppendLine("| Held on | Session | Talk share (even) | Turns | Interrupts | Interrupted | Questions | Lens codes |");
        text.AppendLine("|---|---|---:|---:|---:|---:|---:|---|");
        foreach (var session in history)
        {
            var share = session.SpeakingShare is { } value ? $"{Percent(value)} ({Percent(1.0 / session.People)})" : "–";
            var codes = session.Lenses.Count == 0
                ? "–"
                : string.Join("; ", session.Lenses.Select(l =>
                    $"{l.LensId} v{l.LensVersion.ToString(CultureInfo.InvariantCulture)}: "
                    + (l.Codes.Count == 0 ? "none" : string.Join(", ", l.Codes.OrderBy(c => c.Key, StringComparer.Ordinal).Select(c => $"{c.Key} {c.Value.ToString(CultureInfo.InvariantCulture)}")))));
            text.AppendLine(CultureInfo.InvariantCulture,
                $"| {session.HeldOn.ToString(DateOption.Format, CultureInfo.InvariantCulture)} | {session.Source.Replace("|", "\\|", StringComparison.Ordinal)} | {share} | {session.Turns} | {session.InterruptionsGiven} | {session.InterruptionsReceived} | {session.Questions} | {codes} |");
        }

        var lines = TrendRules.Evaluate(history);
        text.AppendLine();
        if (lines.Count == 0)
        {
            text.AppendLine("Nothing stands out yet.");
        }

        Section(text, lines, TrendStrength.Pattern, $"Patterns (held in each of the latest {TrendRules.PatternSessions} or more sessions):");
        Section(text, lines, TrendStrength.Emerging, "Emerging (latest 1–2 sessions):");
        text.AppendLine().AppendLine(MarkdownReport.IntendedUse);
        return text.ToString();
    }

    private static void Section(StringBuilder text, IReadOnlyList<TrendLine> lines, TrendStrength strength, string heading)
    {
        var selected = lines.Where(l => l.Strength == strength).ToList();
        if (selected.Count == 0)
        {
            return;
        }

        text.AppendLine(heading);
        foreach (var line in selected)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"- {line.Description}");
        }
    }

    private static string Percent(double share) => (share * 100).ToString("0", CultureInfo.InvariantCulture) + " %";
}
