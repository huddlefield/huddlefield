using Huddlefield.Core;

namespace Huddlefield.Store;

/// <summary>
/// A stored finding as the MCP server reads it (ADR 0013): lens, code, confidence, evidence utterance ids and who it
/// names, in the order the lens listed them (for a reply: replier, then target; by person id before migration 0005).
/// No rationale is stored, so none is read.
/// </summary>
/// <param name="RunScope">The consent scope its lens run was checked under (migration 0009); null for a run stored before.</param>
public sealed record CatalogFinding(
    string LensId, string Code, FindingConfidence Confidence, IReadOnlyList<string> Evidence, IReadOnlyList<CatalogPerson> People,
    ConsentScope? RunScope);
