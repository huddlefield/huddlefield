namespace Huddlefield.Core;

/// <summary>
/// A person in a workspace, as identity resolution sees them (ADR 0007). Never sent to a model.
/// </summary>
/// <param name="Id">Stable id in the store.</param>
/// <param name="Pseudonym">Their workspace pseudonym (P1, P2…), fixed for the life of the workspace.</param>
/// <param name="DisplayName">The name the coach gave them.</param>
/// <param name="Aliases">Every speaker label linked to them; an exact match links a label automatically.</param>
public sealed record Person(Guid Id, string Pseudonym, string DisplayName, IReadOnlyList<string> Aliases);
