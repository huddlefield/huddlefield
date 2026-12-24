namespace Huddlefield.Store;

/// <summary>One page of a workspace's sessions, newest first.</summary>
/// <param name="Total">How many sessions match the filter, including those beyond the limit.</param>
/// <param name="Sessions">At most the requested number of them.</param>
public sealed record SessionList(int Total, IReadOnlyList<SessionSummary> Sessions);
