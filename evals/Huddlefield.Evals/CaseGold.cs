namespace Huddlefield.Evals;

/// <summary>A case's expected answer, written and reviewed by a person (the coach), never taken from a model.</summary>
/// <param name="Best">Remedy ids that are right as the first pick.</param>
/// <param name="Acceptable">Further ids that are fine as a second pick.</param>
/// <param name="KeyLines">The utterance ids the right remedy responds to.</param>
/// <param name="Why">The reasoning, for review.</param>
internal sealed record CaseGold(IReadOnlyList<string> Best, IReadOnlyList<string> Acceptable, IReadOnlyList<string> KeyLines, string Why);
