namespace Huddlefield.Core;

/// <summary>
/// One behaviour that held across a person's latest sessions, described in plain words (rule 4: behaviour only).
/// </summary>
/// <param name="Strength">Pattern (3 or more sessions in a row) or emerging (1–2).</param>
/// <param name="Sessions">How many of the latest consecutive sessions it held in.</param>
/// <param name="Description">E.g. "Speaks well above an even share: 4 sessions in a row (48–61 % vs an even 25–33 %)."</param>
public sealed record TrendLine(TrendStrength Strength, int Sessions, string Description);
