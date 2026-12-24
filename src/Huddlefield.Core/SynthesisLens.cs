namespace Huddlefield.Core;

/// <summary>
/// One completed lens in a synthesis input (ADR 0010): the counts and positions code computed, the detected patterns,
/// and a bounded sample of findings. Pseudonyms only (rule 2). Every number the model may quote is given here.
/// </summary>
/// <param name="Lens">The lens id.</param>
/// <param name="Framework">The framework name, as the report heading shows it.</param>
/// <param name="Codes">Coded acts per person and code, always in full. An act counts for every participant it names, a
/// reply for its replier only (<see cref="FindingCredit"/>). Empty for a lens whose consent scope covers no person.</param>
/// <param name="CodeTotals">Coded acts per code, everyone together.</param>
/// <param name="Positions">Interaction-field positions, for a lens with the position_plot view; otherwise empty.</param>
/// <param name="Replies">Replies per ordered pair and code, for a lens whose findings are replies; otherwise empty (at most
/// one row per pair of people).</param>
/// <param name="PatternCounts">How many patterns each detector found, in full.</param>
/// <param name="Patterns">The first <see cref="Synthesis.MaxPatternsPerDetector"/> patterns of each detector.</param>
/// <param name="Examples">A bounded sample of findings with rationales.</param>
public sealed record SynthesisLens(
    string Lens,
    string Framework,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> Codes,
    IReadOnlyDictionary<string, int> CodeTotals,
    IReadOnlyList<SynthesisPosition> Positions,
    IReadOnlyList<ReplyPair> Replies,
    IReadOnlyDictionary<string, int> PatternCounts,
    IReadOnlyList<DetectedPattern> Patterns,
    IReadOnlyList<LensFinding> Examples);
