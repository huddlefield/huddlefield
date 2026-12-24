namespace Huddlefield.Core;

/// <summary>
/// One person's position in the interaction field of one session, from their coded acts (M4 Step 4b). It describes
/// acts, not the person (rule 4).
/// </summary>
/// <param name="Participant">Participant id, as in the findings.</param>
/// <param name="Acts">The person's coded acts; never zero.</param>
/// <param name="Floor">Taking (U) or yielding (D) the floor.</param>
/// <param name="Inclusion">Including (P) or excluding (N) others.</param>
/// <param name="Task">Towards (F) or away from (B) the task.</param>
public sealed record FieldPosition(string Participant, int Acts, FieldScore Floor, FieldScore Inclusion, FieldScore Task)
{
    /// <summary>Fewer acts than <see cref="InteractionField.FewestActs"/>: shown, but marked and left out of the chart.</summary>
    public bool IsTentative => Acts < InteractionField.FewestActs;

    /// <summary>The share of acts towards the first pole minus the share towards the second, from −1 to +1.</summary>
    public double Net(FieldScore score)
    {
        ArgumentNullException.ThrowIfNull(score);
        return (double)(score.Toward - score.Away) / Acts;
    }
}
