using Huddlefield.Core;

namespace Huddlefield.Privacy;

/// <summary>
/// The <see cref="IRedactor"/> the pipeline uses: <see cref="Redactor"/> with its <see cref="PseudonymMap"/>
/// as the way back to names.
/// </summary>
/// <param name="otherNames">Participant id → further names to scrub from text, e.g. the linked person's name and
/// aliases (ADR 0007).</param>
/// <param name="absent">Workspace people who didn't speak, whose names are scrubbed too (M4 Step 0).</param>
public sealed class PrivacyRedactor(
    IReadOnlyDictionary<string, IReadOnlyList<string>>? otherNames = null, IReadOnlyList<AbsentPerson>? absent = null) : IRedactor
{
    public Redaction Redact(Session session)
    {
        var result = Redactor.Redact(session, otherNames, absent);
        return new Redaction(result.Session, result.Map);
    }
}
