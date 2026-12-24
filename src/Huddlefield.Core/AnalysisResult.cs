namespace Huddlefield.Core;

/// <summary>
/// Output of <see cref="AnalysisPipeline"/>. When <see cref="Problems"/> or <see cref="ConsentProblems"/> is not
/// empty, nothing else ran.
/// </summary>
/// <param name="Problems">Session validation errors.</param>
/// <param name="TurnTaking">Turn-taking metrics; null when the session was invalid or consent blocked the run.</param>
/// <param name="Lenses">One result per requested lens, in request order, re-identified.</param>
/// <param name="ConsentProblems">Speakers without group consent; any one stops the run (rule 5).</param>
/// <param name="Synthesis">The summary over the completed lenses (ADR 0010), re-identified; null when it didn't run.</param>
/// <param name="Redaction">The redacted session and the way back to names, for remedy selection after the session is
/// stored (ADR 0012): only its redacted lines may reach a model, and the re-identifier stays in this process (rule 2).
/// Null when nothing ran.</param>
public sealed record AnalysisResult(
    IReadOnlyList<string> Problems,
    TurnTakingResult? TurnTaking,
    IReadOnlyList<LensResult> Lenses,
    IReadOnlyList<ConsentGap> ConsentProblems,
    SynthesisResult? Synthesis = null,
    Redaction? Redaction = null)
{
    public bool IsValid => Problems.Count == 0;

    /// <summary>The run went through: the session was valid and every speaker had group consent.</summary>
    public bool Completed => IsValid && ConsentProblems.Count == 0;
}
