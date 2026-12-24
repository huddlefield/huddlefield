namespace Huddlefield.Core;

/// <summary>
/// Whether a coach attestation may cover a person (ADR 0008): a person's own choice always wins, so it applies only
/// to someone with no consent record yet, or whose newest record is itself a coach attestation.
/// </summary>
public static class ConsentAttestation
{
    /// <summary>Null when the attestation may be recorded; otherwise why the person is skipped.</summary>
    /// <param name="current">The method of the person's newest consent record, or null if they have none.</param>
    public static string? SkipReason(ConsentMethod? current) => current switch
    {
        null or ConsentMethod.CoachAttested => null,
        ConsentMethod.SignedForm => "has their own signed consent",
        ConsentMethod.Verbal => "has their own verbal consent",
        ConsentMethod.Withdrawal => "withdrew; only they can change that",
        _ => throw new ArgumentOutOfRangeException(nameof(current), current, "Unknown consent method."),
    };
}
