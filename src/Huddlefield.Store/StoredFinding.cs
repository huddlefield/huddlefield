using Huddlefield.Core;

namespace Huddlefield.Store;

/// <summary>
/// A stored finding: its code, confidence, evidence utterance ids and who it is about. The rationale text is not
/// stored (it is model prose about people and may quote them). <c>People</c> is in the order the lens listed them
/// (for a reply: replier, then target); findings stored before migration 0005 are ordered by person id.
/// </summary>
internal sealed record StoredFinding(string Code, FindingConfidence Confidence, IReadOnlyList<string> Evidence, IReadOnlyList<Guid> People);
