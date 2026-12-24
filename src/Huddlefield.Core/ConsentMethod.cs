namespace Huddlefield.Core;

/// <summary>
/// How a consent record came about. Each record is the person's whole choice at that time; the newest one counts.
/// </summary>
public enum ConsentMethod
{
    /// <summary>A signed form, stored by hash and as a copy: the strongest evidence.</summary>
    SignedForm,

    /// <summary>The coach's note of what the person said: weaker evidence, labelled as such.</summary>
    Verbal,

    /// <summary>The person withdrew; the record has no scopes and takes effect at once.</summary>
    Withdrawal,

    /// <summary>The coach attests consent given outside Huddlefield, e.g. in a coaching agreement: the weakest evidence
    /// (ADR 0008).</summary>
    CoachAttested,
}
