namespace Huddlefield.Core;

/// <summary>
/// A group trigger's conditions, all of which must hold. Only detected patterns for now: they are sequences of two or
/// more people (ADR 0009), and no team-level metric is computed yet.
/// </summary>
/// <param name="Patterns">At least one pattern condition.</param>
public sealed record GroupConditions(IReadOnlyList<PatternCondition> Patterns);
