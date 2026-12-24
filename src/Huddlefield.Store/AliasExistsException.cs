using Huddlefield.Core;

namespace Huddlefield.Store;

/// <summary>
/// A speaker label already belongs to a person in the workspace; one label names one person (migration 0001).
/// </summary>
public sealed class AliasExistsException : Exception
{
    public AliasExistsException(string label, Person owner, Exception innerException)
        : base($"The label \"{label}\" already belongs to {owner.Pseudonym} ({owner.DisplayName}).", innerException)
    {
        Label = label;
        Owner = owner;
    }

    /// <summary>The label that is taken.</summary>
    public string Label { get; }

    /// <summary>The person it belongs to.</summary>
    public Person Owner { get; }
}
