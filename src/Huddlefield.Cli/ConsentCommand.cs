using System.Globalization;
using System.Security.Cryptography;
using Huddlefield.Core;
using Huddlefield.Store;

namespace Huddlefield.Cli;

/// <summary>
/// <c>huddlefield consent new / record / verbal / withdraw / attest / list</c>: recording consent per person and scope
/// (rule 5, architecture.md Consent). Records are append-only; the newest one is the person's current consent.
/// <c>analyze</c> checks them before every run (rule 5).
/// </summary>
public static class ConsentCommand
{
    private const string DateFormat = DateOption.Format;
    private const string WhenGiven = "the date the person agreed or withdrew";

    /// <summary><c>consent new --person &lt;p&gt; --team &lt;t&gt;</c>: prints the current form for that person.</summary>
    public static Task<int> NewAsync(
        string team, string person, string templatesRoot, string databasePath, TextWriter output, TextWriter error,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(output);
        return WithPersonAsync(team, person, databasePath, error, async (_, workspace, target) =>
        {
            if (ConsentTemplates.Versions(templatesRoot) is not [.., var current])
            {
                await error.WriteLineAsync($"No consent form templates found in {templatesRoot}.").ConfigureAwait(false);
                return 1;
            }

            var form = await ConsentTemplates.RenderAsync(templatesRoot, current, target.DisplayName, workspace.Name, cancellationToken)
                .ConfigureAwait(false);
            await output.WriteAsync(form).ConfigureAwait(false);
            return 0;
        }, cancellationToken);
    }

