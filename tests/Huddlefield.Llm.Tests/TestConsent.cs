using Huddlefield.Core;

namespace Huddlefield.Llm.Tests;

/// <summary>
/// Consent for the pipeline in tests that are about something else: every speaker agreed to every scope (rule 5).
/// </summary>
internal static class TestConsent
{
    public static IReadOnlyDictionary<string, ConsentRecord> Everyone(Session session) =>
        session.Participants.ToDictionary(
            p => p.Id,
            _ => new ConsentRecord(Guid.NewGuid(), Guid.NewGuid(), ConsentMethod.Verbal, Enum.GetValues<ConsentScope>().ToHashSet(),
                new DateOnly(2026, 10, 20), DateTimeOffset.UtcNow, "coach", null, null, null, "Yes."),
            StringComparer.Ordinal);
}
