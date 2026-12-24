namespace Huddlefield.Core;

/// <summary>
/// Restores names for the local report. Never passed to a model and never serialized (rule 2).
/// </summary>
public interface IReidentifier
{
    /// <summary>Replaces every known pseudonym (P1, P2…) in <paramref name="text"/> with its display label.</summary>
    string Reidentify(string text);

    /// <summary>The participant id behind <paramref name="pseudonym"/>, or null if it is not known.</summary>
    string? ParticipantId(string pseudonym);
}
