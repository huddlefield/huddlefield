namespace Huddlefield.Store;

/// <summary>
/// One coached team: the privacy boundary for its people, aliases and pseudonyms.
/// </summary>
/// <param name="Id">Stable id.</param>
/// <param name="Name">The team name as the coach entered it; unique in the store ignoring case.</param>
/// <param name="CreatedAt">When it was created, in UTC.</param>
public sealed record Workspace(Guid Id, string Name, DateTimeOffset CreatedAt);
