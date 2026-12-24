namespace Huddlefield.Store;

/// <summary>
/// What a withdrawal removed from the stored results (architecture.md: delete, keep only anonymous team totals).
/// </summary>
/// <param name="Sessions">Sessions whose per-person numbers for them were deleted.</param>
/// <param name="Pairs">Pair rows involving them that were deleted.</param>
/// <param name="Findings">Findings about them that were deleted.</param>
/// <param name="Patterns">Detected patterns they spoke in that were deleted.</param>
/// <param name="Suggestions">Suggestions about them or citing their lines that were deleted.</param>
public sealed record HistoryDeleted(int Sessions, int Pairs, int Findings, int Patterns, int Suggestions);
