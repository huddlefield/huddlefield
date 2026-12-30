namespace Huddlefield.Core;

/// <summary>
/// The only numbers the shared report may hold (ADR 0020). There is deliberately no field for a person, a meeting date
/// or how many meetings were counted: the count would show a manager that a meeting was left out.
/// </summary>
/// <param name="MeetingMinutes">Average length of a meeting, pauses included.</param>
/// <param name="TurnsPer10Minutes">Turns per 10 minutes of meeting time.</param>
/// <param name="InterruptionsPer10Minutes">Interruptions per 10 minutes of meeting time.</param>
/// <param name="QuestionsPer10Minutes">Questions per 10 minutes of meeting time.</param>
public sealed record TeamAverages(
    double MeetingMinutes, double TurnsPer10Minutes, double InterruptionsPer10Minutes, double QuestionsPer10Minutes);
