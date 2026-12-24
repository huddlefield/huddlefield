namespace Huddlefield.Cli;

/// <summary>
/// The arguments of <c>huddlefield analyze</c>.
/// </summary>
/// <param name="File">Transcript to analyze (.vtt).</param>
/// <param name="Team">The team's workspace, also the report title.</param>
/// <param name="LensIds">Lenses to run; empty for the turn-taking report only.</param>
/// <param name="LensesRoot">Folder holding one sub-folder per lens.</param>
/// <param name="DatabasePath">The local store, which must hold a workspace named <paramref name="Team"/>: speakers are
/// linked to its people (ADR 0007) and their consent is checked (rule 5). A missing store is not created; an existing
/// one is migrated on open, and one that can't be read stops the run.</param>
/// <param name="HeldOn">When the meeting took place (yyyy-mm-dd); null means today. Stored with the session.</param>
/// <param name="Model">A model name from <c>lenses/models.json</c> that every lens runs on in this run; null means each
/// lens's own <c>model_tier</c>.</param>
/// <param name="SynthesisFolder">The <c>synthesis/</c> folder (ADR 0010), used when two or more lenses run; null for no
/// summary.</param>
/// <param name="PlaybookFolder">The <c>playbook/</c> folder (ADR 0012), matched against the stored history after the
/// session is stored; null for no matching.</param>
/// <param name="Suggest">For the first two matches, ask the model which of the entry's remedies fit (ADR 0012); paid,
/// so only when asked (<c>--suggest</c>).</param>
public sealed record AnalyzeRequest(
    FileInfo File,
    string Team,
    IReadOnlyList<string> LensIds,
    string LensesRoot,
    string DatabasePath,
    string? HeldOn = null,
    string? Model = null,
    string? SynthesisFolder = null,
    string? PlaybookFolder = null,
    bool Suggest = false);
