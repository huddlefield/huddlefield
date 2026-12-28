namespace Huddlefield.Store;

/// <summary>
/// A stored session's turn-taking numbers as the MCP server may read them (ADR 0013): no file name, hash or names.
/// </summary>
/// <param name="Id">The session id.</param>
/// <param name="HeldOn">When the meeting took place.</param>
/// <param name="People">The head count its shares were divided over (migration 0008); null for no speakers.</param>
/// <param name="TotalSpeakingSeconds">Everyone's speaking time, kept as a team total after a withdrawal.</param>
/// <param name="TotalWords">Everyone's words, likewise.</param>
/// <param name="LengthSeconds">The meeting's length, pauses included (migration 0012); null when unknown. Read by the team
/// averages report only, no MCP tool returns it.</param>
/// <param name="Rows">The people still stored for it, in pseudonym order. Fewer than <paramref name="People"/> means
/// someone withdrew since.</param>
public sealed record SessionMetrics(
    Guid Id,
    DateOnly HeldOn,
    int? People,
    double TotalSpeakingSeconds,
    int TotalWords,
    double? LengthSeconds,
    IReadOnlyList<MetricsRow> Rows)
{
    /// <summary>
    /// Whether everyone counted in the session is still stored: the head count is known, the rows match it, and the
    /// rows add up to the totals. When false, someone's numbers are gone (a withdrawal deletes their rows) and the team
    /// totals minus everyone else would reveal them, so a reader must not show the session's numbers.
    /// </summary>
    /// <remarks>The sums are needed as well as the count: migration 0008 set <c>people</c> to the rows left at upgrade,
    /// so a withdrawal before it leaves the count matching while the totals still hold the withdrawn person's words and
    /// seconds. A speaker withdrawn then with no words and no seconds leaves both matching; that is complete, as the
    /// totals hold nothing of theirs (M6 close, C4/C12).</remarks>
    public bool Complete =>
        People is { } people
        && Rows.Count == people
        && Rows.Sum(r => r.Words) == TotalWords
        && Math.Abs(Rows.Sum(r => r.SpeakingSeconds) - TotalSpeakingSeconds) <= SecondsTolerance;

    // Seconds are stored as doubles and summed in another order here, so allow rounding but not a missing speaker.
    private const double SecondsTolerance = 0.01;
}
