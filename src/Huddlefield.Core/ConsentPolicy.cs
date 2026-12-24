using System.Globalization;

namespace Huddlefield.Core;

/// <summary>
/// Rule 5 in code: consent per person and per scope, checked before any analysis (architecture.md, Consent).
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Every speaker needs <see cref="ConsentScope.Group"/>, because turn-taking counts everyone. Anyone without it
/// (no record, a withdrawal, or the unknown speaker, who is no person) blocks the whole run.</item>
/// <item>A lens needs its own scope from every speaker; otherwise that lens is skipped and nothing about anyone goes
/// to the model for it. Running it for the others with the person masked out is a possible later feature
/// (docs/plan.md), not done here: it would make the analysis less accurate.</item>
/// </list>
/// </remarks>
public static class ConsentPolicy
{
    /// <param name="session">The session about to be analysed.</param>
    /// <param name="consents">Participant id → that person's newest consent record; absent means none.</param>
    /// <param name="lenses">The lenses requested.</param>
    public static ConsentDecision Check(
        Session session, IReadOnlyDictionary<string, ConsentRecord> consents, IReadOnlyList<LensDefinition> lenses)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(consents);
        ArgumentNullException.ThrowIfNull(lenses);

        var blocked = new List<ConsentGap>();
        foreach (var participant in session.Participants)
        {
            var record = consents.GetValueOrDefault(participant.Id);
            var reason = participant.Id == Participant.UnknownSpeakerId
                ? "speech without a speaker label belongs to no person, so nobody can consent for it"
                : record is null ? "no consent recorded"
                : record.Method == ConsentMethod.Withdrawal
                    ? $"withdrew on {record.GivenOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}"
                : !record.Scopes.Contains(ConsentScope.Group) ? "no group consent"
                : null;
            if (reason is not null)
            {
                blocked.Add(new ConsentGap(participant, reason));
            }
        }

        var skips = new Dictionary<string, IReadOnlyList<ConsentGap>>(StringComparer.Ordinal);
        foreach (var lens in lenses)
        {
            var scope = ConsentNames.Of(lens.ConsentScope);
            var missing = session.Participants
                .Where(p => consents.GetValueOrDefault(p.Id) is not { } record || !record.Scopes.Contains(lens.ConsentScope))
                .Select(p => new ConsentGap(p, $"no {scope} consent"))
                .ToList();
            if (missing.Count > 0)
            {
                skips[lens.Id] = missing;
            }
        }

        return new ConsentDecision(blocked, skips);
    }
}
