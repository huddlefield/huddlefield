namespace Huddlefield.Core;

/// <summary>A person's per-session number a playbook trigger or check can name; snake_case in the entry files.</summary>
public enum TriggerMetric
{
    /// <summary>Speaking share divided by the even share (1 / people), as TrendRules compares it.</summary>
    SpeakingShareVsEven,

    /// <summary>Times they started while someone else was speaking.</summary>
    InterruptionsGiven,

    /// <summary>Times someone started while they were speaking.</summary>
    InterruptionsReceived,

    /// <summary>Their utterances with a question mark.</summary>
    Questions,

    /// <summary>Their turns.</summary>
    Turns,
}
