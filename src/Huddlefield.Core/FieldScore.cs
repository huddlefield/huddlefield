namespace Huddlefield.Core;

/// <summary>How many of a person's acts lean to each pole of one interaction-field dimension.</summary>
/// <param name="Toward">Acts towards the first pole: U, P or F.</param>
/// <param name="Away">Acts towards the second pole: D, N or B.</param>
public sealed record FieldScore(int Toward, int Away);
