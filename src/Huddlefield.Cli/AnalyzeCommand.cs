using System.Security.Cryptography;
using System.Text;
using Huddlefield.Core;
using Huddlefield.Ingest;
using Huddlefield.Llm;
using Huddlefield.Privacy;
using Huddlefield.Reports;

namespace Huddlefield.Cli;

/// <summary>
/// <c>huddlefield analyze &lt;file&gt; --team &lt;name&gt; [--lens &lt;id&gt;]... [--date &lt;yyyy-mm-dd&gt;]</c>: VTT → Session →
/// workspace pseudonyms and consent (<see cref="IdentityStep"/>) → <see cref="AnalysisPipeline"/> (consent checked first,
/// rule 5) → stored results (<see cref="ResultsStep"/>) → Markdown report with trends across sessions
/// (<see cref="TrendsStep"/>) and the consent basis → matched playbook entries as a note (<see cref="PlaybookStep"/>) →
/// with <c>--suggest</c>, a checked remedy selection per match (<see cref="SuggestionStep"/>).
/// </summary>
public static class AnalyzeCommand
{
    /// <summary>Shown when <see cref="AccentFolding.IsAvailable"/> is false; nothing is analyzed.</summary>
    public const string NoAccentFoldingMessage =
        "Huddlefield can't match or redact accented names on this system: .NET found no ICU. On Linux, install ICU " +
        "(Ubuntu 26.04: sudo apt install libicu78; 24.04: libicu74) and don't set DOTNET_SYSTEM_GLOBALIZATION_INVARIANT.";

    /// <param name="request">The command's arguments.</param>
    /// <param name="output">Receives the report.</param>
    /// <param name="error">Receives errors and notes.</param>
    /// <param name="createLensRunner">Called only when a lens actually runs.</param>
    /// <param name="cancellationToken">Cancels reading and model calls.</param>
    public static Task<int> RunAsync(
        AnalyzeRequest request, TextWriter output, TextWriter error, Func<ILensRunner> createLensRunner,
        CancellationToken cancellationToken) =>
        RunAsync(request, output, error, createLensRunner, null, cancellationToken);

    /// <param name="request">What to analyze.</param>
    /// <param name="output">Receives the report.</param>
    /// <param name="error">Receives errors and notes.</param>
    /// <param name="createLensRunner">Called only when a lens actually runs.</param>
    /// <param name="createSynthesisRunner">Called only when a summary is made (ADR 0010); null for no summary.</param>
    /// <param name="cancellationToken">Cancels reading and model calls.</param>
    public static Task<int> RunAsync(
        AnalyzeRequest request, TextWriter output, TextWriter error, Func<ILensRunner> createLensRunner,
        Func<ISynthesisRunner>? createSynthesisRunner, CancellationToken cancellationToken) =>
        RunAsync(request, output, error, createLensRunner, createSynthesisRunner, null, cancellationToken);

