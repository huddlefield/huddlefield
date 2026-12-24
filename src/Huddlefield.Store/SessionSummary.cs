namespace Huddlefield.Store;

/// <summary>
/// A stored session as the MCP server may show it (ADR 0013): an opaque id, the date and the lenses that completed.
/// It has no field for the file name, the transcript hash or anyone in the meeting, so none can be returned by mistake.
/// </summary>
/// <param name="Id">The session id.</param>
/// <param name="HeldOn">When the meeting took place.</param>
/// <param name="CompletedLenses">Ids of the lenses whose stored run completed, in id order.</param>
public sealed record SessionSummary(Guid Id, DateOnly HeldOn, IReadOnlyList<string> CompletedLenses);
