namespace Huddlefield.Core;

/// <summary>The playbook names of <see cref="TriggerMetric"/>, as entry files write them.</summary>
public static class TriggerMetricNames
{
    public static string Of(TriggerMetric metric) => metric switch
    {
        TriggerMetric.SpeakingShareVsEven => "speaking_share_vs_even",
        TriggerMetric.InterruptionsGiven => "interruptions_given",
        TriggerMetric.InterruptionsReceived => "interruptions_received",
        TriggerMetric.Questions => "questions",
        TriggerMetric.Turns => "turns",
        _ => throw new ArgumentOutOfRangeException(nameof(metric), metric, "Unknown trigger metric."),
    };
}