    /// <param name="request">What to analyze.</param>
    /// <param name="output">Receives the report.</param>
    /// <param name="error">Receives errors and notes.</param>
    /// <param name="createLensRunner">Called only when a lens actually runs.</param>
    /// <param name="createSynthesisRunner">Called only when a summary is made (ADR 0010); null for no summary.</param>
    /// <param name="createSelectionRunner">Called only when <c>--suggest</c> makes a remedy-selection call (ADR 0012);
    /// null for no suggestions.</param>
    /// <param name="cancellationToken">Cancels reading and model calls.</param>
    public static async Task<int> RunAsync(
        AnalyzeRequest request, TextWriter output, TextWriter error, Func<ILensRunner> createLensRunner,
        Func<ISynthesisRunner>? createSynthesisRunner, Func<ISelectionRunner>? createSelectionRunner, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        // Before anything is read: without ICU, accented names would be neither matched nor redacted (rule 2).
        if (!AccentFolding.IsAvailable)
        {
            await error.WriteLineAsync(NoAccentFoldingMessage).ConfigureAwait(false);
            return 1;
        }

        var file = request.File;
        if (!file.Exists)
        {
            await error.WriteLineAsync($"File not found: {file.FullName}").ConfigureAwait(false);
            return 1;
        }

        // Without --date a new session is dated today and a re-run keeps its stored date.
        DateOnly? heldOn = null;
        if (request.HeldOn is not null)
        {
            if (await DateOption.ParseAsync(request.HeldOn, error, "the date the meeting took place").ConfigureAwait(false) is not { } given)
            {
                return 1;
            }

            heldOn = given;
        }

        var lenses = new List<LensDefinition>();
        SynthesisDefinition? synthesis = null;
        if (request.Model is not null && request.LensIds.Count == 0)
        {
            await error.WriteLineAsync("--model chooses the model lenses run on: add --lens.").ConfigureAwait(false);
            return 1;
        }

        if (request.LensIds.Count > 0)
        {
            ModelCatalog models;
            try
            {
                models = ModelCatalog.Load(request.LensesRoot);
            }
            catch (InvalidDataException ex)
            {
                await error.WriteLineAsync(ex.Message).ConfigureAwait(false);
                return 1;
            }

            // --model takes only catalog names, so every model a run can reach is listed and reviewed in models.json.
            ModelEntry? chosen = null;
            if (request.Model is not null && (chosen = models.Find(request.Model)) is null)
            {
                await error.WriteLineAsync($"Unknown model '{request.Model}'. Available: {models.Names}").ConfigureAwait(false);
                return 1;
            }

            // Every lens is loaded and checked before any model call, so a bad lens never costs money.
            // A repeated --lens runs once.
            foreach (var id in request.LensIds.Distinct(StringComparer.Ordinal))
            {
                if (id.Length == 0 || id != Path.GetFileName(id) || id is "." or "..")
                {
                    await error.WriteLineAsync($"Invalid lens id '{id}': use a lens folder name such as action-modes.").ConfigureAwait(false);
                    return 1;
                }

                var folder = Path.Combine(request.LensesRoot, id);
                if (!Directory.Exists(folder))
                {
                    var available = Directory.Exists(request.LensesRoot)
                        ? string.Join(", ", Directory.EnumerateDirectories(request.LensesRoot).Select(Path.GetFileName).Order(StringComparer.Ordinal))
                        : "none";
                    await error.WriteLineAsync($"Unknown lens '{id}'. Available: {available}").ConfigureAwait(false);
                    return 1;
                }

                try
                {
                    var lens = LensLoader.Load(models, folder);
                    lenses.Add(chosen is null ? lens : lens with { Model = chosen.Id });
                }
                catch (InvalidDataException ex)
                {
                    await error.WriteLineAsync(ex.Message).ConfigureAwait(false);
                    return 1;
                }
            }

            // The summary needs two lenses (ADR 0010) and is checked now, before any paid call. It is optional and never
            // stored, so a missing or broken synthesis folder means no summary, not a failed run. --model applies to it
            // as to every lens of the run.
            if (lenses.Count >= Synthesis.FewestLenses && createSynthesisRunner is not null && request.SynthesisFolder is not null)
            {
                try
                {
                    var loaded = SynthesisLoader.Load(models, request.SynthesisFolder);
                    synthesis = chosen is null ? loaded : loaded with { Model = chosen.Id };
                }
                catch (InvalidDataException ex)
                {
                    await error.WriteLineAsync($"Note: no summary this run: {ex.Message}").ConfigureAwait(false);
                }
            }
        }

        // One read: the stored session is keyed by the hash of exactly the bytes that were analysed.
        Session session;
        string transcriptSha256;
        try
        {
            var bytes = await File.ReadAllBytesAsync(file.FullName, cancellationToken).ConfigureAwait(false);
            transcriptSha256 = Convert.ToHexStringLower(SHA256.HashData(bytes));
            using var reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            session = VttAdapter.Parse(await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false), file.FullName);
        }
        catch (FormatException ex)
        {
            await error.WriteLineAsync($"Cannot read {file.Name}: {ex.Message}").ConfigureAwait(false);
            return 1;
        }

        // Rule 6: who is who is settled in code and by the coach, before anything is redacted or analysed.
        if (await IdentityStep.ResolveAsync(session, request.Team, file.Name, request.DatabasePath, error, cancellationToken)
            .ConfigureAwait(false) is not { } identity)
        {
            return 1;
        }

        session = identity.Session;

        // Only a failure to create the runner (ChatClientFactory: no API key) is reported as a setup error; it
        // happens before any model call. Anything else from the pipeline is a bug and must surface as one.
        string? runnerError = null;
        T Create<T>(Func<T> create)
        {
            try
            {
                return create();
            }
            catch (InvalidOperationException ex)
            {
                runnerError = ex.Message;
                throw;
            }
        }

