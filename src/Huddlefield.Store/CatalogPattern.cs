using Huddlefield.Core;

namespace Huddlefield.Store;

/// <summary>
/// A stored stuck pattern as the MCP server reads it (ADR 0013): lens, detector id, utterance ids in transcript order
/// and who spoke in it, in order of first act. No text.
/// </summary>
/// <param name="RunScope">The consent scope its lens run was checked under (migration 0009); null for a run stored before.</param>
public sealed record CatalogPattern(
    string LensId, string Detector, IReadOnlyList<string> Utterances, IReadOnlyList<CatalogPerson> People, ConsentScope? RunScope);
