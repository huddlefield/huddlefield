namespace Huddlefield.Core;

/// <summary>A meeting that isn't in the team averages. For the coach only, never in the report (ADR 0020).</summary>
/// <param name="HeldOn">When it took place.</param>
/// <param name="Reasons">Every reason that applies.</param>
/// <param name="WithoutConsent">The people whose consent is missing.</param>
public sealed record LeftOutMeeting(DateOnly HeldOn, IReadOnlyList<LeftOutReason> Reasons, IReadOnlyList<Guid> WithoutConsent);
