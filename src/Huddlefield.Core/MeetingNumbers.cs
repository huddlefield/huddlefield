namespace Huddlefield.Core;

/// <summary>One stored meeting, as <see cref="TeamTotals"/> reads it (ADR 0020).</summary>
/// <param name="HeldOn">When it took place; shown to the coach only.</param>
/// <param name="Complete">Whether everyone counted in it is still stored.</param>
/// <param name="LengthSeconds">Its length, pauses included; null when it isn't known.</param>
/// <param name="Speakers">Everyone stored for it.</param>
public sealed record MeetingNumbers(DateOnly HeldOn, bool Complete, double? LengthSeconds, IReadOnlyList<MeetingSpeaker> Speakers);
