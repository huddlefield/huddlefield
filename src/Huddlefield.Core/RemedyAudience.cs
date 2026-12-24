namespace Huddlefield.Core;

/// <summary>Who carries out a remedy. Suggestions still go only to the coach in v1 (ADR 0012).</summary>
public enum RemedyAudience
{
    /// <summary>Whoever runs the meeting.</summary>
    Facilitator,

    /// <summary>Everyone in the meeting.</summary>
    Team,

    /// <summary>The one person a person trigger matched; not allowed in a group entry.</summary>
    Person,
}
