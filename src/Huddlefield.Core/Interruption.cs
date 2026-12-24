namespace Huddlefield.Core;

/// <summary>
/// One speaker starting before the previous speaker finished.
/// </summary>
/// <param name="UtteranceId">The interrupting utterance.</param>
/// <param name="InterrupterId">Participant who started speaking.</param>
/// <param name="InterruptedId">Participant who was still speaking.</param>
/// <param name="AtSeconds">When the interrupting utterance started, if known.</param>
public sealed record Interruption(string UtteranceId, string InterrupterId, string InterruptedId, double? AtSeconds);
