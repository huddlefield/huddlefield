namespace Huddlefield.Core;

/// <summary>A participant of the current session with their stored history, for person triggers.</summary>
/// <param name="PersonId">The workspace person.</param>
/// <param name="Sessions">Every stored session they were in, oldest first.</param>
public sealed record PersonHistory(Guid PersonId, IReadOnlyList<PersonSessionHistory> Sessions);