    /// <summary><c>consent record --person --team --file --scopes --template [--date]</c>: a signed form.</summary>
    public static async Task<int> RecordAsync(
        string team, string person, FileInfo file, string scopes, string? date, string? template, string templatesRoot,
        string databasePath, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        if (await TemplateAsync(template, templatesRoot, error).ConfigureAwait(false) is not { } version)
        {
            return 1;
        }

        if (!file.Exists)
        {
            await error.WriteLineAsync($"File not found: {file.FullName}").ConfigureAwait(false);
            return 1;
        }

        if (await ParseScopesAsync(scopes, version, error).ConfigureAwait(false) is not { } granted
            || await DateOption.ParseAsync(date, error, WhenGiven).ConfigureAwait(false) is not { } givenOn
            || await StoreAccess.FullPathAsync(databasePath, error).ConfigureAwait(false) is not { } storePath)
        {
            return 1;
        }

        return await WithPersonAsync(team, person, databasePath, error, async (database, workspace, target) =>
        {
            var (sha256, copy) = await StoreProofAsync(file, Path.GetDirectoryName(storePath)!, cancellationToken).ConfigureAwait(false);

            var record = await ConsentStore.AddAsync(database, workspace, target,
                new NewConsent(ConsentMethod.SignedForm, granted, givenOn, RecordedBy(), TemplateVersion: version, FileSha256: sha256, FileName: file.Name),
                cancellationToken).ConfigureAwait(false);
            await output.WriteLineAsync(
                $"Recorded signed consent for {WorkspaceAccess.Describe(target)}: {Scopes(record)} (form {version}, given {Date(record)}). Copy: {copy}")
                .ConfigureAwait(false);
            return 0;
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// <c>consent verbal --person --team --scopes --statement --template [--date]</c>: weaker evidence. The template
    /// is the form whose wording the person was told (required, no default).
    /// </summary>
    public static async Task<int> VerbalAsync(
        string team, string person, string scopes, string statement, string? date, string? template, string templatesRoot,
        string databasePath, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        if (string.IsNullOrWhiteSpace(statement))
        {
            await error.WriteLineAsync("The statement is empty: write down what the person said when they agreed.").ConfigureAwait(false);
            return 1;
        }

        if (await TemplateAsync(template, templatesRoot, error).ConfigureAwait(false) is not { } version
            || await ParseScopesAsync(scopes, version, error).ConfigureAwait(false) is not { } granted
            || await DateOption.ParseAsync(date, error, WhenGiven).ConfigureAwait(false) is not { } givenOn)
        {
            return 1;
        }

        return await WithPersonAsync(team, person, databasePath, error, async (database, workspace, target) =>
        {
            var record = await ConsentStore.AddAsync(database, workspace, target,
                new NewConsent(ConsentMethod.Verbal, granted, givenOn, RecordedBy(), TemplateVersion: version, Statement: statement.Trim()),
                cancellationToken).ConfigureAwait(false);
            await output.WriteLineAsync(
                $"Recorded verbal consent (weaker evidence) for {WorkspaceAccess.Describe(target)}: {Scopes(record)} (form {version} wording, given {Date(record)}).")
                .ConfigureAwait(false);
            return 0;
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary><c>consent withdraw --person --team [--note] [--date]</c>: effective at once.</summary>
    public static async Task<int> WithdrawAsync(
        string team, string person, string? note, string? date, string databasePath, TextWriter output, TextWriter error,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        if (await DateOption.ParseAsync(date, error, WhenGiven).ConfigureAwait(false) is not { } givenOn)
        {
            return 1;
        }

        return await WithPersonAsync(team, person, databasePath, error, async (database, workspace, target) =>
        {
            // The withdrawal and the deletion of their stored history happen together (architecture.md, Consent).
            var (record, deleted) = await ConsentStore.WithdrawAsync(database, workspace, target,
                new NewConsent(ConsentMethod.Withdrawal, new HashSet<ConsentScope>(), givenOn, RecordedBy(),
                    Statement: string.IsNullOrWhiteSpace(note) ? null : note.Trim()),
                cancellationToken).ConfigureAwait(false);
            await output.WriteLineAsync($"Recorded withdrawal for {WorkspaceAccess.Describe(target)} on {Date(record)}; it takes effect now.")
                .ConfigureAwait(false);
            await output.WriteLineAsync(deleted == new HistoryDeleted(0, 0, 0, 0, 0)
                ? "Nothing about them was stored."
                : $"Deleted their stored history: their numbers from {deleted.Sessions} {Plural(deleted.Sessions, "session")}, "
                  + $"{deleted.Pairs} pair {Plural(deleted.Pairs, "row")}, {deleted.Findings} {Plural(deleted.Findings, "finding")}, "
                  + $"{deleted.Patterns} {Plural(deleted.Patterns, "pattern")} and {deleted.Suggestions} {Plural(deleted.Suggestions, "suggestion")} about them. "
                  + "Team totals for those sessions stay, with nothing that identifies them.").ConfigureAwait(false);
            return 0;
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// <c>consent attest --team --scopes --source --person… --members-informed --template [--file] [--date]</c>: one
    /// coach-attested record per named person, for consent given outside Huddlefield (ADR 0008). A person's own choice
    /// always wins, so anyone with their own consent or a withdrawal is skipped. All records are stored together. The
    /// template (<c>--template</c>, required, no default) is the form whose wording the members were told.
    /// </summary>
    public static async Task<int> AttestAsync(
        string team, IReadOnlyList<string> people, string scopes, string source, bool membersInformed, FileInfo? file,
        string? date, string? template, string templatesRoot, string databasePath, TextWriter output, TextWriter error,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(people);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        if (people.Count == 0)
        {
            await error.WriteLineAsync("Name each person the agreement covers with --person (repeat it); there is no \"all\".")
                .ConfigureAwait(false);
            return 1;
        }

        if (string.IsNullOrWhiteSpace(source))
        {
            await error.WriteLineAsync("The source is empty: name the agreement and its date, e.g. \"Coaching agreement with Acme, signed 2026-09-30\".")
                .ConfigureAwait(false);
            return 1;
        }

        if (!membersInformed)
        {
            await error.WriteLineAsync(
                "Confirm with --members-informed that you have told each person that Huddlefield analyses them under this "
                + "agreement, and how to withdraw.").ConfigureAwait(false);
            return 1;
        }

        if (file is { Exists: false })
        {
            await error.WriteLineAsync($"File not found: {file.FullName}").ConfigureAwait(false);
            return 1;
        }

        if (await TemplateAsync(template, templatesRoot, error).ConfigureAwait(false) is not { } version
            || await ParseScopesAsync(scopes, version, error).ConfigureAwait(false) is not { } granted
            || await DateOption.ParseAsync(date, error, WhenGiven).ConfigureAwait(false) is not { } givenOn
            || await StoreAccess.FullPathAsync(databasePath, error).ConfigureAwait(false) is not { } storePath)
        {
            return 1;
        }

        // Form v4 promises that each person agreed to sharing themselves, and an outside agreement is often with the very
        // people who would get the report (ADR 0020).
        if (granted.Contains(ConsentScope.ShareTotals))
        {
            await error.WriteLineAsync(
                $"An attestation can't cover {ConsentNames.Of(ConsentScope.ShareTotals)}: each person agrees to it themselves "
                + "(consent record or consent verbal). Nothing was recorded.").ConfigureAwait(false);
            return 1;
        }

        return await WorkspaceAccess.WithWorkspaceAsync(team, databasePath, error, async (database, workspace) =>
        {
            // Every person is found before anything is stored: one unknown name changes nothing.
            var known = await PersonStore.ListAsync(database, workspace, cancellationToken).ConfigureAwait(false);
            var targets = new List<Person>();
            foreach (var reference in people)
            {
                var (target, problem) = WorkspaceAccess.FindPerson(known, reference, workspace, databasePath);
                if (target is null)
                {
                    await error.WriteLineAsync($"{problem} Nothing was recorded.").ConfigureAwait(false);
                    return 1;
                }

                if (!targets.Exists(t => t.Id == target.Id))
                {
                    targets.Add(target);
                }
            }

            // The agreement is kept as proof only if someone may be covered. The store makes the final decision inside
            // its transaction; if that skips everyone after all, the copy stays, named by its hash (it may also be the
            // proof of an earlier record, so it is never deleted).
            var current = await ConsentStore.CurrentAsync(database, workspace, cancellationToken).ConfigureAwait(false);
            (string? Sha256, string? Copy) proof = (null, null);
            if (file is not null && targets.Exists(t => ConsentAttestation.SkipReason(current.GetValueOrDefault(t.Id)?.Method) is null))
            {
                proof = await StoreProofAsync(file, Path.GetDirectoryName(storePath)!, cancellationToken).ConfigureAwait(false);
            }

            var attestation = new NewConsent(ConsentMethod.CoachAttested, granted, givenOn, RecordedBy(),
                TemplateVersion: version, FileSha256: proof.Sha256, FileName: proof.Sha256 is null ? null : file!.Name, Statement: source.Trim());
            var outcomes = await ConsentStore.AttestAsync(database, workspace, targets, attestation, cancellationToken).ConfigureAwait(false);

            await output.WriteLineAsync(
                $"Coach attestation (weakest evidence) under \"{source.Trim()}\": {string.Join(", ", granted.Order().Select(ConsentNames.Of))}, "
                + $"form {version} wording, given {givenOn.ToString(DateFormat, CultureInfo.InvariantCulture)}.").ConfigureAwait(false);
            foreach (var outcome in outcomes)
            {
                var line = outcome.SkipReason is { } reason
                    ? $"skipped: {reason}"
                    : outcome.ReplacedAttestation ? "recorded (replaces an earlier attestation)" : "recorded";
                await output.WriteLineAsync($"- {WorkspaceAccess.Describe(outcome.Person)}: {line}").ConfigureAwait(false);
            }

            await output.WriteLineAsync($"Recorded {outcomes.Count(o => o.SkipReason is null)} of {targets.Count}.{(proof.Copy is null ? "" : $" Agreement copy: {proof.Copy}")}")
                .ConfigureAwait(false);
            return 0;
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary><c>consent list --team &lt;t&gt;</c>: everyone's current consent.</summary>
    public static Task<int> ListAsync(
        string team, string databasePath, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(output);
        return WorkspaceAccess.WithWorkspaceAsync(team, databasePath, error, async (database, workspace) =>
        {
            var people = await PersonStore.ListAsync(database, workspace, cancellationToken).ConfigureAwait(false);
            if (people.Count == 0)
            {
                await output.WriteLineAsync($"Workspace '{workspace.Name}' has no people yet.").ConfigureAwait(false);
                return 0;
            }

            var current = await ConsentStore.CurrentAsync(database, workspace, cancellationToken).ConfigureAwait(false);
            await output.WriteLineAsync($"Consent in workspace '{workspace.Name}' (newest record per person):").ConfigureAwait(false);
            foreach (var person in people)
            {
                var status = current.TryGetValue(person.Id, out var record)
                    ? record.Method switch
                    {
                        ConsentMethod.SignedForm => $"{Scopes(record)}  signed form {record.TemplateVersion}, given {Date(record)}",
                        ConsentMethod.Verbal => $"{Scopes(record)}  verbal (weaker evidence){Wording(record)}, given {Date(record)}",
                        ConsentMethod.CoachAttested =>
                            $"{Scopes(record)}  coach-attested (weakest evidence) under \"{record.Statement}\"{Wording(record)}, given {Date(record)}",
                        _ => $"none  withdrawn {Date(record)}",
                    }
                    : "none  no consent recorded";
                await output.WriteLineAsync($"{WorkspaceAccess.Describe(person)}  {status}").ConfigureAwait(false);
            }

            return 0;
        }, cancellationToken);
    }

    private static string RecordedBy() => Environment.UserName;

    // Verbal and attested records made before M7 Step 0 name no form.
    private static string Wording(ConsentRecord record) =>
        record.TemplateVersion is null ? "" : $", form {record.TemplateVersion} wording";

    /// <summary>The named template; null (with a message) when none is named or it doesn't exist.</summary>
    private static async Task<string?> TemplateAsync(string? template, string templatesRoot, TextWriter error)
    {
        var versions = ConsentTemplates.Versions(templatesRoot);
        if (versions.Count == 0)
        {
            await error.WriteLineAsync($"No consent form templates found in '{templatesRoot}'.").ConfigureAwait(false);
            return null;
        }

        // No default (M7 Step 0): the template decides whether the MCP server shows the person, so an old form, verbal yes
        // or agreement entered without one must not pick up the newest wording, which they were never told.
        if (string.IsNullOrWhiteSpace(template))
        {
            await error.WriteLineAsync(
                $"Name the form template whose wording was signed, read out or referred to with --template (available: {string.Join(", ", versions)}).")
                .ConfigureAwait(false);
            return null;
        }

        var version = template.Trim();
        if (!versions.Contains(version, StringComparer.Ordinal))
        {
            await error.WriteLineAsync($"Unknown form template '{version}'. Available: {string.Join(", ", versions)}")
                .ConfigureAwait(false);
            return null;
        }

        return version;
    }

    private static string Plural(int count, string noun) => count == 1 ? noun : noun + "s";

    private static string Date(ConsentRecord record) => record.GivenOn.ToString(DateFormat, CultureInfo.InvariantCulture);

    private static string Scopes(ConsentRecord record) => string.Join(", ", record.Scopes.Order().Select(ConsentNames.Of));

    private static Task<int> WithPersonAsync(
        string team, string person, string databasePath, TextWriter error,
        Func<StoreDatabase, Workspace, Person, Task<int>> action, CancellationToken cancellationToken) =>
        WorkspaceAccess.WithWorkspaceAsync(team, databasePath, error, async (database, workspace) =>
        {
            var people = await PersonStore.ListAsync(database, workspace, cancellationToken).ConfigureAwait(false);
            var (target, problem) = WorkspaceAccess.FindPerson(people, person, workspace, databasePath);
            if (target is null)
            {
                await error.WriteLineAsync(problem).ConfigureAwait(false);
                return 1;
            }

            return await action(database, workspace, target).ConfigureAwait(false);
        }, cancellationToken);

    private static async Task<IReadOnlySet<ConsentScope>?> ParseScopesAsync(string scopes, string template, TextWriter error)
    {
        var names = (scopes ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var valid = $"Scopes: {string.Join(", ", ConsentNames.AllScopes)}.";
        if (names.Length == 0)
        {
            await error.WriteLineAsync($"Give at least one scope with --scopes, separated by commas. {valid}").ConfigureAwait(false);
            return null;
        }

        var parsed = new HashSet<ConsentScope>();
        foreach (var name in names)
        {
            if (!ConsentNames.TryParseScope(name, out var scope))
            {
                await error.WriteLineAsync($"Unknown scope '{name}'. {valid}").ConfigureAwait(false);
                return null;
            }

            parsed.Add(scope);
        }

        // An earlier form has no such tick box, so nobody can have agreed to it there (ADR 0020).
        if (parsed.Contains(ConsentScope.ShareTotals) && !ConsentFormVersion.Covers(template, ConsentFormVersion.FirstCoveringSharedTotals))
        {
            await error.WriteLineAsync(
                $"Form {template} doesn't ask about {ConsentNames.Of(ConsentScope.ShareTotals)}; it needs form v{ConsentFormVersion.FirstCoveringSharedTotals} or later.")
                .ConfigureAwait(false);
            return null;
        }

        return parsed;
    }

    /// <summary>
    /// Keeps the signed file as proof, named by its SHA-256 in <c>consent-files/</c> next to the database. The hash is
    /// taken from the copy, so the stored hash always matches the stored bytes even if the original changes meanwhile;
    /// an existing copy is trusted only if its content still has that hash, and a damaged one is replaced.
    /// </summary>
    private static async Task<(string Sha256, string Copy)> StoreProofAsync(FileInfo file, string storeFolder, CancellationToken cancellationToken)
    {
        var folder = Path.Combine(storeFolder, "consent-files");
        Directory.CreateDirectory(folder);
        var pending = Path.Combine(folder, $"pending-{Guid.NewGuid():N}.tmp");
        try
        {
            File.Copy(file.FullName, pending);
            var sha256 = await HashAsync(new FileInfo(pending), cancellationToken).ConfigureAwait(false);
            var copy = Path.Combine(folder, sha256 + file.Extension.ToLowerInvariant());
            if (File.Exists(copy) && await HashAsync(new FileInfo(copy), cancellationToken).ConfigureAwait(false) == sha256)
            {
                return (sha256, copy);
            }

            File.Move(pending, copy, overwrite: true);
            return (sha256, copy);
        }
        finally
        {
            File.Delete(pending);
        }
    }

    private static async Task<string> HashAsync(FileInfo file, CancellationToken cancellationToken)
    {
        var stream = file.OpenRead();
        await using (stream.ConfigureAwait(false))
        {
            var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
            return Convert.ToHexStringLower(hash);
        }
    }
}
