namespace Huddlefield.Store;

/// <summary>
/// What <see cref="FindingCatalog.ReadAsync"/> found: the filtered person's id (null without a person filter), whether
/// the filtered session is one of the workspace's (true without a session filter), and the matching sessions, newest
/// first.
/// </summary>
public sealed record FindingsRead(Guid? PersonId, bool SessionFound, IReadOnlyList<SessionFindings> Sessions);
