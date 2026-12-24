namespace Huddlefield.Core;

/// <summary>
/// One person's interaction-field position in a synthesis input, as the report shows it: on each dimension the share of
/// acts towards the first pole minus the share towards the second, from −1 to +1, rounded to two places (ADR 0010: the
/// model is given the numbers, never asked to compute them).
/// </summary>
/// <param name="Participant">The pseudonym.</param>
/// <param name="Acts">Coded acts the position rests on.</param>
/// <param name="Tentative">Fewer acts than <see cref="InteractionField.FewestActs"/>.</param>
/// <param name="UpMinusDown">Taking the floor (U) minus yielding it (D).</param>
/// <param name="PositiveMinusNegative">Including others (P) minus excluding them (N).</param>
/// <param name="ForwardMinusBackward">Towards the task (F) minus away from it (B).</param>
public sealed record SynthesisPosition(
    string Participant, int Acts, bool Tentative, double UpMinusDown, double PositiveMinusNegative, double ForwardMinusBackward)
{
    public static SynthesisPosition From(FieldPosition position)
    {
        ArgumentNullException.ThrowIfNull(position);
        return new(position.Participant, position.Acts, position.IsTentative,
            Math.Round(position.Net(position.Floor), 2), Math.Round(position.Net(position.Inclusion), 2), Math.Round(position.Net(position.Task), 2));
    }
}
