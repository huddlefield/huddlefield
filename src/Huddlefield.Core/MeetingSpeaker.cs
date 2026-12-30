namespace Huddlefield.Core;

/// <summary>One person's stored numbers in a meeting, as <see cref="TeamTotals"/> adds them up (ADR 0020).</summary>
/// <param name="PersonId">Whose numbers these are; used only to check their consent.</param>
/// <param name="Words">Words they spoke; someone with none didn't speak.</param>
/// <param name="Turns">Their turns.</param>
/// <param name="Interruptions">Times they started while someone else was speaking.</param>
/// <param name="Questions">Their utterances with a question mark.</param>
public sealed record MeetingSpeaker(Guid PersonId, int Words, int Turns, int Interruptions, int Questions);
