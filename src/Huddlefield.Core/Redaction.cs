namespace Huddlefield.Core;

/// <summary>
/// Output of the privacy step: the session that may go to a model, and the way back to names, which stays local.
/// </summary>
/// <param name="Session">Redacted, pseudonymized session.</param>
/// <param name="Reidentifier">Pseudonym → name; used only after the lenses ran.</param>
public sealed record Redaction(RedactedSession Session, IReidentifier Reidentifier);
