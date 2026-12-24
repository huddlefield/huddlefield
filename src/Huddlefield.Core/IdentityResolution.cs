namespace Huddlefield.Core;

/// <summary>
/// The result of <see cref="IdentityResolver.Resolve"/>: one entry per speaker label that needs a person.
/// </summary>
/// <param name="Labels">Every participant except the unknown speaker, in session order.</param>
public sealed record IdentityResolution(IReadOnlyList<LabelResolution> Labels)
{
    /// <summary>Labels without an exact alias match, whether or not they have suggestions.</summary>
    public IReadOnlyList<LabelResolution> Unlinked => [.. Labels.Where(l => l.Match is null)];

    /// <summary>People that more than one label in the session links to, keyed by person id.</summary>
    public IReadOnlyList<IGrouping<Guid, LabelResolution>> SharedPeople =>
        [.. Labels.Where(l => l.Match is not null).GroupBy(l => l.Match!.Id).Where(g => g.Count() > 1)];

    /// <summary>Every label links to its own person, so the session can take workspace pseudonyms.</summary>
    public bool IsComplete => Unlinked.Count == 0 && SharedPeople.Count == 0;
}
