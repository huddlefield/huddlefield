using Huddlefield.Core;

namespace Huddlefield.Privacy;

/// <summary>
/// Output of <see cref="Redactor.Redact"/>: the session that may go to a model, and the map that stays local.
/// </summary>
/// <param name="Session">Redacted, pseudonymized session.</param>
/// <param name="Map">Pseudonym → name map; never sent anywhere.</param>
public sealed record RedactionResult(RedactedSession Session, PseudonymMap Map);
