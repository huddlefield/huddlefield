namespace Huddlefield.Core;

/// <summary>
/// One completed lens run in a session: how many of its findings with each code name a person.
/// </summary>
/// <param name="LensId">The lens.</param>
/// <param name="LensVersion">Its version when it ran; trends compare only runs of one version.</param>
/// <param name="Codes">Code → number of findings about the person; codes they never got are absent.</param>
/// <param name="Model">The model that answered (the requested one when none was recorded); trends compare only runs
/// of one model, since another model codes the same talk differently. Null when unknown.</param>
/// <param name="RequestedModel">The model the run asked for, which a refusal fallback can make differ from
/// <paramref name="Model"/>; null when unknown.</param>
public sealed record LensCodeCounts(string LensId, int LensVersion, IReadOnlyDictionary<string, int> Codes, string? Model = null, string? RequestedModel = null) : ILensRun
{
    /// <summary>All findings about the person in this run.</summary>
    public int Total => Codes.Values.Sum();
}
