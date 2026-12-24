namespace Huddlefield.Core;

/// <summary>The part of a playbook entry the selection call reads; the remedies go alongside.</summary>
/// <param name="Id">The entry id.</param>
/// <param name="Name">The pattern's name.</param>
/// <param name="Description">The behaviour the entry is about.</param>
/// <param name="Framework">The theory it comes from.</param>
public sealed record SelectionEntry(string Id, string Name, string Description, string Framework);