        // The synthesis runner isn't wrapped: the pipeline turns any failure of it into a failed summary, so recording it
        // here would only mislabel a later, unrelated error as a setup error.
        var pipeline = new AnalysisPipeline(
            new PrivacyRedactor(identity.OtherNames, identity.AbsentPeople),
            () => Create(createLensRunner),
            createSynthesisRunner);
        AnalysisResult result;
        try
        {
            result = await pipeline.AnalyzeAsync(session, lenses, identity.Consents, synthesis, cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException) when (runnerError is not null)
        {
            await error.WriteLineAsync(runnerError).ConfigureAwait(false);
            return 1;
        }

        if (!result.IsValid)
        {
            await error.WriteLineAsync($"{file.Name} produced an invalid session:").ConfigureAwait(false);
            foreach (var problem in result.Problems)
            {
                await error.WriteLineAsync($"- {problem}").ConfigureAwait(false);
            }

            return 1;
        }

        if (result.ConsentProblems.Count > 0)
        {
            await error.WriteAsync(ExplainConsent(result.ConsentProblems, identity, file.Name, request.DatabasePath)).ConfigureAwait(false);
            return 1;
        }

        var report = lenses.Count == 0
            ? MarkdownReport.Render(session, result.TurnTaking!, request.Team)
            : MarkdownReport.Render(session, result, lenses, request.Team);
        var basis = session.Participants.Select(p => new ConsentBasis(identity.PersonNames[p.Id], identity.Consents[p.Id])).ToList();

        // Store first, so the trends include this session. If storing fails, the report still comes out, without
        // trends, and the run fails.
        var stored = await ResultsStep.SaveAsync(identity, result, lenses, file.Name, transcriptSha256, heldOn, request.DatabasePath, error, cancellationToken)
            .ConfigureAwait(false);
        foreach (var lens in result.Lenses)
        {
            var kept = stored?.KeptLensRuns.Contains(lens.LensId) == true ? " Its earlier stored results are kept." : "";
            var note = lens.Status switch
            {
                LensStatus.Inconclusive => $"{lens.LensId} was inconclusive: {lens.Reason}" + kept,
                LensStatus.Failed => $"{lens.LensId} failed: {lens.Reason} {(lens.CanRetry ? "Run it again later." : "Fix this and run it again.")}" + kept,
                _ => null,
            };
            if (note is not null)
            {
                await error.WriteLineAsync("Note: " + note).ConfigureAwait(false);
            }
        }

        // The summary is never stored, so a missing one changes nothing a later run depends on: a note, not an exit code.
        if (result.Synthesis is { Status: not LensStatus.Completed } summary)
        {
            await error.WriteLineAsync($"Note: the summary is not available ({summary.Status.ToString().ToLowerInvariant()}): {summary.Reason}")
                .ConfigureAwait(false);
        }

        var across = stored is not null ? await TrendsStep.RenderAsync(identity, session, request.DatabasePath, error, cancellationToken).ConfigureAwait(false) : "";
        var suggestions = "";
        if (stored is not null)
        {
            // The playbook steps run before the report is written, so their coach-only section (M5 Step 7) sits above the
            // consent footer. Each of them turns its own failures into notes.
            try
            {
                var completed = result.Lenses.Where(l => l.Status == LensStatus.Completed).Select(l => l.LensId).ToHashSet(StringComparer.Ordinal);
                var playbook = await PlaybookStep.ReportAsync(identity, session, stored.SessionId, completed, request, error, cancellationToken).ConfigureAwait(false);
                var picked = await SuggestionStep.ReportAsync(playbook.Matches, playbook.Consents, identity, stored.SessionId, result, lenses, request,
                    request.Suggest ? createSelectionRunner : null, error, cancellationToken).ConfigureAwait(false);
                suggestions = MarkdownReport.RenderSuggestions(session, picked.Made, playbook.Checks, playbook.Hidden, picked.NotSuggested);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Stopped during the playbook steps (e.g. a --suggest call): the lenses are paid for and stored, so the
                // report is still written, without the section; then the stop goes on as before.
                await error.WriteLineAsync("Note: stopped before the Suggestions section; the report below has none.").ConfigureAwait(false);
                await output.WriteAsync(report + across + MarkdownReport.RenderConsent(basis)).ConfigureAwait(false);
                throw;
            }
        }

        await output.WriteAsync(report + across + suggestions + MarkdownReport.RenderConsent(basis)).ConfigureAwait(false);

        // 1: not stored, or a lens failed for something to fix first; 2: stored, but a lens failed for a reason a later
        // run can get past (an overload, a rate limit, an outage), so a script may retry.
        var failed = result.Lenses.Where(l => l.Status == LensStatus.Failed).ToList();
        return stored is null || failed.Any(l => !l.CanRetry) ? 1 : failed.Count > 0 ? 2 : 0;
    }

    private static string ExplainConsent(IReadOnlyList<ConsentGap> gaps, IdentityOutcome identity, string fileName, string databasePath)
    {
        var lines = new List<string>
        {
            $"Consent is missing for {gaps.Count} {(gaps.Count == 1 ? "speaker" : "speakers")} in {fileName} (workspace '{identity.Workspace}'), so nothing was analysed:",
        };
        lines.AddRange(gaps.Select(g =>
            $"- {g.Participant.Pseudonym} ({identity.PersonNames.GetValueOrDefault(g.Participant.Id, g.Participant.DisplayLabel)}): {g.Reason}"));
        lines.Add($"Record consent with: huddlefield consent new | record | verbal | attest --person <P…> --team \"{identity.Workspace}\"{StoreAccess.DbOption(databasePath)} (see huddlefield consent --help).");
        lines.Add("");
        return string.Join(Environment.NewLine, lines);
    }
}
