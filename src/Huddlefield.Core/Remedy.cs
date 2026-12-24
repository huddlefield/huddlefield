namespace Huddlefield.Core;

/// <summary>One reviewed action a coach could suggest; the selection call picks remedies by id only.</summary>
/// <param name="Id">Stable within the entry; stored with the suggestion.</param>
/// <param name="Audience">Who would carry it out.</param>
/// <param name="Action">The action in one or two sentences of behaviour.</param>
public sealed record Remedy(string Id, RemedyAudience Audience, string Action);
